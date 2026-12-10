using System;
using System.Collections.Generic;
using Volo.Abp.Application.Dtos;

namespace MingXin.GitDesk.Workspace.Contracts;

public class WorkspaceResourceDto : FullAuditedEntityDto<Guid>
{
    public Guid WorkspaceId { get; set; }

    public WorkspaceResourceType Type { get; set; }

    public string Name { get; set; } = default!;

    public string Endpoint { get; set; } = default!;

    public string? MetadataJson { get; set; }

    public bool IsEnabled { get; set; }

    public List<string> Tags { get; set; } = new();
}
