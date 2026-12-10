using MingXin.GitDesk.Identity;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Identity.HttpApi;

[DependsOn(typeof(IdentityApplicationModule), typeof(AbpAspNetCoreMvcModule))]
public class IdentityHttpApiModule : AbpModule
{
}
