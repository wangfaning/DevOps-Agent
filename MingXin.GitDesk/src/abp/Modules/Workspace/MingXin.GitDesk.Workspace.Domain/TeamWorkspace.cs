using System;
using Volo.Abp;
using Volo.Abp.Domain.Entities.Auditing;
using Volo.Abp.MultiTenancy;

namespace MingXin.GitDesk.Workspace.Domain;

/// <summary>
/// 团队工作区聚合根。只保存工作区元数据，不保存仓库内容、SQL 结果或凭据明文。
/// </summary>
public class TeamWorkspace : FullAuditedAggregateRoot<Guid>, IMultiTenant
{
    public Guid? TenantId { get; private set; }

    public string Name { get; private set; } = default!;

    public string? Description { get; private set; }

    public bool IsActive { get; private set; }

    protected TeamWorkspace()
    {
    }

    public TeamWorkspace(
        Guid id,
        Guid? tenantId,
        string name,
        string? description = null)
        : base(id)
    {
        TenantId = tenantId;
        SetName(name);
        SetDescription(description);
        IsActive = true;
    }

    public TeamWorkspace SetName(string name)
    {
        Check.NotNullOrWhiteSpace(name, nameof(name), TeamWorkspaceConsts.MaxNameLength);
        Name = name.Trim();
        return this;
    }

    public TeamWorkspace SetDescription(string? description)
    {
        if (description is { Length: > TeamWorkspaceConsts.MaxDescriptionLength })
        {
            throw new ArgumentException(
                $"Description cannot exceed {TeamWorkspaceConsts.MaxDescriptionLength} characters.",
                nameof(description));
        }

        Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        return this;
    }

    public TeamWorkspace Activate()
    {
        IsActive = true;
        return this;
    }

    public TeamWorkspace Deactivate()
    {
        IsActive = false;
        return this;
    }
}
