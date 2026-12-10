using MingXin.GitDesk.Localization;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Localization;
using Volo.Abp.MultiTenancy;

namespace MingXin.GitDesk.Permissions;

public class GitDeskPermissionDefinitionProvider : PermissionDefinitionProvider
{
    public override void Define(IPermissionDefinitionContext context)
    {
        var myGroup = context.AddGroup(GitDeskPermissions.GroupName);

        var booksPermission = myGroup.AddPermission(GitDeskPermissions.Books.Default, L("Permission:Books"));
        booksPermission.AddChild(GitDeskPermissions.Books.Create, L("Permission:Books.Create"));
        booksPermission.AddChild(GitDeskPermissions.Books.Edit, L("Permission:Books.Edit"));
        booksPermission.AddChild(GitDeskPermissions.Books.Delete, L("Permission:Books.Delete"));

        var authorsPermission = myGroup.AddPermission(GitDeskPermissions.Authors.Default, L("Permission:Authors"));
        authorsPermission.AddChild(GitDeskPermissions.Authors.Create, L("Permission:Authors.Create"));
        authorsPermission.AddChild(GitDeskPermissions.Authors.Edit, L("Permission:Authors.Edit"));
        authorsPermission.AddChild(GitDeskPermissions.Authors.Delete, L("Permission:Authors.Delete"));
        //Define your own permissions here. Example:
        //myGroup.AddPermission(GitDeskPermissions.MyPermission1, L("Permission:MyPermission1"));
    }

    private static LocalizableString L(string name)
    {
        return LocalizableString.Create<GitDeskResource>(name);
    }
}
