using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MingXin.GitDesk.Data;
using MingXin.GitDesk.Workspace.EntityFrameworkCore;
using Volo.Abp.DependencyInjection;

namespace MingXin.GitDesk.EntityFrameworkCore;

public class EntityFrameworkCoreGitDeskDbSchemaMigrator
    : IGitDeskDbSchemaMigrator, ITransientDependency
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<EntityFrameworkCoreGitDeskDbSchemaMigrator> _logger;

    public EntityFrameworkCoreGitDeskDbSchemaMigrator(
        IServiceProvider serviceProvider,
        ILogger<EntityFrameworkCoreGitDeskDbSchemaMigrator> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task MigrateAsync()
    {
        /* We intentionally resolving the GitDeskDbContext
         * from IServiceProvider (instead of directly injecting it)
         * to properly get the connection string of the current tenant in the
         * current scope.
         */

        var hostDbContext = _serviceProvider.GetRequiredService<GitDeskDbContext>();
        LogStates("GitDeskDbContext", hostDbContext);

        await hostDbContext
            .Database
            .MigrateAsync();

        // Workspace 是独立 DbContext，主 DbContext 不包含其实体；
        // 必须在同一迁移入口内显式迁移，否则全新数据库不会出现工作区表。
        var workspaceDbContext = _serviceProvider.GetRequiredService<WorkspaceDbContext>();
        LogStates("WorkspaceDbContext", workspaceDbContext);

        await workspaceDbContext
            .Database
            .MigrateAsync();
    }

    private void LogStates(string contextName, DbContext context)
    {
        var applied = context.Database.GetAppliedMigrations().ToList();
        var pending = context.Database.GetPendingMigrations().ToList();

        _logger.LogInformation(
            "{Context}: applied=[{Applied}], pending=[{Pending}]",
            contextName,
            string.Join(", ", applied),
            string.Join(", ", pending));
    }
}
