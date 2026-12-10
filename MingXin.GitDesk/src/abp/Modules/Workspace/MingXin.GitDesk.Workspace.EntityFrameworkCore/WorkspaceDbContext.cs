using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using MingXin.GitDesk.Workspace.Domain;
using Volo.Abp.Data;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.EntityFrameworkCore.Modeling;

namespace MingXin.GitDesk.Workspace.EntityFrameworkCore;

[ConnectionStringName("Default")]
public class WorkspaceDbContext : AbpDbContext<WorkspaceDbContext>
{
    private static readonly Regex DuplicateKeyValueRegex =
        new(@"duplicate key value is \(([^)]*)\)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public DbSet<TeamWorkspace> TeamWorkspaces => Set<TeamWorkspace>();

    public DbSet<WorkspaceResource> WorkspaceResources => Set<WorkspaceResource>();

    public DbSet<WorkspaceResourceTag> WorkspaceResourceTags => Set<WorkspaceResourceTag>();

    public WorkspaceDbContext(DbContextOptions<WorkspaceDbContext> options)
        : base(options)
    {
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess);
        }
        catch (DbUpdateException exception)
        {
            throw TranslateUniqueViolation(exception);
        }
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }
        catch (DbUpdateException exception)
        {
            throw TranslateUniqueViolation(exception);
        }
    }

    /// <summary>
    /// 唯一索引冲突在 EF Core 里表现为 DbUpdateException，而不是业务可读的错误。
    /// 应用层查重存在并发窗口，最终由数据库兜底，因此在这里把冲突翻译成对应的领域异常，
    /// 让 HTTP 层能返回 409 而不是 500。
    /// </summary>
    private static Exception TranslateUniqueViolation(DbUpdateException exception)
    {
        var message = exception.InnerException?.Message ?? exception.Message;
        if (!message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) &&
            !message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase))
        {
            return exception;
        }

        var name = ExtractDuplicateName(message);

        if (message.Contains("IX_WorkspaceResources_WorkspaceId_Name_Unique") ||
            message.Contains("WorkspaceResources.Name", StringComparison.OrdinalIgnoreCase))
        {
            return new WorkspaceResourceNameAlreadyExistsException(name);
        }

        if (message.Contains("IX_Workspaces_TenantId_Name_Unique") ||
            message.Contains("Workspaces.Name", StringComparison.OrdinalIgnoreCase))
        {
            return new WorkspaceNameAlreadyExistsException(name);
        }

        return exception;
    }

    private static string ExtractDuplicateName(string message)
    {
        var match = DuplicateKeyValueRegex.Match(message);
        if (!match.Success)
        {
            return string.Empty;
        }

        var parts = match.Groups[1].Value.Split(',');
        return parts.Length > 1 ? parts[^1].Trim() : parts[0].Trim();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<TeamWorkspace>(b =>
        {
            b.ToTable("Workspaces");
            b.ConfigureByConvention();

            b.Property(x => x.Name)
                .IsRequired()
                .HasMaxLength(TeamWorkspaceConsts.MaxNameLength);

            b.Property(x => x.Description)
                .HasMaxLength(TeamWorkspaceConsts.MaxDescriptionLength);

            var uniqueNameIndex = b.HasIndex(x => new { x.TenantId, x.Name })
                .IsUnique()
                .HasDatabaseName("IX_Workspaces_TenantId_Name_Unique");

            // SQLite 测试库不支持 SQL Server 的过滤索引语法；生产库用过滤索引排除软删除行。
            if (Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer")
            {
                uniqueNameIndex.HasFilter("[IsDeleted] = 0");
            }
        });

        builder.Entity<WorkspaceResource>(b =>
        {
            b.ToTable("WorkspaceResources");
            b.ConfigureByConvention();

            b.Property(x => x.Type).IsRequired();

            b.Property(x => x.Name)
                .IsRequired()
                .HasMaxLength(WorkspaceResourceConsts.MaxNameLength);

            b.Property(x => x.Endpoint)
                .IsRequired()
                .HasMaxLength(WorkspaceResourceConsts.MaxEndpointLength);

            b.Property(x => x.MetadataJson);

            // 标签持久化在独立表，聚合内的集合只是内存视图。
            b.Ignore(x => x.TagItems);
            b.Ignore(x => x.Tags);

            b.HasIndex(x => new { x.WorkspaceId, x.Type });

            var uniqueResourceNameIndex = b.HasIndex(x => new { x.WorkspaceId, x.Name })
                .IsUnique()
                .HasDatabaseName("IX_WorkspaceResources_WorkspaceId_Name_Unique");

            // SQLite 测试库不支持 SQL Server 的过滤索引语法；生产库用过滤索引排除软删除行。
            if (Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer")
            {
                uniqueResourceNameIndex.HasFilter("[IsDeleted] = 0");
            }

            b.HasOne<TeamWorkspace>()
                .WithMany()
                .HasForeignKey(x => x.WorkspaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<WorkspaceResourceTag>(b =>
        {
            b.ToTable("WorkspaceResourceTags");
            b.ConfigureByConvention();

            b.Property(x => x.Name)
                .IsRequired()
                .HasMaxLength(WorkspaceResourceConsts.MaxTagLength);

            b.HasIndex(x => x.ResourceId);
            b.HasIndex(x => new { x.ResourceId, x.Name })
                .IsUnique()
                .HasDatabaseName("IX_WorkspaceResourceTags_ResourceId_Name_Unique");

            b.HasOne<WorkspaceResource>()
                .WithMany()
                .HasForeignKey(x => x.ResourceId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
