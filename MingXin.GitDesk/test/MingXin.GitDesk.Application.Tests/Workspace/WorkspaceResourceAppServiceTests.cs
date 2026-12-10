using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MingXin.GitDesk.Workspace.Contracts;
using MingXin.GitDesk.Workspace.Domain;
using Shouldly;
using Volo.Abp.Domain.Entities;
using Xunit;

namespace MingXin.GitDesk.Workspace.Tests;

public class WorkspaceResourceAppServiceTests : GitDeskApplicationTestBase<WorkspaceApplicationTestModule>
{
    private readonly ITeamWorkspaceAppService _workspaceAppService;
    private readonly IWorkspaceResourceAppService _resourceAppService;

    public WorkspaceResourceAppServiceTests()
    {
        _workspaceAppService = GetRequiredService<ITeamWorkspaceAppService>();
        _resourceAppService = GetRequiredService<IWorkspaceResourceAppService>();
    }

    [Fact]
    public async Task Should_Crud_Workspace_Resources()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var workspace = await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
            {
                Name = "资源集成测试工作区",
                Description = "WorkspaceResourceAppServiceTests"
            });

            var git = await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.GitRepository,
                Name = "GitDesk 主仓库",
                Endpoint = "https://github.com/example/gitdesk",
                MetadataJson = "{\"provider\":\"github\",\"defaultBranch\":\"main\"}",
                Tags = new List<string> { "git", "core" }
            });

            await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.Database,
                Name = "GitDesk 开发库",
                Endpoint = "127.0.0.1:1433/GitDesk",
                MetadataJson = "{\"provider\":\"sqlserver\"}",
                Tags = new List<string> { "db" }
            });

            await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.SshHost,
                Name = "构建机 SSH",
                Endpoint = "build-01.example.com:22",
                Tags = new List<string> { "ssh" }
            });

            await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.DockerEndpoint,
                Name = "本地 Docker",
                Endpoint = "unix:///var/run/docker.sock",
                Tags = new List<string> { "docker" }
            });

            var all = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { MaxResultCount = 100 });

            all.TotalCount.ShouldBe(4);
            all.Items.Select(x => x.Type).ShouldContain(WorkspaceResourceType.GitRepository);

            var gitOnly = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput
                {
                    Type = WorkspaceResourceType.GitRepository,
                    MaxResultCount = 100
                });

            gitOnly.TotalCount.ShouldBe(1);
            gitOnly.Items.Single().Name.ShouldBe("GitDesk 主仓库");

            var detail = await _resourceAppService.GetAsync(workspace.Id, git.Id);
            detail.MetadataJson.ShouldBe("{\"provider\":\"github\",\"defaultBranch\":\"main\"}");
            detail.Tags.ShouldBe(new[] { "core", "git" });

            var updated = await _resourceAppService.UpdateAsync(workspace.Id, git.Id, new UpdateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.GitRepository,
                Name = "GitDesk 主仓库-已更新",
                Endpoint = "https://github.com/example/gitdesk",
                MetadataJson = "{\"provider\":\"github\",\"defaultBranch\":\"develop\"}",
                IsEnabled = false,
                Tags = new List<string> { "git", "core", "updated" }
            });

            updated.Name.ShouldBe("GitDesk 主仓库-已更新");
            updated.IsEnabled.ShouldBeFalse();
            updated.Tags.ShouldBe(new[] { "core", "git", "updated" });

            await _resourceAppService.DeleteAsync(workspace.Id, git.Id);

            var afterDelete = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { MaxResultCount = 100 });

            afterDelete.TotalCount.ShouldBe(3);
        });
    }

    [Fact]
    public async Task Should_Filter_By_Tag_And_Sync_Tag_Rows_On_Update_And_Delete()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var workspace = await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
            {
                Name = "标签检索工作区"
            });

            var git = await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.GitRepository,
                Name = "带 core 标签的仓库",
                Endpoint = "https://github.com/example/core",
                Tags = new List<string> { "git", "core" }
            });

            await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.Database,
                Name = "带 core 标签的库",
                Endpoint = "127.0.0.1:1433/Core",
                Tags = new List<string> { "db", "core" }
            });

            await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.SshHost,
                Name = "无 core 标签的主机",
                Endpoint = "build-02.example.com:22",
                Tags = new List<string> { "ssh" }
            });

            var coreOnly = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Tag = "core", MaxResultCount = 100 });

            coreOnly.TotalCount.ShouldBe(2);
            coreOnly.Items.Select(x => x.Name).ShouldContain("带 core 标签的仓库");

            var missing = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Tag = "not-exists", MaxResultCount = 100 });

            missing.TotalCount.ShouldBe(0);

            var detail = await _resourceAppService.GetAsync(workspace.Id, git.Id);
            detail.Tags.ShouldBe(new[] { "core", "git" });

            await _resourceAppService.UpdateAsync(workspace.Id, git.Id, new UpdateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.GitRepository,
                Name = "带 core 标签的仓库",
                Endpoint = "https://github.com/example/core",
                IsEnabled = true,
                Tags = new List<string> { "git", "updated" }
            });

            var coreAfterUpdate = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Tag = "core", MaxResultCount = 100 });

            coreAfterUpdate.TotalCount.ShouldBe(1);
            coreAfterUpdate.Items.Single().Name.ShouldBe("带 core 标签的库");

            var updatedTag = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Tag = "updated", MaxResultCount = 100 });

            updatedTag.TotalCount.ShouldBe(1);
            updatedTag.Items.Single().Name.ShouldBe("带 core 标签的仓库");

            await _resourceAppService.DeleteAsync(workspace.Id, git.Id);

            var updatedAfterDelete = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Tag = "updated", MaxResultCount = 100 });

            updatedAfterDelete.TotalCount.ShouldBe(0);
        });
    }

    [Fact]
    public async Task Should_Page_And_Sort_Resources_In_Database_Query()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var workspace = await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
            {
                Name = "分页排序工作区"
            });

            for (var index = 1; index <= 5; index++)
            {
                await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
                {
                    Type = WorkspaceResourceType.GitRepository,
                    Name = $"分页资源-{index:00}",
                    Endpoint = $"https://github.com/example/page-{index}"
                });
            }

            var page1 = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput
                {
                    Sorting = "name",
                    SkipCount = 0,
                    MaxResultCount = 2
                });

            page1.TotalCount.ShouldBe(5);
            page1.Items.Count.ShouldBe(2);
            page1.Items[0].Name.ShouldBe("分页资源-01");

            var page2 = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput
                {
                    Sorting = "name",
                    SkipCount = 2,
                    MaxResultCount = 2
                });

            page2.TotalCount.ShouldBe(5);
            page2.Items.Count.ShouldBe(2);
            page1.Items.Select(x => x.Id).Intersect(page2.Items.Select(x => x.Id)).ShouldBeEmpty();

            var page3 = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput
                {
                    Sorting = "name",
                    SkipCount = 4,
                    MaxResultCount = 2
                });

            page3.TotalCount.ShouldBe(5);
            page3.Items.Count.ShouldBe(1);
            page3.Items[0].Name.ShouldBe("分页资源-05");

            var descending = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput
                {
                    Sorting = "-name",
                    MaxResultCount = 2
                });

            descending.TotalCount.ShouldBe(5);
            descending.Items[0].Name.ShouldBe("分页资源-05");

            // 非法排序字段必须回退到名称升序，而不是抛错或泄漏到 Dynamic LINQ。
            var unsafeSorting = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput
                {
                    Sorting = "name desc, (select 1)",
                    MaxResultCount = 2
                });

            unsafeSorting.TotalCount.ShouldBe(5);
            unsafeSorting.Items[0].Name.ShouldBe("分页资源-01");
        });
    }

    [Fact]
    public async Task Should_Filter_By_Keyword_On_Name_And_Endpoint()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var workspace = await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
            {
                Name = "关键字检索工作区"
            });

            await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.GitRepository,
                Name = "GitDesk 主仓库",
                Endpoint = "https://github.com/example/gitdesk",
                Tags = new List<string> { "core" }
            });

            await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.SshHost,
                Name = "构建机",
                Endpoint = "build-01.example.com:22",
                Tags = new List<string> { "core" }
            });

            await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = WorkspaceResourceType.Database,
                Name = "开发库",
                Endpoint = "127.0.0.1:1433/GitDesk",
                Tags = new List<string> { "db" }
            });

            var byEndpoint = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Keyword = "build", MaxResultCount = 100 });

            byEndpoint.TotalCount.ShouldBe(1);
            byEndpoint.Items.Single().Name.ShouldBe("构建机");

            // 名称与地址都参与匹配，且大小写不敏感。
            var byUpper = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Keyword = "GITHUB", MaxResultCount = 100 });

            byUpper.TotalCount.ShouldBe(1);
            byUpper.Items.Single().Name.ShouldBe("GitDesk 主仓库");

            var byName = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Keyword = "开发", MaxResultCount = 100 });

            byName.TotalCount.ShouldBe(1);
            byName.Items.Single().Name.ShouldBe("开发库");

            var missing = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput { Keyword = "no-such-resource", MaxResultCount = 100 });

            missing.TotalCount.ShouldBe(0);

            // 关键字与标签同时生效。
            var keywordAndTag = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput
                {
                    Keyword = "GitDesk",
                    Tag = "core",
                    MaxResultCount = 100
                });

            keywordAndTag.TotalCount.ShouldBe(1);
            keywordAndTag.Items.Single().Name.ShouldBe("GitDesk 主仓库");

            // 超长关键字被截断而不是抛错或泄漏进 SQL。
            var tooLong = await _resourceAppService.GetListAsync(
                workspace.Id,
                new WorkspaceResourceListInput
                {
                    Keyword = new string('x', WorkspaceResourceConsts.MaxNameLength + 50),
                    MaxResultCount = 100
                });

            tooLong.TotalCount.ShouldBe(0);
        });
    }

    [Fact]
    public async Task Should_Reject_Resource_When_Workspace_Does_Not_Exist()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            await Should.ThrowAsync<EntityNotFoundException>(async () =>
            {
                await _resourceAppService.CreateAsync(Guid.NewGuid(), new CreateWorkspaceResourceDto
                {
                    Type = WorkspaceResourceType.GitRepository,
                    Name = "不存在工作区的资源",
                    Endpoint = "https://github.com/example/missing"
                });
            });
        });
    }

    [Fact]
    public async Task Should_Reject_Invalid_Metadata_Json_And_Too_Many_Tags()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var workspace = await _workspaceAppService.CreateAsync(new CreateTeamWorkspaceDto
            {
                Name = "资源校验失败工作区"
            });

            await Should.ThrowAsync<ArgumentException>(async () =>
            {
                await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
                {
                    Type = WorkspaceResourceType.Database,
                    Name = "非法元数据",
                    Endpoint = "127.0.0.1:1433/GitDesk",
                    MetadataJson = "{not-json}"
                });
            });

            await Should.ThrowAsync<ArgumentException>(async () =>
            {
                await _resourceAppService.CreateAsync(workspace.Id, new CreateWorkspaceResourceDto
                {
                    Type = WorkspaceResourceType.SshHost,
                    Name = "标签超限",
                    Endpoint = "build-01.example.com:22",
                    Tags = Enumerable.Range(1, WorkspaceResourceConsts.MaxTagCount + 1)
                        .Select(index => $"tag-{index}")
                        .ToList()
                });
            });
        });
    }
}
