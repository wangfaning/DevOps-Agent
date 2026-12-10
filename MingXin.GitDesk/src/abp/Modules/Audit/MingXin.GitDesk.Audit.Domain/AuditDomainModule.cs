using Volo.Abp.Domain;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Audit;

[DependsOn(typeof(AbpDddDomainModule))]
public class AuditDomainModule : AbpModule
{
}
