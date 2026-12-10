using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MingXin.GitDesk.Workspace.Permissions;
using Serilog;
using Serilog.Events;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Identity;

namespace MingXin.GitDesk.Web;

public class Program
{
    public async static Task<int> Main(string[] args)
    {
        Log.Logger = new LoggerConfiguration()
            .WriteTo.Async(c => c.File("Logs/logs.txt"))
            .WriteTo.Async(c => c.Console())
            .CreateBootstrapLogger();

        try
        {
            Log.Information("Starting web host.");
            var builder = WebApplication.CreateBuilder(args);
            builder.Host
                .AddAppSettingsSecretsJson()
                .UseAutofac()
                .UseSerilog((context, services, loggerConfiguration) =>
                {
                    loggerConfiguration
                        .ReadFrom.Configuration(context.Configuration)
                        .ReadFrom.Services(services)
                        .WriteTo.Async(c => c.File("Logs/logs.txt"))
                        .WriteTo.Async(c => c.Console());
                });
            await builder.AddApplicationAsync<GitDeskWebModule>();
            var app = builder.Build();
            await app.InitializeApplicationAsync();
            await WarmUpPermissionsAsync(app);
            await app.RunAsync();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Host terminated unexpectedly!");
            return 1;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    /// <summary>
    /// 预热权限定义与权限判定路径。
    /// 冷启动后若多个受保护请求同时首次到达，权限定义的懒初始化与权限存储的首次查询会并发竞争，
    /// 部分请求被判为未授权（403、空响应体、无异常日志）。在启动阶段单线程跑一遍即可消除该窗口。
    /// </summary>
    private static async Task WarmUpPermissionsAsync(IHost app)
    {
        try
        {
            using var scope = app.Services.CreateScope();
            var services = scope.ServiceProvider;

            // 触发权限组/权限定义的懒初始化
            var definitionManager = services.GetRequiredService<IPermissionDefinitionManager>();
            var definitions = await definitionManager.GetPermissionsAsync();
            Log.Information("Permission definitions warmed up: {PermissionCount} permissions.", definitions.Count);

            var userRepository = services.GetRequiredService<IIdentityUserRepository>();
            var admin = await userRepository.FindByNormalizedUserNameAsync("ADMIN");
            if (admin == null)
            {
                Log.Warning("Permission warm-up skipped: default admin user not found.");
                return;
            }

            var permissionStore = services.GetRequiredService<IPermissionStore>();
            var providerName = UserPermissionValueProvider.ProviderName;
            var providerKey = admin.Id.ToString();
            var permissionNames = new[]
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

            foreach (var permissionName in permissionNames)
            {
                try
                {
                    await permissionStore.IsGrantedAsync(permissionName, providerName, providerKey);
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Permission warm-up failed for {Permission}.", permissionName);
                }
            }

            Log.Information("Permission check path warmed up for {PermissionCount} permissions.", permissionNames.Length);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Permission warm-up skipped.");
        }
    }
}
