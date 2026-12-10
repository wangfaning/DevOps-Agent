using Volo.Abp.Domain;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Registry;

[DependsOn(typeof(AbpDddDomainModule))]
public class RegistryDomainModule : AbpModule
{
}
