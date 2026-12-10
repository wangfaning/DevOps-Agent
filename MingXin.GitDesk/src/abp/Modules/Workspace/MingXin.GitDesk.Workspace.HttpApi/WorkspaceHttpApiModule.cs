using MingXin.GitDesk.Workspace;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Workspace.HttpApi;

[DependsOn(typeof(WorkspaceApplicationModule), typeof(AbpAspNetCoreMvcModule))]
public class WorkspaceHttpApiModule : AbpModule
{
}
