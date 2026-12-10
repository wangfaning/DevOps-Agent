using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Dynamic.Core;
using System.Threading.Tasks;
using MingXin.GitDesk.Workspace.Contracts;
using MingXin.GitDesk.Workspace.Domain;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.MultiTenancy;

namespace MingXin.GitDesk.Workspace;

public class WorkspaceResourceAppService : ApplicationService, IWorkspaceResourceAppService
{
    private readonly IRepository<WorkspaceResource, Guid> _resourceRepository;
    private readonly IRepository<WorkspaceResourceTag, Guid> _tagRepository;
    private readonly IRepository<TeamWorkspace, Guid> _workspaceRepository;
    private readonly ICurrentTenant _currentTenant;

    public WorkspaceResourceAppService(
        IRepository<WorkspaceResource, Guid> resourceRepository,
        IRepository<WorkspaceResourceTag, Guid> tagRepository,
        IRepository<TeamWorkspace, Guid> workspaceRepository,
        ICurrentTenant currentTenant)
    {
        _resourceRepository = resourceRepository;
        _tagRepository = tagRepository;
        _workspaceRepository = workspaceRepository;
        _currentTenant = currentTenant;
    }

    public async Task<WorkspaceResourceDto> GetAsync(Guid workspaceId, Guid id)
    {
        await EnsureWorkspaceExistsAsync(workspaceId);
        var entity = await GetResourceAsync(workspaceId, id);
        await LoadTagsAsync(new[] { entity });
        return Map(entity);
    }

    public async Task<PagedResultDto<WorkspaceResourceDto>> GetListAsync(
        Guid workspaceId,
        WorkspaceResourceListInput input)
    {
        await EnsureWorkspaceExistsAsync(workspaceId);

        var type = input.Type;
        var tag = NormalizeTag(input.Tag);
        var keyword = NormalizeKeyword(input.Keyword);

        // 标签过滤先落到标签表，拿到资源 id 集合；标签表按 ResourceId 精确查询，
        // 资源本身仍受租户过滤器约束，不存在跨租户泄漏。
        List<Guid>? taggedResourceIds = null;
        if (tag != null)
        {
            var rows = await _tagRepository.GetListAsync(x => x.Name == tag);
            taggedResourceIds = rows.Select(x => x.ResourceId).Distinct().ToList();
            if (taggedResourceIds.Count == 0)
            {
                return new PagedResultDto<WorkspaceResourceDto>(0, new List<WorkspaceResourceDto>());
            }
        }

        var query = await _resourceRepository.GetQueryableAsync();
        // 大小写不敏感由 LOWER(..) 统一保证，避免依赖具体数据库 collation 的 LIKE 行为。
        var keywordLower = keyword?.ToLowerInvariant();
        query = query.Where(x =>
            x.WorkspaceId == workspaceId &&
            (type == null || x.Type == type.Value) &&
            (taggedResourceIds == null || taggedResourceIds.Contains(x.Id)) &&
            (keywordLower == null ||
             x.Name.ToLower().Contains(keywordLower) ||
             x.Endpoint.ToLower().Contains(keywordLower)));

        // 计数、排序与分页全部下推到数据库，只把当前页实体拉到内存。
        var totalCount = await AsyncExecuter.CountAsync(query);
        var items = await AsyncExecuter.ToListAsync(
            query.OrderBy(NormalizeSorting(input.Sorting))
                .Skip(input.SkipCount)
                .Take(input.MaxResultCount));

        await LoadTagsAsync(items);

        return new PagedResultDto<WorkspaceResourceDto>(
            (int)totalCount,
            items.Select(Map).ToList());
    }

