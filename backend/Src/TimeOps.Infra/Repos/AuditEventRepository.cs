using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class AuditEventRepository(AppDbContext db) : Repository<AuditEvent>(db), IAuditEventRepository;
