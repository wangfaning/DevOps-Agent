using System.Threading.Tasks;
using Shouldly;
using Xunit;

namespace MingXin.GitDesk.Pages;

[Collection(GitDeskTestConsts.CollectionDefinitionName)]
public class Index_Tests : GitDeskWebTestBase
{
    [Fact]
    public async Task Welcome_Page()
    {
        var response = await GetResponseAsStringAsync("/");
        response.ShouldNotBeNull();
    }
}
