using System;

namespace MingXin.GitDesk.Workspace;

/// <summary>
/// 列表关键字过滤的共用规范化：首尾空白去掉，空串视为不过滤，超长输入按字段上限截断。
/// 工作区与资源的 `?Keyword=` 共用同一份规则，避免两侧行为漂移。
/// </summary>
internal static class SearchKeyword
{
    public static string? Normalize(string? keyword, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(keyword))
        {
            return null;
        }

        var trimmed = keyword.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
