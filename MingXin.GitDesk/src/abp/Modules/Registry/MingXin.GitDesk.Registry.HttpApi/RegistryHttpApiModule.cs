using MingXin.GitDesk.Registry;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Registry.HttpApi;

[DependsOn(typeof(RegistryApplicationModule), typeof(AbpAspNetCoreMvcModule))]
public class RegistryHttpApiModule : AbpModule
{
}
