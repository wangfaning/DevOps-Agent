using Volo.Abp.Application;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Policy;

[DependsOn(typeof(PolicyDomainModule), typeof(AbpDddApplicationModule))]
public class PolicyApplicationModule : AbpModule
{
}
