# Parsing limits (SEC-57)

Status: proposed 2026-12-18. Item: `docs/security.md` SEC-57.

## Holes found

Measured with the real parsers (Release build, a thread-pool thread like a request):

| # | Input | Where it ends up | Effect |
|---|---|---|---|
| 1 | 6 000 nested `[` (12 KB) in application YAML, Helm values, a compose file, a resource edit | `YamlStream.Load` (YamlDotNet builds the node tree recursively) in `ManifestParser`, `SecretPlaceholders`, `HelmValues`, `DockerValidators`, `ComposeOrder`, `DockerDomainMappings` | **Stack overflow: the whole Api process dies.** .NET cannot catch it. The validator runs it on create / update, so one request by any member with write access stops TimeOps for everyone. |
| 2 | 3 000 nested `[` in a step's `module` arguments of a profile | `ProfileParser` (`Deserializer`, `object?` values) | Same stack overflow. |
| 3 | 493 bytes of nested anchors and aliases ("billion laughs", 7 levels of 10 aliases) | `ManifestParser.ToJson` copies every alias | 16 s and 8 GB of memory for one request; one more level is out of memory. |
| 4 | The same with a `${{ secrets.X }}` inside | `SecretPlaceholders.Walk` visits a shared node once per alias | 11 s CPU per call (7 levels), ×10 per level. |
| 5 | A chart whose templates print a huge output | `HelmCli` reads `helm template`'s whole stdout into memory | No size limit (only the timeout). |

How an attacker uses them: a workspace member who may edit applications, Docker applications or profiles (`apps.edit`, `docker.edit`, …) sends one small
request. A chart from a public repository or a Git source does the same through `helm template` and the run worker.

Checked and safe:

- **JSON request bodies**: System.Text.Json's default `MaxDepth` 64 refuses deeper bodies (400); every text field has a
  length rule in its validator.
- **Type tags**: `ProfileParser` and `ChartIndex` deserialize into known classes; a tag such as `!!python/object`,
  `!<tag:yaml.org,2002:System.Diagnostics.Process>` or `!System.IO.FileInfo` is refused ("unresolved tag"). No code
  registers tag mappings.
- **`ChartIndex`**: typed classes with no `object` value, unknown properties skipped without recursion (30 000 levels
  parsed), size capped by the reader (`MaxIndexBytes`); so it needs no `WithMaximumRecursion`, unlike `ProfileParser`.
- **The event parser itself** (`YamlDotNet.Core.Parser`) does not recurse: 100 000 levels walk without a stack problem.

## Fix

### 1. One guard before every YAML tree: `YamlLimits` (`TimeOps.Kubernetes/Manifests`)

`YamlLimits.Load(string yaml)` returns a `YamlStream` after walking the event stream once, without a tree and without
recursion:

- **Depth**: more than `MaxDepth` = 100 nested mappings / sequences → refused. Kubernetes objects (CRD schemas
  included) and compose files stay far below it.
- **Alias expansion**: the walk counts nodes, records the size of each anchored node, and adds that size for each
  alias. When aliases add more than `MaxAliasNodes` = 100 000 nodes **over the whole stream** (not per document), it
  is refused. Ordinary anchors (`x-common: &common`, `<<: *common`) add a few nodes; a bomb adds millions.
- **Alias order**: an alias must name an anchor whose node is complete before it, in the same document. `YamlStream`
  also resolves an alias forward (a bomb written top down is never counted otherwise) or into its own open node (a
  cycle: every walk follows it until the stack overflows); both are refused. A collection that takes an anchor name
  again removes the earlier node of that name for the time it is open.
- **Nodes**: more than `MaxNodes` = 1 000 000 nodes in a stream, aliases expanded, is refused: a chart prints as much as
  its loops make, and 64 MiB of `- 1` lines took 3.8 GB in `ManifestParser`.
- A refusal throws `YamlLimitException : YamlException` with the position, so every existing `catch (YamlException)`
  already turns it into its own "not valid YAML (line N)" answer: 400 on the Api, a failed run in a worker.

Every `new YamlStream(); stream.Load(...)` of `Kubernetes`, `Application` and `Infra` goes through it (list in the plan;
the embedded Docker templates too, so there is one way to load YAML). A convention test fails when `new YamlStream(`,
`YamlStream x = new(` or YamlDotNet's `new Parser(` appears anywhere else. `KubeconfigInspector` checks the text through
it before `KubernetesYaml.Deserialize` (typed reading recurses too: 1 000 levels under `extensions` killed the process).

Which mechanism stops which attack: depth → holes 1 (before the recursive `YamlStream.Load`); alias count → holes 3
and 4 (before `ToJson` and `Walk` expand anything).

### 2. Profiles: `WithMaximumRecursion`

`ProfileParser`'s `DeserializerBuilder` gets `.WithMaximumRecursion(ProfileParser.MaxDepth)` (YamlDotNet's own limit;
`TimeOps.Provisioning` cannot reference the Kubernetes engine; a test keeps both values equal). It throws a
`YamlException`, already turned into `ProfileFormatException`. Aliases reuse the same object, so a cycle or a bomb passes
the deserializer and blows up in the module that walks its values (`HelmValues.ToJson`): each module call's values are
walked once after parsing, refusing a cycle and more than `MaxModuleValues` = 100 000 values once expanded. Stops hole 2.

### 3. `helm template` output: a size limit

`HelmCli` reads stdout through a bounded buffer: more than `MaxOutputBytes` = 64 MiB stops helm and fails the render
with "the chart rendered more than … bytes" (configurable `Kubernetes:MaxOutputBytes`, 1 MiB–1 GiB). stderr is kept up
to the error length and the rest dropped. Stops hole 5.

### 4. Request bodies: a global limit

Kestrel's default allows 30 MB for every request, anonymous ones (sign-in, setup) included. Set
`MaxRequestBodySize` = 1 MiB for the whole Api (the largest text a request may carry is 64 000 bytes); the file upload
endpoint keeps raising it for itself (`ServerFiles:MaxUploadBytes`). A larger body gets 413 with the envelope.

## Existing behaviour that changes

- YAML nested deeper than 100 levels, with more than 1 000 000 nodes, whose aliases expand to more than 100 000 extra
  nodes, or with an alias before or inside its anchor, is refused (today it crashes or hangs).
- A chart rendering more than 64 MiB fails its run.
- A request body over 1 MiB (other than a file upload) gets 413 instead of reaching the validator.

## Out of scope

- The size of a stored document: every one already has a byte limit (`App.YamlMaxBytes`, `ValuesMaxBytes`,
  `DockerApp.ComposeMaxBytes`, `ProvisionProfile.YamlMaxLength`) checked in its validator and its column.
- Chart archives and Git snapshots: size limited by `ChartPackage` and `SnapshotExtractor` (SEC items of their own).
