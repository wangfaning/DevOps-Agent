using System.Text.Json;

namespace MingXin.GitDesk.Desktop.Services;

/// <summary>最近打开过的一条仓库：真实路径 + 最后一次打开时间。</summary>
public sealed record RecentRepositoryRecord(string Path, DateTimeOffset LastOpenedAt);

/// <summary>
/// 最近打开的本地仓库：一个 JSON 数组，按最近使用倒序，默认最多 20 条（可配）。
/// 只记路径与时间，不记凭据；文件损坏或读不出来时当作空清单，绝不让它拖垮启动。
/// 老版本文件是纯字符串数组，读的时候两种形状都认。
/// </summary>
public sealed class RecentRepositoryStore
{
    /// <summary>PRD REPO-04 的默认条数：20。</summary>
    public const int DefaultMaxItems = 20;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true
    };

    private readonly int _maxItems;

    public RecentRepositoryStore(string? filePath = null, int maxItems = DefaultMaxItems)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultPath() : filePath;
        _maxItems = maxItems < 1 ? DefaultMaxItems : maxItems;
    }

    /// <summary>清单落在哪个文件上；自检用临时路径替换。</summary>
    public string FilePath { get; }

    /// <summary>清单保留条数上限。</summary>
    public int MaxItems => _maxItems;

    /// <summary>按最近使用倒序读出；按真实路径去重，不存在的路径也保留，打开时再报错。</summary>
    public IReadOnlyList<RecentRepositoryRecord> Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return [];
            }

            var json = File.ReadAllText(FilePath);
            return Normalize(Parse(json));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>把一条路径放到最前，重复的旧记录并过去；返回更新后的清单。</summary>
    public IReadOnlyList<RecentRepositoryRecord> Add(string repositoryPath, DateTimeOffset? openedAt = null)
    {
        var path = Canonicalize(repositoryPath);
        if (path.Length == 0)
        {
            return Load();
        }

        var records = new List<RecentRepositoryRecord> { new(path, openedAt ?? DateTimeOffset.Now) };
        foreach (var existing in Load())
        {
            if (!SamePath(existing.Path, path))
            {
                records.Add(existing);
            }
        }

        return Save(records);
    }

    /// <summary>从清单里删掉一条；返回剩余清单。磁盘上的仓库不动。</summary>
    public IReadOnlyList<RecentRepositoryRecord> Remove(string repositoryPath)
    {
        var path = Canonicalize(repositoryPath);
        var remaining = Load().Where(item => !SamePath(item.Path, path)).ToList();
        return Save(remaining);
    }

    /// <summary>
    /// 把一条旧记录指到新位置（路径失效后重新定位）：旧条目被替换掉，
    /// 新路径如果本来也在清单里，只留最前面这一条。
    /// </summary>
    public IReadOnlyList<RecentRepositoryRecord> Replace(string oldPath, string newPath, DateTimeOffset? openedAt = null)
    {
        var from = Canonicalize(oldPath);
        var to = Canonicalize(newPath);
        if (to.Length == 0)
        {
            return Load();
        }

        var records = new List<RecentRepositoryRecord> { new(to, openedAt ?? DateTimeOffset.Now) };
        foreach (var existing in Load())
        {
            if (SamePath(existing.Path, from) || SamePath(existing.Path, to))
            {
                continue;
            }

            records.Add(existing);
        }

        return Save(records);
    }

    /// <summary>路径能不能打开：目录确实在。用来标"不可用"，不在这里抛异常。</summary>
    public static bool IsAvailable(string repositoryPath)
        => Canonicalize(repositoryPath).Length > 0 && Directory.Exists(Canonicalize(repositoryPath));

    /// <summary>
    /// 归一成真实路径：去掉首尾空白与尾部分隔符，走全路径，
    /// 目录是符号链接时就解析到最终目标；解析不了就退回全路径，绝不抛给调用方。
    /// </summary>
    public static string Canonicalize(string repositoryPath)
    {
        var text = (repositoryPath ?? string.Empty).Trim().TrimEnd('\\', '/');
        if (text.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            var full = Path.GetFullPath(text).TrimEnd('\\', '/');
            if (Directory.Exists(full))
            {
                var target = new DirectoryInfo(full).ResolveLinkTarget(returnFinalTarget: true);
                if (target is not null)
                {
                    return target.FullName.TrimEnd('\\', '/');
                }
            }

            return full;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            return text;
        }
    }

    private static bool SamePath(string left, string right)
        => string.Equals(Canonicalize(left), Canonicalize(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>两种文件形状都认：老的字符串数组、新的对象数组。</summary>
    private static List<RecentRepositoryRecord> Parse(string json)
    {
        var result = new List<RecentRepositoryRecord>();
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                var legacy = element.GetString();
                if (!string.IsNullOrWhiteSpace(legacy))
                {
                    result.Add(new RecentRepositoryRecord(legacy, DateTimeOffset.MinValue));
                }

                continue;
            }

            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var path = ReadString(element, "Path", "path");
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var openedAt = ReadTime(element, "LastOpenedAt", "lastOpenedAt");
            result.Add(new RecentRepositoryRecord(path, openedAt));
        }

        return result;
    }

    private static string ReadString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static DateTimeOffset ReadTime(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value)
                && value.ValueKind == JsonValueKind.String
                && value.TryGetDateTimeOffset(out var parsed))
            {
                return parsed;
            }
        }

        return DateTimeOffset.MinValue;
    }

    private IReadOnlyList<RecentRepositoryRecord> Save(List<RecentRepositoryRecord> records)
    {
        var capped = Normalize(records);
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(FilePath, JsonSerializer.Serialize(capped, SerializerOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 记不下来也不能挡住打开仓库；下次打开只是少一条历史。
        }

        return capped;
    }

    private List<RecentRepositoryRecord> Normalize(IEnumerable<RecentRepositoryRecord> records)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<RecentRepositoryRecord>();
        foreach (var record in records)
        {
            var path = Canonicalize(record.Path);
            if (path.Length == 0 || !seen.Add(path))
            {
                continue;
            }

            result.Add(record with { Path = path });
        }

        return result.Take(_maxItems).ToList();
    }

    private static string DefaultPath()
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GitDesk",
            "recent-repos.json");
}