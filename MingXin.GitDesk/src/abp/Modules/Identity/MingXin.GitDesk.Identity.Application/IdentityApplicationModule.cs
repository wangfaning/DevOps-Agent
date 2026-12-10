using Volo.Abp.Application;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Identity;

[DependsOn(typeof(IdentityDomainModule), typeof(AbpDddApplicationModule))]
public class IdentityApplicationModule : AbpModule
{
}
