namespace TimeOps.Sources;

/// <summary>
/// What to extract. Step 1 supports only <see cref="SubPath"/>; the others are reserved for CI and must stay off
/// (<see cref="SourceErrorKind.NotSupported"/>).
/// </summary>
public sealed record CheckoutOptions(string? SubPath = null, bool Submodules = false, bool Lfs = false, int? HistoryDepth = null);
