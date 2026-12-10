using MingXin.GitDesk.License;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.License.HttpApi;

[DependsOn(typeof(LicenseApplicationModule), typeof(AbpAspNetCoreMvcModule))]
public class LicenseHttpApiModule : AbpModule
{
}
