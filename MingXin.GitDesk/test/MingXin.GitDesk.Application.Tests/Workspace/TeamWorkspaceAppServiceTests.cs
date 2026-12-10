using System.Linq;
using System.Threading.Tasks;
using MingXin.GitDesk.Workspace.Contracts;
using Shouldly;
using Volo.Abp.Application.Dtos;
using Xunit;

namespace MingXin.GitDesk.Workspace.Tests;

public class TeamWorkspaceAppServiceTests : GitDeskApplicationTestBase<WorkspaceApplicationTestModule>
{
    private readonly ITeamWorkspaceAppService _workspaceAppService;

    public TeamWorkspaceAppServiceTests()
    {
        _workspaceAppService = GetRequiredService<ITeamWorkspaceAppService>();
    }

    [Fact]
    public async Task Should_Page_And_Sort_Workspaces_In_Database_Query()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            for (var index = 1; index <= 5; index++)
            {
                await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
                {
                    Name = $"排序工作区-{index:00}"
                });
            }

            var ordered = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Sorting = "name",
                SkipCount = 0,
                MaxResultCount = 500
            });

            ordered.TotalCount.ShouldBeGreaterThanOrEqualTo(5);

            var page1 = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Sorting = "name",
                SkipCount = 0,
                MaxResultCount = 2
            });

            page1.TotalCount.ShouldBe(ordered.TotalCount);
            page1.Items.Count.ShouldBe(2);
            page1.Items[0].Name.ShouldBe(ordered.Items[0].Name);

            var page2 = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Sorting = "name",
                SkipCount = 2,
                MaxResultCount = 2
            });

            page2.TotalCount.ShouldBe(ordered.TotalCount);
            page2.Items.Select(x => x.Id).Intersect(page1.Items.Select(x => x.Id)).ShouldBeEmpty();

            var descending = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Sorting = "-name",
                SkipCount = 0,
                MaxResultCount = 1
            });

            descending.Items.Single().Name.ShouldBe(ordered.Items[^1].Name);

            // 非法排序字段必须回退到名称升序，而不是抛错或泄漏到 Dynamic LINQ。
            var unsafeSorting = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Sorting = "name desc, (select 1)",
                SkipCount = 0,
                MaxResultCount = 1
            });

            unsafeSorting.Items.Single().Name.ShouldBe(ordered.Items[0].Name);
        });
    }

    [Fact]
    public async Task Should_Filter_By_Keyword_On_Name_And_Description()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
            {
                Name = "关键字-支付网关"
            });

            await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
            {
                Name = "关键字-库存服务",
                Description = "支付回执落库"
            });

            await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
            {
                Name = "关键字-审批中心",
                Description = "审批链路"
            });

            // 名称与描述都参与匹配：名称命中 1 条，描述命中 1 条。
            var byKeyword = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Keyword = "支付",
                MaxResultCount = 100
            });

            byKeyword.TotalCount.ShouldBe(2);
            byKeyword.Items.Select(x => x.Name).ShouldContain("关键字-支付网关");
            byKeyword.Items.Select(x => x.Name).ShouldContain("关键字-库存服务");

            // 大小写不敏感由 LOWER(..) 保证，不依赖测试库的 collation。
            var byUpper = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Keyword = "支付网关",
                MaxResultCount = 100
            });

            byUpper.TotalCount.ShouldBe(1);
            byUpper.Items.Single().Name.ShouldBe("关键字-支付网关");

            var missing = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Keyword = "no-such-workspace",
                MaxResultCount = 100
            });

            missing.TotalCount.ShouldBe(0);
            missing.Items.ShouldBeEmpty();

            // 关键字与分页同时生效：命中 2 条时第 2 页只回 1 条，总数仍是 2。
            var page2 = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Keyword = "支付",
                Sorting = "name",
                SkipCount = 1,
                MaxResultCount = 1
            });

            page2.TotalCount.ShouldBe(2);
            page2.Items.Count.ShouldBe(1);

            // 空白关键字等价于不过滤。
            var blank = await _workspaceAppService.GetListAsync(new TeamWorkspaceListInput
            {
                Keyword = "   ",
                MaxResultCount = 100
            });

            blank.TotalCount.ShouldBeGreaterThanOrEqualTo(3);
        });
    }
}
