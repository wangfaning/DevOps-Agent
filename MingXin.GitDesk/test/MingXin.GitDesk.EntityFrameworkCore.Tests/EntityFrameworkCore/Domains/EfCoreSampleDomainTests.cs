using MingXin.GitDesk.Samples;
using Xunit;

namespace MingXin.GitDesk.EntityFrameworkCore.Domains;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class EfCoreSampleDomainTests : SampleDomainTests<GitDeskEntityFrameworkCoreTestModule>
{

}
