using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.EntityFrameworkCore;
using MingXin.GitDesk.Workspace;
using MingXin.GitDesk.Workspace.Data;
using MingXin.GitDesk.Workspace.EntityFrameworkCore;
using Volo.Abp.Autofac;
using Volo.Abp.Data;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.DbMigrator;

[DependsOn(
    typeof(AbpAutofacModule),
    typeof(GitDeskEntityFrameworkCoreModule),
    typeof(GitDeskApplicationContractsModule),
    typeof(WorkspaceDomainModule),
    typeof(WorkspaceApplicationContractsModule),
    typeof(WorkspaceEntityFrameworkCoreModule)
)]
public class GitDeskDbMigratorModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.AddTransient<WorkspacePermissionDataSeedContributor>();
        context.Services.AddTransient<IDataSeedContributor, WorkspacePermissionDataSeedContributor>();
    }
}
