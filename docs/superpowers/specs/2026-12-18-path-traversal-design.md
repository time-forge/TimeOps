# Path traversal and archive extraction (SEC-55)

Status: done 2026-12-18. Plan: `docs/superpowers/plans/2026-12-18-path-traversal.md`.

## Intent

Files from outside must never make TimeOps read or write a file outside the place it gave them. "Outside" here means:
a Git repository the user connects, a chart archive from a Helm repository, a build context, a path typed in a form. The
host that runs TimeOps holds the database, the key ring and every workspace's snapshots, so one leaked file can expose
all workspaces.

## What the audit found

| Place | Input from outside | Protection today | Result |
|---|---|---|---|
| Git snapshot (`TimeOps.Sources`, `SnapshotExtractor`) | Every entry of `git archive` | Paths inside `src/`, no absolute links, no hard links or special files, never write through a link, no overwrite, limits | **Hole**: see below |
| Files read from a snapshot (`GitSourceLayout`, helm `-f`, helm `.Files.Get`) | Value files, YAML files, any file of a chart | Value file paths checked as text; the rest relies on the snapshot | Safe only if the snapshot is |
| Build context (`ContextArchive`) | Files of the repository or of a configured local path | Context directory resolved with links (`RealPath`), links packed as links and never followed, `.dockerignore`, size limit | Safe once the snapshot is fixed |
| Chart archive (`ChartPackage`) | A `.tgz` from any Helm repository | Nothing written to disk; only `<chart>/README.md` and `<chart>/values.yaml` read; 200 MiB decompressed, 512 KiB per file | Safe |
| Server files (SFTP) | Paths and names typed by the user | Names without `/`, `.`, `..` or NUL; delete and rename act on the entry, never through a link; the server's own rights | Safe by design: the user already reaches the whole server with the login user's rights (terminal); nothing on the TimeOps host is involved |
| Compose projects, proxy files on Docker hosts | Project and file names | Fixed patterns (DNS label, `*.yaml`) | Safe |

### The hole: a chain of symlinks

The extractor checks a link's target **as text**: `Path.GetFullPath(linkDirectory + target)` must stay inside the
snapshot root. The system does not read it as text: it follows each link on the way, then applies `..` to where that link
led. Two links that are each inside as text can lead outside together:

```
charts/app/a/b/c/d/e/f/g/h/i/j/up        -> ../../../../../../../../../..          (as text: the root, accepted)
charts/app/a/b/c/d/e/f/g/h/i/j/leak.yaml -> up/../../../../../../../../../../etc/hosts
```

As text, `up/..` cancels out and the result is `<root>/etc/hosts`, inside. On disk, `up` is the root, so `up/..` is the
root's **parent**, and ten more `..` reach `/`: `leak.yaml` reads `/etc/hosts`. Confirmed on disk and by the test
`Checkout_SymlinkChainLeavingTheRoot_ThrowsUnsafeContent`, which passes the extractor today.

Who can use it: a member with the permission to edit applications who controls a Git repository. Then:

- a YAML directory source reads the file into the manifests, which are applied to the cluster or shown in a parse error;
- a chart template reads it with `.Files.Get` (helm follows links) and puts it into a ConfigMap;
- a value file reads it through helm `-f`.

Readable files include the SQLite database of every workspace, other workspaces' snapshots under the same cache, and
anything else the TimeOps process may read.

## Approaches considered

1. **Check each link's target against the disk while extracting.** Fails: the archive chooses the order, so a link can
   point through another link that does not exist yet.
2. **Resolve every link at the end of the extraction, like `realpath`, and refuse any that leaves the root.** Correct,
   independent of order, costs one walk over the links. On its own it gives a late, general message.
3. **Allow `..` only at the start of a link's target** (`../../common/x` yes, `up/../x` no), then check the result as text.
   A link's own directory never contains a link (the extractor already refuses writing through one), so leading `..`
   are real parents; after them the target only goes down, and every link it goes down through is itself inside. So
   the target stays inside. Clear message at the entry; refuses a few odd targets (`a/../b`) that real repositories
   hardly use.

**Chosen: 3 and 2 together.** 3 is the rule and names the entry at fault; 2 is the check that does not depend on that
reasoning being right, so a mistake in 3 or a new case still cannot leak.

## Design

In `TimeOps.Sources/Snapshots/SnapshotExtractor.cs`:

- **Link target rule:** relative; segments separated by `/`; `..` only before the first other segment; `.` and empty
  segments ignored; the result, as text, inside the snapshot root (as today). Otherwise `UnsafeContent`, message
  `"Symlink '<name>' must not use '..' after a name."`
- **Final check:** after the last entry, every link written is resolved on disk (each component followed, like
  `realpath`, at most 40 links deep); a link that leaves the root, or loops, is `UnsafeContent` and the work directory is
  deleted, as for any failure today.
- Nothing changes for callers: `ISourceFetcher`, `GitSourceLayout`, builds and helm keep reading the snapshot as they do.

## Limits and what stays as it is

- Repositories with a link like `a/../b` stop working, with a message that names the link. Applications already stored
  fail at their next run, not before.
- Hard links, special files and absolute links were already refused; nothing changes there.
- Server files, chart archives, compose and proxy files: no change (see the table).
- `.dockerignore` of a local-path build may be a link outside the configured root: it is only read as patterns and
  never shown, so it is left as it is.

## Tests

Engine tests in `TimeOps.Sources.Tests/CheckoutTests.cs`, Security trait, each must fail before the fix:

- the chain above (red today);
- a chain where the link that points up comes **after** the one that uses it in the archive;
- `a/../b` and `x/./../y` as targets;
- a loop (`a -> b`, `b -> a`);
- the same chain with the link that points up first in the archive.

And tests that must keep passing: `../common/x` from a deeper folder, `./x`, a link to a link inside, the existing
sibling, absolute and hard link tests.
