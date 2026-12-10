using Xunit;

namespace MingXin.GitDesk.EntityFrameworkCore;

[CollectionDefinition(GitDeskTestConsts.CollectionDefinitionName)]
public class GitDeskEntityFrameworkCoreCollection : ICollectionFixture<GitDeskEntityFrameworkCoreFixture>
{

}
