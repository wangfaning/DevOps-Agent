using System.ComponentModel.DataAnnotations;

namespace MingXin.GitDesk.Workspace.Contracts;

public class UpdateTeamWorkspaceDto
{
    [Required]
    [StringLength(TeamWorkspaceConsts.MaxNameLength)]
    public string Name { get; set; } = default!;

    [StringLength(TeamWorkspaceConsts.MaxDescriptionLength)]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;
}
