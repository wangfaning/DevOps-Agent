using Microsoft.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore;

namespace MingXin.GitDesk.Registry.EntityFrameworkCore;

public class RegistryDbContext : AbpDbContext<RegistryDbContext>
{
    public RegistryDbContext(DbContextOptions<RegistryDbContext> options)
        : base(options)
    {
    }
}