    /// <summary>
    /// 排序字段白名单：客户端传入的字符串不允许直接进 Dynamic LINQ 表达式。
    /// 未知字段回退到名称升序，`-field` 表示降序。
    /// </summary>
    private static string NormalizeSorting(string? sorting)
    {
        return SortingWhitelist.Normalize(
            sorting,
            nameof(WorkspaceResource.Name),
            nameof(WorkspaceResource.Name),
            nameof(WorkspaceResource.Type),
            nameof(WorkspaceResource.CreationTime),
            nameof(WorkspaceResource.LastModificationTime));
    }

    public async Task<WorkspaceResourceDto> CreateAsync(
        Guid workspaceId,
        CreateWorkspaceResourceDto input)
    {
        await EnsureWorkspaceExistsAsync(workspaceId);
        await EnsureResourceNameAvailableAsync(workspaceId, input.Name);

        var entity = new WorkspaceResource(
            GuidGenerator.Create(),
            workspaceId,
            _currentTenant.Id,
            input.Type,
            input.Name,
            input.Endpoint,
            input.MetadataJson);

        entity.SetTags(input.Tags);

        try
        {
            await _resourceRepository.InsertAsync(entity, autoSave: false);
            await InsertTagsAsync(entity.TagItems, autoSave: false);
            // 显式提交：避免唯一索引冲突被推迟到 UoW 提交阶段（控制器 catch 会失效并退化成 403）。
            await UnitOfWorkManager.Current!.SaveChangesAsync();
        }
        catch (AbpDbConcurrencyException)
        {
            await ThrowIfResourceNameTakenAsync(workspaceId, entity.Name, entity.Id);
            throw;
        }

        return Map(entity);
    }

    public async Task<WorkspaceResourceDto> UpdateAsync(
        Guid workspaceId,
        Guid id,
        UpdateWorkspaceResourceDto input)
    {
        await EnsureWorkspaceExistsAsync(workspaceId);
        await EnsureResourceNameAvailableAsync(workspaceId, input.Name, id);

        var entity = await GetResourceAsync(workspaceId, id);
        entity.SetTags(input.Tags);

        entity.SetType(input.Type);
        entity.SetName(input.Name);
        entity.SetEndpoint(input.Endpoint);
        entity.SetMetadataJson(input.MetadataJson);

        if (input.IsEnabled)
        {
            entity.Activate();
        }
        else
        {
            entity.Deactivate();
        }

        try
        {
            await ReplaceTagsAsync(entity);
            await _resourceRepository.UpdateAsync(entity, autoSave: false);
            await UnitOfWorkManager.Current!.SaveChangesAsync();
        }
        catch (AbpDbConcurrencyException)
        {
            await ThrowIfResourceNameTakenAsync(workspaceId, entity.Name, entity.Id);
            throw;
        }

        return Map(entity);
    }

    public async Task DeleteAsync(Guid workspaceId, Guid id)
    {
        await EnsureWorkspaceExistsAsync(workspaceId);
        var entity = await GetResourceAsync(workspaceId, id);

        var tags = await _tagRepository.GetListAsync(x => x.ResourceId == id);
        if (tags.Count > 0)
        {
            await _tagRepository.DeleteManyAsync(tags, autoSave: false);
        }

        await _resourceRepository.DeleteAsync(entity, autoSave: false);
        await UnitOfWorkManager.Current!.SaveChangesAsync();
    }

    private async Task EnsureWorkspaceExistsAsync(Guid workspaceId)
    {
        await _workspaceRepository.GetAsync(workspaceId);
    }

    private async Task<WorkspaceResource> GetResourceAsync(Guid workspaceId, Guid id)
    {
        return await _resourceRepository.GetAsync(x => x.Id == id && x.WorkspaceId == workspaceId);
    }

