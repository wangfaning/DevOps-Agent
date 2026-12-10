using Volo.Abp.Application;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Audit;

[DependsOn(typeof(AuditDomainModule), typeof(AbpDddApplicationModule))]
public class AuditApplicationModule : AbpModule
{
}
