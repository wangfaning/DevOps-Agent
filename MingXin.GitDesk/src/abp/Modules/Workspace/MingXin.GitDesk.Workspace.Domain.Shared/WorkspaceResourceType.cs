namespace MingXin.GitDesk.Workspace;

/// <summary>
/// 工作区资源类型。只登记资源元数据，不保存仓库内容、SQL 结果或凭据明文。
/// </summary>
public enum WorkspaceResourceType
{
    GitRepository = 1,
    Database = 2,
    SshHost = 3,
    DockerEndpoint = 4
}
