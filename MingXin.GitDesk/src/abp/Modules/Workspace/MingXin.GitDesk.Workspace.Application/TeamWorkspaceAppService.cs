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

public class TeamWorkspaceAppService : ApplicationService, ITeamWorkspaceAppService
{
    private readonly IRepository<TeamWorkspace, Guid> _repository;
    private readonly ICurrentTenant _currentTenant;

    public TeamWorkspaceAppService(
        IRepository<TeamWorkspace, Guid> repository,
        ICurrentTenant currentTenant)
    {
        _repository = repository;
        _currentTenant = currentTenant;
    }

    public async Task<TeamWorkspaceDto> GetAsync(Guid id)
    {
        var entity = await _repository.GetAsync(id);
        return Map(entity);
    }

    public async Task<PagedResultDto<TeamWorkspaceDto>> GetListAsync(TeamWorkspaceListInput input)
    {
        // 过滤、计数、排序、分页全部下推，排序字段先过白名单，避免客户端字符串直入 Dynamic LINQ。
        var query = await _repository.GetQueryableAsync();

        var keyword = SearchKeyword.Normalize(input.Keyword, TeamWorkspaceConsts.MaxNameLength);
        // 大小写不敏感由 LOWER(..) 统一保证，避免依赖具体数据库 collation 的 LIKE 行为。
        var keywordLower = keyword?.ToLowerInvariant();
        if (keywordLower != null)
        {
            query = query.Where(x =>
                x.Name.ToLower().Contains(keywordLower) ||
                (x.Description != null && x.Description.ToLower().Contains(keywordLower)));
        }

        var totalCount = await AsyncExecuter.CountAsync(query);
        var entities = await AsyncExecuter.ToListAsync(
            query.OrderBy(NormalizeSorting(input.Sorting))
                .Skip(input.SkipCount)
                .Take(input.MaxResultCount));

        return new PagedResultDto<TeamWorkspaceDto>(
            totalCount,
            entities.Select(Map).ToList());
    }

    /// <summary>
    /// 工作区排序白名单：name / creationTime / lastModificationTime，`-field` 表示降序。
    /// </summary>
    private static string NormalizeSorting(string? sorting)
    {
        return SortingWhitelist.Normalize(
            sorting,
            nameof(TeamWorkspace.Name),
            nameof(TeamWorkspace.Name),
            nameof(TeamWorkspace.CreationTime),
            nameof(TeamWorkspace.LastModificationTime));
    }

    public async Task<TeamWorkspaceDto> CreateAsync(CreateTeamWorkspaceDto input)
    {
        await EnsureNameAvailableAsync(input.Name);

        var entity = new TeamWorkspace(
            GuidGenerator.Create(),
            _currentTenant.Id,
            input.Name,
            input.Description);

        try
        {
            await _repository.InsertAsync(entity, autoSave: false);
            // 显式提交：UoW 内的延迟保存会把唯一索引冲突推迟到 AbpUowActionFilter 提交阶段，
            // 那时控制器的 catch 已失效，冲突只能落到全局异常过滤器（403）。这里提前保存以保住 409 语义。
            await UnitOfWorkManager.Current!.SaveChangesAsync();
        }
        catch (AbpDbConcurrencyException)
        {
            await ThrowIfWorkspaceNameTakenAsync(entity.Name, entity.Id);
            throw;
        }

        return Map(entity);
    }

    public async Task<TeamWorkspaceDto> UpdateAsync(Guid id, UpdateTeamWorkspaceDto input)
    {
        await EnsureNameAvailableAsync(input.Name, id);

        var entity = await _repository.GetAsync(id);

        entity.SetName(input.Name);
        entity.SetDescription(input.Description);

        if (input.IsActive)
        {
            entity.Activate();
        }
        else
        {
            entity.Deactivate();
        }

        try
        {
            await _repository.UpdateAsync(entity, autoSave: false);
            await UnitOfWorkManager.Current!.SaveChangesAsync();
        }
        catch (AbpDbConcurrencyException)
        {
            await ThrowIfWorkspaceNameTakenAsync(entity.Name, entity.Id);
            throw;
        }

        return Map(entity);
    }

    public async Task DeleteAsync(Guid id)
    {
        await _repository.DeleteAsync(id, autoSave: true);
    }

    private async Task EnsureNameAvailableAsync(string name, Guid? excludeId = null)
    {
        var normalizedName = name.Trim();
        var existing = await _repository.GetListAsync(x =>
            x.Name == normalizedName &&
            (excludeId == null || x.Id != excludeId.Value));

        if (existing.Count > 0)
        {
            throw new WorkspaceNameAlreadyExistsException(normalizedName);
        }
    }

    /// <summary>
    /// 并发写入由 (TenantId, Name) 唯一索引兜底；捕获并发异常后重新判定是否真撞名。
    /// </summary>
    private async Task ThrowIfWorkspaceNameTakenAsync(string name, Guid? excludeId = null)
    {
        IReadOnlyList<TeamWorkspace> hits;
        try
        {
            hits = await _repository.GetListAsync(x =>
                x.Name == name &&
                (excludeId == null || x.Id != excludeId.Value));
        }
        catch
        {
            return;
        }

        if (hits.Count > 0)
        {
            throw new WorkspaceNameAlreadyExistsException(name);
        }
    }

    private static TeamWorkspaceDto Map(TeamWorkspace entity)
    {
        return new TeamWorkspaceDto
        {
            Id = entity.Id,
            Name = entity.Name,
            Description = entity.Description,
            IsActive = entity.IsActive,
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
