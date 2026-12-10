using Volo.Abp.Authorization;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Workspace;

[DependsOn(typeof(AbpAuthorizationModule))]
public class WorkspaceApplicationContractsModule : AbpModule
{
}
