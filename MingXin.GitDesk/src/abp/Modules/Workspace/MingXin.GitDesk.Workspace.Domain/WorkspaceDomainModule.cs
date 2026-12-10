using Volo.Abp.Domain;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Workspace;

[DependsOn(typeof(AbpDddDomainModule))]
public class WorkspaceDomainModule : AbpModule
{
}
