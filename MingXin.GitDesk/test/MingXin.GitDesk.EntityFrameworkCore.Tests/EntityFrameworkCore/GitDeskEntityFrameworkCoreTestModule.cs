using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MingXin.GitDesk.Workspace.EntityFrameworkCore;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore.Sqlite;
using Volo.Abp.FeatureManagement;
using Volo.Abp.Modularity;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Uow;

namespace MingXin.GitDesk.EntityFrameworkCore;

[DependsOn(
    typeof(GitDeskApplicationTestModule),
    typeof(GitDeskEntityFrameworkCoreModule),
    typeof(AbpEntityFrameworkCoreSqliteModule)
)]
public class GitDeskEntityFrameworkCoreTestModule : AbpModule
{
    private AbpUnitTestSqliteDatabase? _database;

    public override void PreConfigureServices(ServiceConfigurationContext context)
    {
        PreConfigure<AbpSqliteOptions>(x => x.BusyTimeout = null);
    }

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        Configure<FeatureManagementOptions>(options =>
        {
            options.SaveStaticFeaturesToDatabase = false;
            options.IsDynamicFeatureStoreEnabled = false;
        });
        Configure<PermissionManagementOptions>(options =>
        {
            options.SaveStaticPermissionsToDatabase = false;
            options.IsDynamicPermissionStoreEnabled = false;
        });
        context.Services.AddAlwaysDisableUnitOfWorkTransaction();

        ConfigureInMemorySqlite(context.Services);

    }

    private void ConfigureInMemorySqlite(IServiceCollection services)
    {
        _database = new AbpUnitTestSqliteDatabase();
        _database.CreateTables(
            new GitDeskDbContext(new DbContextOptionsBuilder<GitDeskDbContext>().UseSqlite(_database.ConnectionString).Options));

        CreateWorkspaceTables(_database);

        services.Configure<AbpDbConnectionOptions>(options =>
        {
            options.ConnectionStrings.Default = _database.ConnectionString;
        });

        services.Configure<AbpDbContextOptions>(options =>
        {
            options.Configure(context =>
            {
                context.UseSqlite();
            });
        });
    }

    private static void CreateWorkspaceTables(AbpUnitTestSqliteDatabase database)
    {
        var options = new DbContextOptionsBuilder<WorkspaceDbContext>()
            .UseSqlite(database.ConnectionString)
            .Options;

        using var context = new WorkspaceDbContext(options);
        context.Database.ExecuteSqlRaw(context.Database.GenerateCreateScript());
    }

    public override void OnApplicationShutdown(ApplicationShutdownContext context)
    {
        _database?.Dispose();
    }
}
