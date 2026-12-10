using System.Linq;
using System.Threading.Tasks;
using MingXin.GitDesk.Workspace.Permissions;
using Shouldly;
using Volo.Abp.Authorization.Permissions;
using Xunit;

namespace MingXin.GitDesk.Workspace.Tests;

public class WorkspacePermissionDefinitionTests : GitDeskApplicationTestBase<WorkspaceApplicationTestModule>
{
    [Fact]
    public async Task Should_Define_Workspace_Permissions()
    {
        var permissionManager = GetRequiredService<IPermissionDefinitionManager>();

        var groups = await permissionManager.GetGroupsAsync();
        groups.ShouldContain(x => x.Name == WorkspacePermissions.GroupName);

        var createWorkspace = await permissionManager.GetAsync(
            WorkspacePermissions.TeamWorkspaces.Create);
        createWorkspace.ShouldNotBeNull();

        var deleteResource = await permissionManager.GetAsync(
            WorkspacePermissions.Resources.Delete);
        deleteResource.ShouldNotBeNull();
    }
}
