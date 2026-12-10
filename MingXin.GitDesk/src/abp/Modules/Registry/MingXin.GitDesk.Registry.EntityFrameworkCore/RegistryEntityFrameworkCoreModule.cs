using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.Registry;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Registry.EntityFrameworkCore;

[DependsOn(typeof(RegistryDomainModule), typeof(AbpEntityFrameworkCoreModule))]
public class RegistryEntityFrameworkCoreModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAbpDbContext<RegistryDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
