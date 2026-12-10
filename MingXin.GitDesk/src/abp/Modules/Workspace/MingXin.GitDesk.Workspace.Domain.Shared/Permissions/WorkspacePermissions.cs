namespace MingXin.GitDesk.Workspace.Permissions;

/// <summary>
/// Workspace 模块权限名。权限组与全局 GitDesk 权限组分隔，避免模块间冲突。
/// </summary>
public static class WorkspacePermissions
{
    public const string GroupName = "GitDesk.Workspace";

    public static class TeamWorkspaces
    {
        public const string Default = GroupName + ".TeamWorkspaces";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }

    public static class Resources
    {
        public const string Default = GroupName + ".Resources";
        public const string Create = Default + ".Create";
        public const string Update = Default + ".Update";
        public const string Delete = Default + ".Delete";
    }
}
