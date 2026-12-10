using Microsoft.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore;

namespace MingXin.GitDesk.Audit.EntityFrameworkCore;

public class AuditDbContext : AbpDbContext<AuditDbContext>
{
    public AuditDbContext(DbContextOptions<AuditDbContext> options)
        : base(options)
    {
    }
}
