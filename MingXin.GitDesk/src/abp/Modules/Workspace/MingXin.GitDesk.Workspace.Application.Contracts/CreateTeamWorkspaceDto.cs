using System.ComponentModel.DataAnnotations;

namespace MingXin.GitDesk.Workspace.Contracts;

public class CreateTeamWorkspaceDto
{
    [Required]
    [StringLength(TeamWorkspaceConsts.MaxNameLength)]
    public string Name { get; set; } = default!;

    [StringLength(TeamWorkspaceConsts.MaxDescriptionLength)]
    public string? Description { get; set; }
}
