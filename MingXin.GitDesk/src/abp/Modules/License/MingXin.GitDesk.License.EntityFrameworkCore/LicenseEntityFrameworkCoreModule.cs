using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.License;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.License.EntityFrameworkCore;

[DependsOn(typeof(LicenseDomainModule), typeof(AbpEntityFrameworkCoreModule))]
public class LicenseEntityFrameworkCoreModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAbpDbContext<LicenseDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
