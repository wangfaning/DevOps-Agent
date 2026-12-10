using System;
using Volo.Abp.Application.Dtos;

namespace MingXin.GitDesk.Workspace.Contracts;

public class TeamWorkspaceDto : FullAuditedEntityDto<Guid>
{
    public string Name { get; set; } = default!;

    public string? Description { get; set; }

    public bool IsActive { get; set; }
}
