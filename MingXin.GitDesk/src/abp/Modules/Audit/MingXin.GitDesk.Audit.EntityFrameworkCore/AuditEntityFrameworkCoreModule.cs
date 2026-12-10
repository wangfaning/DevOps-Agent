using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.Audit;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Audit.EntityFrameworkCore;

[DependsOn(typeof(AuditDomainModule), typeof(AbpEntityFrameworkCoreModule))]
public class AuditEntityFrameworkCoreModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAbpDbContext<AuditDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
