using Volo.Abp.Application.Dtos;

namespace MingXin.GitDesk.Workspace.Contracts;

public class TeamWorkspaceListInput : PagedAndSortedResultRequestDto
{
    /// <summary>
    /// 关键字模糊过滤：同时匹配名称与描述，空值表示不过滤。
    /// </summary>
    public string? Keyword { get; set; }
}
