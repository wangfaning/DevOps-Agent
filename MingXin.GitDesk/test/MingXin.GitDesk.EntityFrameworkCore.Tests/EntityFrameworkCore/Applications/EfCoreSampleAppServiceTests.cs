using MingXin.GitDesk.Samples;
using Xunit;

namespace MingXin.GitDesk.EntityFrameworkCore.Applications;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class EfCoreSampleAppServiceTests : SampleAppServiceTests<GitDeskEntityFrameworkCoreTestModule>
{

}
