using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace MingXin.GitDesk.Workspace.Contracts;

public class CreateWorkspaceResourceDto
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

    public List<string> Tags { get; set; } = new();
}