    /// <summary>
    /// 为一批资源批量装配标签，避免逐条查询。
    /// </summary>
    private async Task LoadTagsAsync(IReadOnlyList<WorkspaceResource> resources)
    {
        if (resources.Count == 0)
        {
            return;
        }

        var ids = resources.Select(x => x.Id).ToList();
        var rows = await _tagRepository.GetListAsync(x => ids.Contains(x.ResourceId));
        var byResource = rows
            .GroupBy(x => x.ResourceId)
            .ToDictionary(g => g.Key, g => (IEnumerable<WorkspaceResourceTag>)g.ToList());

        foreach (var resource in resources)
        {
            resource.AttachTags(byResource.TryGetValue(resource.Id, out var tags) ? tags : Array.Empty<WorkspaceResourceTag>());
        }
    }

    private Task InsertTagsAsync(IEnumerable<WorkspaceResourceTag> tags, bool autoSave)
    {
        var rows = tags.ToList();
        return rows.Count == 0 ? Task.CompletedTask : _tagRepository.InsertManyAsync(rows, autoSave: autoSave);
    }

    /// <summary>
    /// 更新标签：先物理删除旧行，再写入新行（标签表不做软删，生命周期严格跟随资源）。
    /// </summary>
    private async Task ReplaceTagsAsync(WorkspaceResource entity)
    {
        var existing = await _tagRepository.GetListAsync(x => x.ResourceId == entity.Id);
        if (existing.Count > 0)
        {
            await _tagRepository.DeleteManyAsync(existing, autoSave: false);
        }

        await InsertTagsAsync(entity.TagItems, autoSave: false);
    }

    private static string? NormalizeTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }
        return tag.Trim();
    }

    /// <summary>
    /// 关键字过滤同时匹配名称与地址；空值不过滤，过长的输入截断后参与 LIKE。
    /// </summary>
    private static string? NormalizeKeyword(string? keyword)
    {
        return SearchKeyword.Normalize(keyword, WorkspaceResourceConsts.MaxNameLength);
    }

    private async Task EnsureResourceNameAvailableAsync(
        Guid workspaceId,
        string name,
        Guid? excludeId = null)
    {
        var normalizedName = name.Trim();
        var existing = await _resourceRepository.GetListAsync(x =>
            x.WorkspaceId == workspaceId &&
            x.Name == normalizedName &&
            (excludeId == null || x.Id != excludeId.Value));

        if (existing.Count > 0)
        {
            throw new WorkspaceResourceNameAlreadyExistsException(normalizedName);
        }
    }

    /// <summary>
    /// 并发写入时应用层查重可能同时通过，最终由数据库唯一索引兜底。
    /// 捕获到并发异常后重新判定是否真的撞名，撞名则转成可读的业务异常。
    /// </summary>
    private async Task ThrowIfResourceNameTakenAsync(
        Guid workspaceId,
        string name,
        Guid? excludeId = null)
    {
        IReadOnlyList<WorkspaceResource> hits;
        try
        {
            hits = await _resourceRepository.GetListAsync(x =>
                x.WorkspaceId == workspaceId &&
                x.Name == name &&
                (excludeId == null || x.Id != excludeId.Value));
        }
        catch
        {
            // 上下文已因保存失败处于不确定状态时，保留原始的并发异常。
            return;
        }

        if (hits.Count > 0)
        {
            throw new WorkspaceResourceNameAlreadyExistsException(name);
        }
    }

    private static WorkspaceResourceDto Map(WorkspaceResource entity)
    {
        return new WorkspaceResourceDto
        {
            Id = entity.Id,
            WorkspaceId = entity.WorkspaceId,
            Type = entity.Type,
            Name = entity.Name,
            Endpoint = entity.Endpoint,
            MetadataJson = entity.MetadataJson,
            IsEnabled = entity.IsEnabled,
            Tags = entity.Tags.OrderBy(tag => tag).ToList(),
            CreationTime = entity.CreationTime,
            CreatorId = entity.CreatorId,
            LastModificationTime = entity.LastModificationTime,
            LastModifierId = entity.LastModifierId,
            IsDeleted = entity.IsDeleted,
            DeleterId = entity.DeleterId,
            DeletionTime = entity.DeletionTime
        };
    }
}
