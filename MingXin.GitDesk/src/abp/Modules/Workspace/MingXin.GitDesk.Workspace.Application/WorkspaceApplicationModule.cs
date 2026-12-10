using Volo.Abp.Application;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Workspace;

[DependsOn(
    typeof(WorkspaceDomainModule),
    typeof(WorkspaceApplicationContractsModule),
    typeof(AbpDddApplicationModule))]
public class WorkspaceApplicationModule : AbpModule
{
}
