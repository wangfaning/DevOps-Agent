using Volo.Abp.Modularity;

namespace MingXin.GitDesk;

public abstract class GitDeskApplicationTestBase<TStartupModule> : GitDeskTestBase<TStartupModule>
    where TStartupModule : IAbpModule
{

}
