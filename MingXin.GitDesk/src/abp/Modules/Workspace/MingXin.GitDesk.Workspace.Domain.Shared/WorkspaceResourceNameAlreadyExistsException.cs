using Volo.Abp;

namespace MingXin.GitDesk.Workspace;

/// <summary>
/// 同一工作区内资源名称重复。REST 层映射为 409 Conflict。
/// </summary>
public class WorkspaceResourceNameAlreadyExistsException : BusinessException
{
    public WorkspaceResourceNameAlreadyExistsException(string name)
        : base("GitDesk.Workspace:DuplicateResourceName")
    {
        WithData("Name", name);
    }
}
