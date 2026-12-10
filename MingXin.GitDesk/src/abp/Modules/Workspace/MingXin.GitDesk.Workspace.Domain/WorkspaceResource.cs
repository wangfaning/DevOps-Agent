using System;
using System.Collections.Generic;
using System.Linq;
using Volo.Abp;
using Volo.Abp.Domain.Entities.Auditing;
using Volo.Abp.MultiTenancy;

namespace MingXin.GitDesk.Workspace.Domain;

/// <summary>
/// 工作区资源注册聚合根。只保存资源元数据（类型、名称、端点、标签、扩展元数据），
/// 不保存仓库内容、SQL 结果、终端输出或凭据明文。
/// </summary>
public class WorkspaceResource : FullAuditedAggregateRoot<Guid>, IMultiTenant
{
    private readonly List<WorkspaceResourceTag> _tags = new();

    public Guid? TenantId { get; private set; }

    public Guid WorkspaceId { get; private set; }

    public WorkspaceResourceType Type { get; private set; }

    public string Name { get; private set; } = default!;

    public string Endpoint { get; private set; } = default!;

    /// <summary>
    /// 可选 JSON 元数据，例如 provider、region、defaultBranch、databaseName。
    /// 不得写入用户名、密码、私钥、Token 等凭据。
    /// </summary>
    public string? MetadataJson { get; private set; }

    /// <summary>
    /// 标签集合（内存视图）。持久化在独立表 <c>WorkspaceResourceTags</c>，由应用层随资源同步。
    /// </summary>
    public IReadOnlyCollection<WorkspaceResourceTag> TagItems => _tags;

    public IReadOnlyCollection<string> Tags => _tags.Select(tag => tag.Name).ToList();

    public bool IsEnabled { get; private set; }

    protected WorkspaceResource()
    {
    }

    public WorkspaceResource(
        Guid id,
        Guid workspaceId,
        Guid? tenantId,
        WorkspaceResourceType type,
        string name,
        string endpoint,
        string? metadataJson = null)
        : base(id)
    {
        WorkspaceId = workspaceId;
        TenantId = tenantId;
        SetType(type);
        SetName(name);
        SetEndpoint(endpoint);
        SetMetadataJson(metadataJson);
        IsEnabled = true;
    }

    public WorkspaceResource SetType(WorkspaceResourceType type)
    {
        if (!Enum.IsDefined(typeof(WorkspaceResourceType), type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown workspace resource type.");
        }

        Type = type;
        return this;
    }

    public WorkspaceResource SetName(string name)
    {
        Check.NotNullOrWhiteSpace(name, nameof(name), WorkspaceResourceConsts.MaxNameLength);
        Name = name.Trim();
        return this;
    }

    public WorkspaceResource SetEndpoint(string endpoint)
    {
        Check.NotNullOrWhiteSpace(endpoint, nameof(endpoint), WorkspaceResourceConsts.MaxEndpointLength);
        Endpoint = endpoint.Trim();
        return this;
    }

    public WorkspaceResource SetMetadataJson(string? metadataJson)
    {
        if (string.IsNullOrWhiteSpace(metadataJson))
        {
            MetadataJson = null;
            return this;
        }

        if (metadataJson.Length > WorkspaceResourceConsts.MaxMetadataJsonLength)
        {
            throw new ArgumentException(
                $"MetadataJson cannot exceed {WorkspaceResourceConsts.MaxMetadataJsonLength} characters.",
                nameof(metadataJson));
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(metadataJson);
        }
        catch (System.Text.Json.JsonException exception)
        {
            throw new ArgumentException("MetadataJson must be valid JSON.", nameof(metadataJson), exception);
        }

        MetadataJson = metadataJson;
        return this;
    }

    /// <summary>
    /// 重建标签集合（去重、去空白、按传入顺序保留）。校验与持久化同步分离：
    /// 领域只保证集合合法，应用层负责把 <see cref="TagItems"/> 落库。
    /// </summary>
    public WorkspaceResource SetTags(IEnumerable<string>? tags)
    {
        var normalized = (tags ?? Array.Empty<string>())
            .Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalized.Count > WorkspaceResourceConsts.MaxTagCount)
        {
            throw new ArgumentException(
                $"At most {WorkspaceResourceConsts.MaxTagCount} tags are allowed.",
                nameof(tags));
        }

        foreach (var tag in normalized)
        {
            if (tag.Length > WorkspaceResourceConsts.MaxTagLength)
            {
                throw new ArgumentException(
                    $"Tag cannot exceed {WorkspaceResourceConsts.MaxTagLength} characters.",
                    nameof(tags));
            }
        }

        _tags.Clear();
        foreach (var tag in normalized)
        {
            _tags.Add(new WorkspaceResourceTag(Guid.NewGuid(), Id, tag));
        }

        return this;
    }

    /// <summary>
    /// 由持久层回填标签（不生成新 Id，保持与数据库行一致）。
    /// </summary>
    public WorkspaceResource AttachTags(IEnumerable<WorkspaceResourceTag> tags)
    {
        _tags.Clear();
        _tags.AddRange(tags);
        return this;
    }

    public WorkspaceResource Activate()
    {
        IsEnabled = true;
        return this;
    }

    public WorkspaceResource Deactivate()
    {
        IsEnabled = false;
        return this;
    }
}
