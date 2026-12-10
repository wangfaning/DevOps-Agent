using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.Workspace.EntityFrameworkCore;
using Volo.Abp;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;

namespace MingXin.GitDesk.Workspace;

/// <summary>
/// Workspace 应用层集成测试模块：只装载 Workspace 应用与 EF Core，
/// 使用 EF InMemory 数据库，避免测试依赖真实 SQL Server。
/// </summary>
[DependsOn(
    typeof(WorkspaceApplicationModule),
    typeof(WorkspaceEntityFrameworkCoreModule),
    typeof(GitDeskTestBaseModule)
)]
public class WorkspaceApplicationTestModule : AbpModule
{
    private readonly string _databaseName = $"WorkspaceTests_{Guid.NewGuid():N}";

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        Configure<AbpDbContextOptions>(options =>
        {
            options.Configure(ctx =>
            {
                ctx.DbContextOptions.UseInMemoryDatabase(_databaseName);
            });
        });
    }

    public override void OnApplicationInitialization(ApplicationInitializationContext context)
    {
        using var scope = context.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<WorkspaceDbContext>();
        dbContext.Database.EnsureCreated();
    }
}
