using Volo.Abp;

namespace MingXin.GitDesk.Workspace;

/// <summary>
/// 同一租户内工作区名称重复。REST 层映射为 409 Conflict。
/// </summary>
public class WorkspaceNameAlreadyExistsException : BusinessException
{
    public WorkspaceNameAlreadyExistsException(string name)
        : base("GitDesk.Workspace:DuplicateName")
    {
        WithData("Name", name);
    }
}
