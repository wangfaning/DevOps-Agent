using MingXin.GitDesk.Books;
using Xunit;

namespace MingXin.GitDesk.EntityFrameworkCore.Applications.Books;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class EfCoreBookAppService_Tests : BookAppService_Tests<GitDeskEntityFrameworkCoreTestModule>
{

}