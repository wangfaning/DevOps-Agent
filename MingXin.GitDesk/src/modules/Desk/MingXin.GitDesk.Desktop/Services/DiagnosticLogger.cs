using System.Text;
using System.Text.RegularExpressions;

namespace MingXin.GitDesk.Desktop.Services;

/// <summary>日志级别：与 MAINT-01 的“错误 / 警告 / 信息 / 调试”四档一一对应。</summary>
public enum GitDeskLogLevel
{
    Debug,
    Info,
    Warn,
    Error
}

/// <summary>
/// 脱敏：远程 URL 里的凭据、用户目录绝对路径、当前用户名。
/// 脱敏只作用于写给日志和诊断包的文字，绝不改仓库里的任何东西。
/// </summary>
public static partial class GitDeskRedactor
{
    public const string Mask = "***";

    [GeneratedRegex(@"(?<scheme>[a-zA-Z][a-zA-Z0-9+.\-]*://)(?<user>[^/\s:@]+)(:[^/\s@]*)?@")]
    private static partial Regex UrlCredentialPattern();

    [GeneratedRegex(@"[A-Za-z]:\\Users\\[^\\\s]+", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsUserPathPattern();

    [GeneratedRegex(@"/home/[^/\s]+")]
    private static partial Regex UnixUserPathPattern();

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = UrlCredentialPattern().Replace(text, "${scheme}***@");

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            result = result.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
            result = result.Replace(profile.Replace('\\', '/'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }

        result = WindowsUserPathPattern().Replace(result, @"%USERPROFILE%");
        result = UnixUserPathPattern().Replace(result, "/home/***");

        var userName = Environment.UserName;
        if (!string.IsNullOrWhiteSpace(userName) && userName.Length >= 3)
        {
            result = Regex.Replace(
                result,
                $@"(?<![A-Za-z0-9_.\-]){Regex.Escape(userName)}(?![A-Za-z0-9_.\-])",
                Mask,
                RegexOptions.IgnoreCase);
        }

        return result;
    }
}

/// <summary>
/// 本地分级日志：一行一条，带时间戳与级别；按大小轮转，默认 20 MB × 5 个文件（MAINT-01）。
/// 目录默认 %LOCALAPPDATA%\GitDesk\logs，可用 GITDESK_LOG_DIR 改到别处（自检用临时目录）。
/// 所有写入都先脱敏；写日志失败一律吞掉，绝不因为它影响主流程。
/// </summary>
public sealed class GitDeskLogger
{
    public const long DefaultMaxBytes = 20L * 1024 * 1024;
    public const int DefaultMaxFiles = 5;

    private readonly object _gate = new();
    private readonly long _maxBytes;
    private readonly int _maxFiles;

    public GitDeskLogger(string? directory = null, string fileName = "gitdesk.log", long maxBytes = DefaultMaxBytes, int maxFiles = DefaultMaxFiles)
    {
        Directory = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory() : directory;
        FileName = string.IsNullOrWhiteSpace(fileName) ? "gitdesk.log" : fileName;
        _maxBytes = maxBytes < 1024 ? 1024 : maxBytes;
        _maxFiles = maxFiles < 1 ? 1 : maxFiles;
    }

    public string Directory { get; }

    public string FileName { get; }

    public string LogPath => Path.Combine(Directory, FileName);

    public static string DefaultDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable("GITDESK_LOG_DIR");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return overridden;
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(local))
        {
            local = Path.GetTempPath();
        }

        return Path.Combine(local, "GitDesk", "logs");
    }

    public static string LevelName(GitDeskLogLevel level) => level switch
    {
        GitDeskLogLevel.Debug => "DEBUG",
        GitDeskLogLevel.Info => "INFO",
        GitDeskLogLevel.Warn => "WARN",
        _ => "ERROR"
    };

    public void Debug(string message) => Write(GitDeskLogLevel.Debug, message);

    public void Info(string message) => Write(GitDeskLogLevel.Info, message);

    public void Warn(string message) => Write(GitDeskLogLevel.Warn, message);

    public void Error(string message) => Write(GitDeskLogLevel.Error, message);

    /// <summary>写一条日志；超过上限先轮转，再追加。</summary>
    public void Write(GitDeskLogLevel level, string? message)
    {
        try
        {
            lock (_gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                RotateIfNeeded();

                var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{LevelName(level)}] {GitDeskRedactor.Redact(message)}{Environment.NewLine}";
                File.AppendAllText(LogPath, line, new UTF8Encoding(false));
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>读最近 N 行（跨轮转文件按从旧到新拼接），返回时已脱敏。</summary>
    public IReadOnlyList<string> Tail(int maxLines)
    {
        var lines = new List<string>();
        if (maxLines < 1)
        {
            return lines;
        }

        try
        {
            lock (_gate)
            {
                for (var index = _maxFiles - 1; index >= 0; index--)
                {
                    var path = index == 0 ? LogPath : $"{LogPath}.{index}";
                    if (!File.Exists(path))
                    {
                        continue;
                    }

                    lines.AddRange(File.ReadAllLines(path, Encoding.UTF8));
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }

        if (lines.Count <= maxLines)
        {
            return lines;
        }

        return lines.GetRange(lines.Count - maxLines, maxLines);
    }

    /// <summary>只要指定级别的最新若干行（“最近操作”取 INFO / WARN）。</summary>
    public IReadOnlyList<string> Tail(GitDeskLogLevel level, int maxLines)
    {
        var marker = $"[{LevelName(level)}]";
        return Tail(maxLines * 6)
            .Where(line => line.Contains(marker, StringComparison.Ordinal))
            .TakeLast(maxLines)
            .ToList();
    }

    private void RotateIfNeeded()
    {
        var info = new FileInfo(LogPath);
        if (!info.Exists || info.Length < _maxBytes)
        {
            return;
        }

        for (var index = _maxFiles - 1; index >= 1; index--)
        {
            var source = index == 1 ? LogPath : $"{LogPath}.{index - 1}";
            var target = $"{LogPath}.{index}";
            if (!File.Exists(source))
            {
                continue;
            }

            if (index == _maxFiles - 1 && File.Exists(target))
            {
                File.Delete(target);
            }

            File.Move(source, target, true);
        }
    }
}