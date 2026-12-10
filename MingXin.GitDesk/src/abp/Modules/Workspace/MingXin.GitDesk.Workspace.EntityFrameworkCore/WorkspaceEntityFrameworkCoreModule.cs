using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.Workspace;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Workspace.EntityFrameworkCore;

[DependsOn(typeof(WorkspaceDomainModule), typeof(AbpEntityFrameworkCoreModule))]
public class WorkspaceEntityFrameworkCoreModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddAbpDbContext<WorkspaceDbContext>(options =>
        {
            options.AddDefaultRepositories(includeAllEntities: true);
        });
    }
}
