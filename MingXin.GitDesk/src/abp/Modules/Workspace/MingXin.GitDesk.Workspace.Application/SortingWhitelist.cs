using System;

namespace MingXin.GitDesk.Workspace;

/// <summary>
/// 列表排序字段的共用白名单：客户端传来的字符串不允许直接进入 Dynamic LINQ 表达式。
/// 只有白名单内的字段会被拼成 `Field ASC|DESC`，其余一律回退到调用方指定的默认字段（升序）。
/// `-field` 前缀表示降序。字段名大小写不敏感，输出统一使用白名单里的规范写法。
/// </summary>
internal static class SortingWhitelist
{
    public static string Normalize(string? sorting, string fallbackField, params string[] allowedFields)
    {
        if (string.IsNullOrWhiteSpace(sorting))
        {
            return fallbackField;
        }

        var trimmed = sorting.Trim();
        var descending = trimmed.StartsWith("-", StringComparison.Ordinal);
        var field = trimmed.TrimStart('-').Trim();

        foreach (var allowed in allowedFields)
        {
            if (!field.Equals(allowed, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return $"{allowed} {(descending ? "DESC" : "ASC")}";
        }

        return fallbackField;
    }
}
