using Volo.Abp.Application;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Registry;

[DependsOn(typeof(RegistryDomainModule), typeof(AbpDddApplicationModule))]
public class RegistryApplicationModule : AbpModule
{
}
