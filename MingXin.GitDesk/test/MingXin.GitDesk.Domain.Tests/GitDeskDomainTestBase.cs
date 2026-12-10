using Volo.Abp.Modularity;

namespace MingXin.GitDesk;

/* Inherit from this class for your domain layer tests. */
public abstract class GitDeskDomainTestBase<TStartupModule> : GitDeskTestBase<TStartupModule>
    where TStartupModule : IAbpModule
{

}
