using Volo.Abp.Application.Dtos;

namespace MingXin.GitDesk.Workspace.Contracts;

public class WorkspaceResourceListInput : PagedAndSortedResultRequestDto
{
    public WorkspaceResourceType? Type { get; set; }

    /// <summary>
    /// 按标签精确过滤（大小写按写入时的规范化结果匹配）。
    /// </summary>
    public string? Tag { get; set; }

    /// <summary>
    /// 关键字模糊过滤：同时匹配名称与地址，空值表示不过滤。
    /// </summary>
    public string? Keyword { get; set; }
}
