using MingXin.GitDesk.Audit;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Audit.HttpApi;

[DependsOn(typeof(AuditApplicationModule), typeof(AbpAspNetCoreMvcModule))]
public class AuditHttpApiModule : AbpModule
{
}
