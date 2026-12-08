using TimeOps.Contracts.Settings;

namespace TimeOps.Application.Features.Settings;

/// <summary>Section <c>navigation</c> (workspace): the runtime sections the menus show (default <c>docker</c>).</summary>
public sealed record NavigationSettings(RuntimeMode RuntimeMode);
