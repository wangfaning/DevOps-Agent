using System;

namespace MingXin.GitDesk.Workspace.HttpApi;

/// <summary>
/// 工作区模块统一的问题响应体（code + message），与桌面端 ApiException 的解析约定一致。
/// </summary>
internal static class WorkspaceProblemFactory
{
    public static object DuplicateWorkspaceName(string? name)
    {
        return Error(
            "GitDesk.Workspace:DuplicateName",
            $"工作区名称“{(name ?? string.Empty).Trim()}”已存在。");
    }

    public static object DuplicateResourceName(string? name)
    {
        return Error(
            "GitDesk.Workspace:DuplicateResourceName",
            $"工作区资源名称“{(name ?? string.Empty).Trim()}”已存在。");
    }

    /// <summary>
    /// 领域层用 ArgumentException 表达“输入本身不合法”（非法 JSON、标签超限、未知枚举等）。
    /// 这类问题属于客户端输入错误，必须回 400 而不是 500。
    /// </summary>
    public static object InvalidInput(ArgumentException exception)
    {
        return Error("GitDesk.Workspace:InvalidInput", DescribeInvalidInput(exception));
    }

    public static object ConcurrencyConflict()
    {
        return Error(
            "GitDesk.Workspace:ConcurrencyConflict",
            "数据已被其他操作修改，请刷新后重试。");
    }

    private static string DescribeInvalidInput(ArgumentException exception)
    {
        var message = exception.Message ?? string.Empty;

        return exception.ParamName switch
        {
            "type" => "资源类型无效，请选择 Git 仓库、数据库、SSH 主机或 Docker 端点。",
            "metadataJson" => message.Contains("valid JSON", StringComparison.OrdinalIgnoreCase)
                ? "元数据必须是合法 JSON。"
                : $"元数据不能超过 {MaxMetadataLength} 字符。",
            "tags" => message.Contains("At most", StringComparison.OrdinalIgnoreCase)
                ? $"标签最多 {MaxTagCount} 个。"
                : "标签中有无法保存的内容：单个标签不超过 64 字符，全部标签合计不超过 2048 字符。",
            "name" => $"名称不能超过 {MaxNameLength} 字符。",
            "endpoint" => $"端点不能超过 {MaxEndpointLength} 字符。",
            "description" => $"说明不能超过 {MaxDescriptionLength} 字符。",
            _ => "请求参数不合法，请检查后重试。"
        };
    }

    private const int MaxNameLength = 128;
    private const int MaxDescriptionLength = 512;
    private const int MaxEndpointLength = 512;
    private const int MaxMetadataLength = 4096;
    private const int MaxTagCount = 20;

    private static object Error(string code, string message)
    {
        return new
        {
            error = new
            {
                code,
                message
            }
        };
    }
}
