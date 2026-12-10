using System;
using Volo.Abp;
using Volo.Abp.Domain.Entities;

namespace MingXin.GitDesk.Workspace.Domain;

/// <summary>
/// 资源标签。作为独立表 <c>WorkspaceResourceTags</c> 持久化，支持按标签检索；
/// 生命周期跟随所属资源（应用层在创建、更新、删除资源时同步）。
/// </summary>
public class WorkspaceResourceTag : Entity<Guid>
{
    public Guid ResourceId { get; private set; }

    public string Name { get; private set; } = default!;

    protected WorkspaceResourceTag()
    {
    }

    public WorkspaceResourceTag(Guid id, Guid resourceId, string name)
        : base(id)
    {
        ResourceId = resourceId;
        SetName(name);
    }

    public WorkspaceResourceTag SetName(string name)
    {
        Check.NotNullOrWhiteSpace(name, nameof(name), WorkspaceResourceConsts.MaxTagLength);
        Name = name.Trim();
        return this;
    }
}
