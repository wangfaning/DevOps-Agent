using System.Text;

namespace MingXin.GitDesk.Desktop.Services;

/// <summary>
/// 提交搜索的历史条件：一行一条摘要，最多保留最近 10 条，重复条件只留最新的那一次。
/// 只存“用户填过什么”，不存结果；文件读写失败一律当空清单，绝不影响搜索本身。
/// 自检可用 GITDESK_SEARCH_HISTORY_FILE 指到临时文件。
/// </summary>
public sealed class CommitSearchHistoryStore
{
    /// <summary>PRD HIST-04：搜索历史保留最近 10 条。</summary>
    public const int DefaultMaxItems = 10;

    private readonly int _maxItems;
    private List<string> _items;

    public CommitSearchHistoryStore(string? filePath = null, int maxItems = DefaultMaxItems)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath) ? DefaultPath() : Path.GetFullPath(filePath);
        _maxItems = maxItems < 1 ? DefaultMaxItems : maxItems;
        _items = ReadFromDisk();
    }

    /// <summary>历史落在哪个文件上；自检用临时路径替换。</summary>
    public string FilePath { get; }

    public int MaxItems => _maxItems;

    /// <summary>按最近使用倒序的当前清单。</summary>
    public IReadOnlyList<string> Items => _items;

    public static string DefaultPath()
    {
        var overridden = Environment.GetEnvironmentVariable("GITDESK_SEARCH_HISTORY_FILE");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return Path.GetFullPath(overridden);
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "GitDesk", "commit-search-history.txt");
    }

    /// <summary>记下这次条件，返回更新后的清单。</summary>
    public IReadOnlyList<string> Add(string query)
    {
        var text = (query ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return _items;
        }

        _items.RemoveAll(item => string.Equals(item, text, StringComparison.Ordinal));
        _items.Insert(0, text);
        if (_items.Count > _maxItems)
        {
            _items = _items.Take(_maxItems).ToList();
        }

        WriteToDisk();
        return _items;
    }

    /// <summary>清空历史（用户点“清除条件”时一并清历史记录）。</summary>
    public IReadOnlyList<string> Clear()
    {
        _items = [];
        WriteToDisk();
        return _items;
    }

    private List<string> ReadFromDisk()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return [];
            }

            var list = new List<string>();
            foreach (var line in File.ReadAllLines(FilePath))
            {
                var text = line.Trim();
                if (text.Length == 0 || list.Any(item => string.Equals(item, text, StringComparison.Ordinal)))
                {
                    continue;
                }

                list.Add(text);
                if (list.Count >= _maxItems)
                {
                    break;
                }
            }

            return list;
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    private void WriteToDisk()
    {
        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllLines(FilePath, _items, new UTF8Encoding(false));
        }
        catch (IOException)
        {
            // 历史存不下来不影响搜索。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }
    }
}