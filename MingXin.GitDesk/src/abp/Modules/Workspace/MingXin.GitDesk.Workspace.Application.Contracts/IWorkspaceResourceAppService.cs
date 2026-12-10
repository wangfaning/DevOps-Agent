using System;
using System.Threading.Tasks;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;

namespace MingXin.GitDesk.Workspace.Contracts;

public interface IWorkspaceResourceAppService : IApplicationService
{
    Task<WorkspaceResourceDto> GetAsync(Guid workspaceId, Guid id);

    Task<PagedResultDto<WorkspaceResourceDto>> GetListAsync(
        Guid workspaceId,
        WorkspaceResourceListInput input);

    Task<WorkspaceResourceDto> CreateAsync(Guid workspaceId, CreateWorkspaceResourceDto input);

    Task<WorkspaceResourceDto> UpdateAsync(
        Guid workspaceId,
        Guid id,
        UpdateWorkspaceResourceDto input);

    Task DeleteAsync(Guid workspaceId, Guid id);
}
