namespace TimeOps.Application.Abstractions;

/// <summary>Whether the database answers (readiness probe). Never throws: a failure is <c>false</c>.</summary>
public interface IDatabaseHealth
{
    Task<bool> CanConnectAsync(CancellationToken ct);
}
