using MingXin.GitDesk.Workspace.Permissions;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Localization;

namespace MingXin.GitDesk.Workspace.Permissions;

/// <summary>
/// 注册 Workspace 模块权限：工作区与工作区资源各自拥有读、增、改、删四项。
/// </summary>
public class WorkspacePermissionDefinitionProvider : PermissionDefinitionProvider
{
    public override void Define(IPermissionDefinitionContext context)
    {
        var group = context.AddGroup(
            WorkspacePermissions.GroupName,
            L("Permission:Workspace"));

        var teamWorkspaces = group.AddPermission(
            WorkspacePermissions.TeamWorkspaces.Default,
            L("Permission:TeamWorkspaces"));
        teamWorkspaces.AddChild(
            WorkspacePermissions.TeamWorkspaces.Create,
            L("Permission:TeamWorkspaces.Create"));
        teamWorkspaces.AddChild(
            WorkspacePermissions.TeamWorkspaces.Update,
            L("Permission:TeamWorkspaces.Update"));
        teamWorkspaces.AddChild(
            WorkspacePermissions.TeamWorkspaces.Delete,
            L("Permission:TeamWorkspaces.Delete"));

        var resources = group.AddPermission(
            WorkspacePermissions.Resources.Default,
            L("Permission:Resources"));
        resources.AddChild(
            WorkspacePermissions.Resources.Create,
            L("Permission:Resources.Create"));
        resources.AddChild(
            WorkspacePermissions.Resources.Update,
            L("Permission:Resources.Update"));
        resources.AddChild(
            WorkspacePermissions.Resources.Delete,
            L("Permission:Resources.Delete"));
    }

    private static LocalizableString L(string name)
    {
        return LocalizableString.Create<WorkspaceLocalizationResource>(name);
    }
}
