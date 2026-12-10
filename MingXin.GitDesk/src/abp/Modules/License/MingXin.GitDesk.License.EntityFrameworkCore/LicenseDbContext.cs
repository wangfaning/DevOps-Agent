using Microsoft.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore;

namespace MingXin.GitDesk.License.EntityFrameworkCore;

public class LicenseDbContext : AbpDbContext<LicenseDbContext>
{
    public LicenseDbContext(DbContextOptions<LicenseDbContext> options)
        : base(options)
    {
    }
}
