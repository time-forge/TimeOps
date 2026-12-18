# Path traversal and archive extraction (SEC-55) Implementation Plan

**Goal:** a Git snapshot can no longer hold a symlink that leads outside its root, however its links are chained.

**Architecture:** two checks in `SnapshotExtractor`: a rule on each link's target while extracting, and a resolution of
every link on disk at the end. No other project changes.

**Spec:** `docs/superpowers/specs/2026-12-18-path-traversal-design.md`

## Global Constraints

- `TimeOps.Sources` references no other TimeOps project and no NuGet package beyond those it has.
- Failures are `SourceException(SourceErrorKind.UnsafeContent, …)`; the work directory is deleted (existing behaviour).
- Messages are constants; every new test carries `[Trait(TestTraits.Category, TestTraits.Security)]`.
- No commit by the agent.

## Review Focus

- A link that points up placed after the link that uses it in the archive: only the final check catches it.
- A loop of links: must fail cleanly, not hang or overflow the stack.
- A valid `../shared/x` from a deep folder must still be accepted.
- Windows-style `\` in a target: git on Linux and macOS stores it as a name, not a separator; no change.

---

### Task 1: Tests that attack the extractor

**Files:** Modify `backend/Tests/TimeOps.Sources.Tests/CheckoutTests.cs`

- [x] `Checkout_SymlinkChainLeavingTheRoot_ThrowsUnsafeContent` (written, red today)
- [x] `Checkout_SymlinkChainUpLinkFirst_ThrowsUnsafeContent`: the link pointing up sorts first (`0-up`); the first test
  already has it after the link using it
- [x] `Checkout_SymlinkDotDotAfterAName_ThrowsUnsafeContent` (theory: `a/../Chart.yaml`, `x/./../Chart.yaml`)
- [x] `Checkout_SymlinkLoop_ThrowsUnsafeContent` (`a -> b`, `b -> a`)
- [x] `Checkout_SymlinkUpThenDown_Kept` (`deep/x -> ../../values.yaml`, read back through a directory link)
- [x] Run `dotnet test --project backend/Tests/TimeOps.Sources.Tests`: the new attack tests fail, the rest pass.

### Task 2: The link target rule

**Files:** Modify `backend/Src/TimeOps.Sources/Snapshots/SnapshotExtractor.cs`

- [x] `private static bool HasParentAfterName(string target)`: split on `/`, skip `.` and empty, true when `..` follows any
  other segment.
- [x] In the `SymbolicLink` case, before the existing check: refuse with `DotDotAfterNameFormat`.
- [x] Run the Sources tests: the rule's tests turn green.

### Task 3: The final check

**Files:** Modify `backend/Src/TimeOps.Sources/Snapshots/SnapshotExtractor.cs`

- [x] Keep the written links in a list during extraction.
- [x] `private static string? RealPath(string path, ref int budget)`: components from the top, each link replaced by its
  own resolution, `..` applied to the resolved folder; `null` past 40 links.
- [x] After the loop: every link's `RealPath` inside the root, else `UnsafeContent` with `LinkOutsideFormat` (loop:
  `LinkLoopFormat`).
- [x] Break the rule of Task 2 on purpose: the chain tests must still fail through this check. Put the rule back.

### Task 4: Documents and checks

- [x] `.claude/rules/sources.md` "Cache and snapshots": the two checks.
- [x] `docs/security.md` SEC-55: status done, what was found and fixed.
- [x] `docs/user-guide`: no page lists what a Git source may contain; nothing to change.
- [x] `dotnet test --solution TimeOps.slnx` on SQLite and Postgres; `convention-reviewer`.
