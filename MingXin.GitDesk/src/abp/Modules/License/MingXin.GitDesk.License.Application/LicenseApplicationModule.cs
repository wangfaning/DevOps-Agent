using Volo.Abp.Application;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.License;

[DependsOn(typeof(LicenseDomainModule), typeof(AbpDddApplicationModule))]
public class LicenseApplicationModule : AbpModule
{
}
