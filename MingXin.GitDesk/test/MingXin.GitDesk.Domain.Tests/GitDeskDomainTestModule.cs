using Volo.Abp.Modularity;

namespace MingXin.GitDesk;

[DependsOn(
    typeof(GitDeskDomainModule),
    typeof(GitDeskTestBaseModule)
)]
public class GitDeskDomainTestModule : AbpModule
{

}
