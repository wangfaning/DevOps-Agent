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
[Route("api/workspaces/{workspaceId:guid}/resources")]
public class WorkspaceResourcesController : AbpControllerBase
{
    private readonly IWorkspaceResourceAppService _service;

    public WorkspaceResourcesController(IWorkspaceResourceAppService service)
    {
        _service = service;
    }

    [HttpGet("{id:guid}")]
    [Authorize(WorkspacePermissions.Resources.Default)]
    public Task<WorkspaceResourceDto> GetAsync(Guid workspaceId, Guid id)
    {
        return _service.GetAsync(workspaceId, id);
    }

    [HttpGet]
    [Authorize(WorkspacePermissions.Resources.Default)]
    public Task<PagedResultDto<WorkspaceResourceDto>> GetListAsync(
        Guid workspaceId,
        [FromQuery] WorkspaceResourceListInput input)
    {
        return _service.GetListAsync(workspaceId, input);
    }

    [HttpPost]
    [Authorize(WorkspacePermissions.Resources.Create)]
    public async Task<ActionResult<WorkspaceResourceDto>> CreateAsync(
        Guid workspaceId,
        CreateWorkspaceResourceDto input)
    {
        try
        {
            var result = await _service.CreateAsync(workspaceId, input);
            return CreatedAtAction(nameof(GetAsync), new { workspaceId, id = result.Id }, result);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(WorkspaceProblemFactory.InvalidInput(exception));
        }
    }

    [HttpPut("{id:guid}")]
    [Authorize(WorkspacePermissions.Resources.Update)]
    public async Task<ActionResult<WorkspaceResourceDto>> UpdateAsync(
        Guid workspaceId,
        Guid id,
        UpdateWorkspaceResourceDto input)
    {
        try
        {
            return await _service.UpdateAsync(workspaceId, id, input);
        }
        catch (ArgumentException exception)
        {
            return BadRequest(WorkspaceProblemFactory.InvalidInput(exception));
        }
    }

    [HttpDelete("{id:guid}")]
    [Authorize(WorkspacePermissions.Resources.Delete)]
    public async Task<IActionResult> DeleteAsync(Guid workspaceId, Guid id)
    {
        await _service.DeleteAsync(workspaceId, id);
        return NoContent();
    }
}
