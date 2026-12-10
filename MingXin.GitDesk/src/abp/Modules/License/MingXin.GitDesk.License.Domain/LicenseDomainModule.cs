using Volo.Abp.Domain;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.License;

[DependsOn(typeof(AbpDddDomainModule))]
public class LicenseDomainModule : AbpModule
{
}
