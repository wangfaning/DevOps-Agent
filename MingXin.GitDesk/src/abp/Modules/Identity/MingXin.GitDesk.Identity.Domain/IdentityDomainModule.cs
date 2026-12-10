using Volo.Abp.Domain;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Identity;

[DependsOn(typeof(AbpDddDomainModule))]
public class IdentityDomainModule : AbpModule
{
}
