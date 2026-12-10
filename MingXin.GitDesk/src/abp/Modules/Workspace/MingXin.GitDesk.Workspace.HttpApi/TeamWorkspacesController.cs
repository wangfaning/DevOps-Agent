using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MingXin.GitDesk.Workspace.Contracts;
using MingXin.GitDesk.Workspace.Permissions;
using Volo.Abp.Application.Dtos;
using Volo.Abp.AspNetCore.Mvc;

namespace MingXin.GitDesk.Workspace.HttpApi;

[ApiController]
[Route("api/workspaces")]
public class TeamWorkspacesController : AbpControllerBase
{
    private readonly ITeamWorkspaceAppService _service;

    public TeamWorkspacesController(ITeamWorkspaceAppService service)
    {
        _service = service;
    }

    [HttpGet("{id:guid}")]
    [Authorize(WorkspacePermissions.TeamWorkspaces.Default)]
    public Task<TeamWorkspaceDto> GetAsync(Guid id)
    {
        return _service.GetAsync(id);
    }

    [HttpGet]
    [Authorize(WorkspacePermissions.TeamWorkspaces.Default)]
    public Task<PagedResultDto<TeamWorkspaceDto>> GetListAsync([FromQuery] TeamWorkspaceListInput input)
    {
        return _service.GetListAsync(input);
    }

    [HttpPost]
    [Authorize(WorkspacePermissions.TeamWorkspaces.Create)]
    public async Task<ActionResult<TeamWorkspaceDto>> CreateAsync(CreateTeamWorkspaceDto input)
    {
        try
        {
            var result = await _service.CreateAsync(input);
            return CreatedAtAction(nameof(GetAsync), new { id = result.Id }, result);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(WorkspaceProblemFactory.InvalidInput(exception));
        }
    }

    [HttpPut("{id:guid}")]
    [Authorize(WorkspacePermissions.TeamWorkspaces.Update)]
    public async Task<ActionResult<TeamWorkspaceDto>> UpdateAsync(Guid id, UpdateTeamWorkspaceDto input)
    {
        try
        {
            return await _service.UpdateAsync(id, input);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(WorkspaceProblemFactory.InvalidInput(exception));
        }
    }

    [HttpDelete("{id:guid}")]
    [Authorize(WorkspacePermissions.TeamWorkspaces.Delete)]
    public async Task<IActionResult> DeleteAsync(Guid id)
    {
        await _service.DeleteAsync(id);
        return NoContent();
    }
}
