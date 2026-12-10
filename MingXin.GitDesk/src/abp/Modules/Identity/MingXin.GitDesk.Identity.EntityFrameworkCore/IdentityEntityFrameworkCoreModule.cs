using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.Identity;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Identity.EntityFrameworkCore;

[DependsOn(typeof(IdentityDomainModule), typeof(AbpEntityFrameworkCoreModule))]
public class IdentityEntityFrameworkCoreModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAbpDbContext<IdentityDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
