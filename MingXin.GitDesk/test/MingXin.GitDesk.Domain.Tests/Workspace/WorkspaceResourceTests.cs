using System;
using System.Linq;
using MingXin.GitDesk.Workspace.Domain;
using Shouldly;
using Xunit;

namespace MingXin.GitDesk.Workspace;

public class WorkspaceResourceTests
{
    [Fact]
    public void Should_Create_Resource_With_Normalized_Tags()
    {
        var resource = new WorkspaceResource(
            Guid.NewGuid(),
            workspaceId: Guid.NewGuid(),
            tenantId: null,
            WorkspaceResourceType.GitRepository,
            "  主仓库  ",
            "  https://github.com/example/gitdesk  ",
            "{\"provider\":\"github\"}");

        resource.SetTags(new[] { " git ", "git", "core", "" });

        resource.Name.ShouldBe("主仓库");
        resource.Endpoint.ShouldBe("https://github.com/example/gitdesk");
        resource.IsEnabled.ShouldBeTrue();
        resource.Tags.ShouldBe(new[] { "git", "core" });
    }

    [Fact]
    public void Should_Reject_Invalid_Metadata_Json()
    {
        Should.Throw<ArgumentException>(() =>
            new WorkspaceResource(
                Guid.NewGuid(),
                Guid.NewGuid(),
                null,
                WorkspaceResourceType.Database,
                "开发库",
                "127.0.0.1:1433/GitDesk",
                "{not-json}"));
    }

    [Fact]
    public void Should_Reject_Too_Many_Tags()
    {
        var resource = new WorkspaceResource(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            WorkspaceResourceType.SshHost,
            "构建机",
            "build-01.example.com:22");

        var tags = Enumerable.Range(1, WorkspaceResourceConsts.MaxTagCount + 1)
            .Select(index => $"tag-{index}");

        Should.Throw<ArgumentException>(() => resource.SetTags(tags));
    }

    [Fact]
    public void Should_Deactivate_And_Activate()
    {
        var resource = new WorkspaceResource(
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            WorkspaceResourceType.DockerEndpoint,
            "本地 Docker",
            "unix:///var/run/docker.sock");

        resource.Deactivate().IsEnabled.ShouldBeFalse();
        resource.Activate().IsEnabled.ShouldBeTrue();
    }
}
