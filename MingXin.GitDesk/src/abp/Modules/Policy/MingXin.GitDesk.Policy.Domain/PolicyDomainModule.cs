using Volo.Abp.Domain;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Policy;

[DependsOn(typeof(AbpDddDomainModule))]
public class PolicyDomainModule : AbpModule
{
}
