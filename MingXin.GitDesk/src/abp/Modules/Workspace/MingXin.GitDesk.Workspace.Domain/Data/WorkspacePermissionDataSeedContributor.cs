using System.Threading.Tasks;
using MingXin.GitDesk.Workspace.Permissions;
using Volo.Abp.Data;
using Volo.Abp.PermissionManagement;

namespace MingXin.GitDesk.Workspace.Data;

/// <summary>
/// 为内置 admin 角色授予 Workspace 模块权限，保证首次部署后管理端可立即使用。
/// 业务用户与自定义角色仍通过权限管理界面按需授权。
/// 本贡献器仅在 DbMigrator 中显式注册，避免应用层测试被权限存储依赖污染。
/// </summary>
public class WorkspacePermissionDataSeedContributor : IDataSeedContributor
{
    private const string RoleProviderName = "R";
    private const string AdminRoleName = "admin";

    private readonly IPermissionManager _permissionManager;

    public WorkspacePermissionDataSeedContributor(IPermissionManager permissionManager)
    {
        _permissionManager = permissionManager;
    }

    public async Task SeedAsync(DataSeedContext context)
    {
        var permissions = new[]
        {
            WorkspacePermissions.TeamWorkspaces.Default,
            WorkspacePermissions.TeamWorkspaces.Create,
            WorkspacePermissions.TeamWorkspaces.Update,
            WorkspacePermissions.TeamWorkspaces.Delete,
            WorkspacePermissions.Resources.Default,
            WorkspacePermissions.Resources.Create,
            WorkspacePermissions.Resources.Update,
            WorkspacePermissions.Resources.Delete
        };

        foreach (var permission in permissions)
        {
            await _permissionManager.SetAsync(
                permission,
                RoleProviderName,
                AdminRoleName,
                isGranted: true);
        }
    }
}
