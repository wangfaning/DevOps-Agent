using MingXin.GitDesk.Policy;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Policy.HttpApi;

[DependsOn(typeof(PolicyApplicationModule), typeof(AbpAspNetCoreMvcModule))]
public class PolicyHttpApiModule : AbpModule
{
}
