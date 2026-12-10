using System;
using System.Threading.Tasks;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;

namespace MingXin.GitDesk.Workspace.Contracts;

public interface ITeamWorkspaceAppService : IApplicationService
{
    Task<TeamWorkspaceDto> GetAsync(Guid id);

    Task<PagedResultDto<TeamWorkspaceDto>> GetListAsync(TeamWorkspaceListInput input);

    Task<TeamWorkspaceDto> CreateAsync(CreateTeamWorkspaceDto input);

    Task<TeamWorkspaceDto> UpdateAsync(Guid id, UpdateTeamWorkspaceDto input);

    Task DeleteAsync(Guid id);
}
