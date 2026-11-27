using Microsoft.EntityFrameworkCore;
using TimeOps.Application.Abstractions;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Health;

/// <summary>An adapter (it touches EF): the readiness probe's database check, a cheap connect.</summary>
public sealed class DatabaseHealth(AppDbContext db) : IDatabaseHealth
{
    public async Task<bool> CanConnectAsync(CancellationToken ct)
    {
        try
        {
            return await db.Database.CanConnectAsync(ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return false;
        }
    }
}
