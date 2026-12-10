using System.Collections.Generic;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MingXin.GitDesk.EntityFrameworkCore;
using MingXin.GitDesk.Web;
using MingXin.GitDesk.Web.Menus;
using MingXin.GitDesk.Workspace.Permissions;
using Volo.Abp;
using Volo.Abp.AspNetCore.TestBase;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Modularity;
using Volo.Abp.OpenIddict;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Threading;
using Volo.Abp.UI.Navigation;

namespace MingXin.GitDesk;

[DependsOn(
    typeof(AbpAspNetCoreTestBaseModule),
    typeof(GitDeskWebModule),
    typeof(GitDeskApplicationTestModule),
    typeof(GitDeskEntityFrameworkCoreTestModule)
)]
public class GitDeskWebTestModule : AbpModule
{
    public override void PreConfigureServices(ServiceConfigurationContext context)
    {
        var builder = new ConfigurationBuilder();
        builder.AddJsonFile("appsettings.json", false);
        builder.AddJsonFile("appsettings.secrets.json", true);
        context.Services.ReplaceConfiguration(builder.Build());

        context.Services.PreConfigure<IMvcBuilder>(builder =>
        {
            builder.PartManager.ApplicationParts.Add(new CompiledRazorAssemblyPart(typeof(GitDeskWebModule).Assembly));
        });

        context.Services.GetPreConfigureActions<OpenIddictServerBuilder>().Clear();
        PreConfigure<AbpOpenIddictAspNetCoreOptions>(options =>
        {
            options.AddDevelopmentEncryptionAndSigningCertificate = true;
        });
    }

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        ConfigureLocalizationServices(context.Services);
        ConfigureNavigationServices(context.Services);

        // 测试基座默认 AddAlwaysAllowAuthorization，会绕过 [Authorize] 权限点。
        // 这里恢复真实授权服务，测试用 OpenIddict 真实令牌验证 401/200/403。
        context.Services.Replace(
            ServiceDescriptor.Scoped<IAuthorizationService, DefaultAuthorizationService>());
        context.Services.Replace(
            ServiceDescriptor.Scoped<IPermissionChecker, PermissionChecker>());
    }

    public override void OnApplicationInitialization(ApplicationInitializationContext context)
    {
        AsyncHelper.RunSync(async () =>
        {
            using var scope = context.ServiceProvider.CreateScope();
            var permissionManager = scope.ServiceProvider.GetRequiredService<IPermissionManager>();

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
                await permissionManager.SetAsync(permission, "R", "admin", true);
                await permissionManager.SetAsync(permission, "U", "admin", true);
            }
        });
    }

    private static void ConfigureLocalizationServices(IServiceCollection services)
    {
        var cultures = new List<CultureInfo> { new CultureInfo("en"), new CultureInfo("tr") };
        services.Configure<RequestLocalizationOptions>(options =>
        {
            options.DefaultRequestCulture = new RequestCulture("en");
            options.SupportedCultures = cultures;
            options.SupportedUICultures = cultures;
        });
    }

    private static void ConfigureNavigationServices(IServiceCollection services)
    {
        services.Configure<AbpNavigationOptions>(options =>
        {
            options.MenuContributors.Add(new GitDeskMenuContributor());
        });
    }
}
