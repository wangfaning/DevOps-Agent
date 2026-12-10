using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace MingXin.GitDesk.Workspace.Contracts;

public class UpdateWorkspaceResourceDto
{
    public WorkspaceResourceType Type { get; set; }

    [Required]
    [StringLength(WorkspaceResourceConsts.MaxNameLength)]
    public string Name { get; set; } = default!;

    [Required]
    [StringLength(WorkspaceResourceConsts.MaxEndpointLength)]
    public string Endpoint { get; set; } = default!;

    [StringLength(WorkspaceResourceConsts.MaxMetadataJsonLength)]
    public string? MetadataJson { get; set; }

    public bool IsEnabled { get; set; } = true;

    public List<string> Tags { get; set; } = new();
}
