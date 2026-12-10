using Volo.Abp.Modularity;

namespace MingXin.GitDesk;

[DependsOn(
    typeof(GitDeskApplicationModule),
    typeof(GitDeskDomainTestModule)
)]
public class GitDeskApplicationTestModule : AbpModule
{

}
