using System;
using MingXin.GitDesk.Workspace.Domain;
using Shouldly;
using Xunit;

namespace MingXin.GitDesk.Workspace;

public class TeamWorkspaceTests
{
    [Fact]
    public void Should_Create_Active_Workspace_And_Trim_Name()
    {
        var workspace = new TeamWorkspace(
            Guid.NewGuid(),
            tenantId: null,
            name: "  上海研发工作区  ",
            description: "  GitDesk 首个团队工作区  ");

        workspace.Name.ShouldBe("上海研发工作区");
        workspace.Description.ShouldBe("GitDesk 首个团队工作区");
        workspace.IsActive.ShouldBeTrue();
    }

    [Fact]
    public void Should_Reject_Empty_Name()
    {
        Should.Throw<ArgumentException>(() =>
            new TeamWorkspace(Guid.NewGuid(), tenantId: null, name: "   "));
    }

    [Fact]
    public void Should_Deactivate_And_Activate()
    {
        var workspace = new TeamWorkspace(Guid.NewGuid(), tenantId: null, name: "Workspace");

        workspace.Deactivate().IsActive.ShouldBeFalse();
        workspace.Activate().IsActive.ShouldBeTrue();
    }
}
