using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.Policy;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Policy.EntityFrameworkCore;

[DependsOn(typeof(PolicyDomainModule), typeof(AbpEntityFrameworkCoreModule))]
public class PolicyEntityFrameworkCoreModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAbpDbContext<PolicyDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
