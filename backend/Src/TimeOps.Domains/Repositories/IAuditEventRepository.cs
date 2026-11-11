using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Append-only audit trail (reads with filters and a cursor come with the audit page).</summary>
public interface IAuditEventRepository : IRepository<AuditEvent>;
