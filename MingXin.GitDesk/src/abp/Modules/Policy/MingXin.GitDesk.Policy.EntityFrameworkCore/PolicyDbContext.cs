using Microsoft.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore;

namespace MingXin.GitDesk.Policy.EntityFrameworkCore;

public class PolicyDbContext : AbpDbContext<PolicyDbContext>
{
    public PolicyDbContext(DbContextOptions<PolicyDbContext> options)
        : base(options)
    {
    }
}
