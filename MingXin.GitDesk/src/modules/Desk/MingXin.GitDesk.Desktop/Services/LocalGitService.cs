using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;

namespace MingXin.GitDesk.Desktop.Services;

/// <summary>一条提交的只读快照，供列表绑定。</summary>
public sealed record GitCommitInfo(string ShortHash, string Author, string Date, string Subject)
{
    public string AuthorAndDate => $"{Author} · {Date}";
}

/// <summary>工作区里的一个文件条目：git 状态码映射成中文标签 + 相对路径。</summary>
public sealed record GitFileStatus(string Code, string Label, string Path)
{
    /// <summary>该文件在本次提交里的增删摘要（如 +2 −1）；无 numstat 时为空串。</summary>
    public string StatText { get; init; } = string.Empty;

    /// <summary>重命名行的旧路径；其它行为空。</summary>
    public string OriginalPath { get; init; } = string.Empty;

    /// <summary>
    /// 工作区侧的改名（git status 只报“删除 + 未跟踪”，这里按内容一致或高相似配对出来）；索引里没有任何改名。
    /// </summary>
    public bool IsWorktreeRename { get; init; }

    /// <summary>改名同行改内容时的相似度（0-100）；0 表示内容完全一致或没算过。</summary>
    public int RenameSimilarity { get; init; }

    public bool IsRename => OriginalPath.Length > 0;

    /// <summary>处在合并冲突里（UU/AA/DD/DU/UD/AU/UA）：暂存与撤销都必须走冲突面板，不给直线入口。</summary>
    public bool IsConflicted => Code is "DD" or "AU" or "UD" or "UA" or "DU" or "AA" or "UU";

    /// <summary>界面上显示的名称：重命名写“新路径（原 旧路径）”，其余就是路径本身。</summary>
    public string PathText => IsRename ? $"{Path}（原 {OriginalPath}）" : Path;

    /// <summary>操作这条记录时要带的路径参数：重命名必须新旧一起给，git 才认得是一次改名。</summary>
    public IReadOnlyList<string> Pathspec => IsRename ? [OriginalPath, Path] : [Path];

    /// <summary>工作区列有改动：可以放进索引（含未跟踪的新文件）。重命名已经落在索引里，冲突文件走冲突面板。</summary>
    public bool CanStage => Code.Length >= 2
        && Code != "!!"
        && !IsConflicted
        && (IsWorktreeRename || (Code[1] != ' ' && !IsRename));

    /// <summary>索引列有改动且不是未跟踪/已忽略：可以把索引退回工作区（重命名退回后是“删除 + 未跟踪”两条）。</summary>
    public bool CanUnstage => Code.Length >= 2 && Code[0] != ' ' && Code != "??" && Code != "!!" && !IsConflicted
        && !IsWorktreeRename;

    /// <summary>已跟踪文件的工作区改动可以丢弃（git restore -- &lt;path&gt;）。未跟踪、重命名与冲突行不开放。</summary>
    public bool CanDiscard => Code.Length >= 2 && Code[1] != ' ' && Code != "??" && Code != "!!" && !IsRename && !IsConflicted
        && !IsWorktreeRename;

    /// <summary>可以把文件名还原成旧名字：索引侧重命名（R）与工作区侧配对出的改名都算。</summary>
    public bool CanRestoreRename => IsWorktreeRename || (IsRename && Code.Length >= 2 && Code[0] == 'R');

    public string Display => $"{Label}  {PathText}";
}

/// <summary>diff 里一行的类别，决定颜色：文件头、hunk 头、新增、删除、上下文。</summary>
public enum GitDiffLineKind
{
    Meta,
    Hunk,
    Added,
    Removed,
    Context
}

/// <summary>diff 的一行。Is* 供 XAML 的 Classes.xxx 布尔绑定做行级高亮。</summary>
public sealed record GitDiffLine(int Number, string Text, GitDiffLineKind Kind)
{
    /// <summary>这一行在旧文件里的行号；文件头、hunk 头与空行没有。</summary>
    public int? OldNumber { get; init; }

    /// <summary>这一行在新文件里的行号；删除行没有。</summary>
    public int? NewNumber { get; init; }

    /// <summary>左侧行号栏“旧”一列的文字；空串表示这一行在旧文件里没有对应行。</summary>
    public string OldText => OldNumber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>左侧行号栏“新”一列的文字；空串表示这一行在新文件里没有对应行。</summary>
    public string NewText => NewNumber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    public bool IsAdded => Kind == GitDiffLineKind.Added;
    public bool IsRemoved => Kind == GitDiffLineKind.Removed;
    public bool IsHunk => Kind == GitDiffLineKind.Hunk;
    public bool IsMeta => Kind == GitDiffLineKind.Meta;
}

/// <summary>单个文件的增删行数（二进制文件 git 给 "-"，这里记 0）。</summary>
public sealed record GitFileStat(string Path, int Added, int Removed)
{
    public string Display => $"{Path}  +{Added} −{Removed}";
}

/// <summary>按行操作时的一行目标：Deleted 用旧文件行号，Added 用新文件行号（都是绝对行号）。</summary>
public readonly record struct GitDiffSelection(bool Removed, int Number);

/// <summary>单个提交的只读详情：文件清单、逐文件增删、diff 行与截断标记。</summary>
public sealed class GitCommitDetail
{
    public required string ShortHash { get; init; }
    public required string AuthorAndDate { get; init; }
    public required string Subject { get; init; }
    public required IReadOnlyList<GitFileStatus> Files { get; init; }
    public required IReadOnlyList<GitFileStat> FileStats { get; init; }
    public required IReadOnlyList<GitDiffLine> Lines { get; init; }
    public required string DiffText { get; init; }
    public required int AddedLines { get; init; }
    public required int RemovedLines { get; init; }
    public required bool Truncated { get; init; }
}

/// <summary>单个文件的工作区/索引差异（只读）：diff 行、增删统计、是否截断、是否为未跟踪预览。</summary>
public sealed class GitWorkingDiff
{
    public required IReadOnlyList<GitDiffLine> Lines { get; init; }
    public required string DiffText { get; init; }
    public required int AddedLines { get; init; }
    public required int RemovedLines { get; init; }
    public required bool Truncated { get; init; }

    /// <summary>未跟踪文件没有 diff，这里给的是文件内容预览（每行记为新增）。</summary>
    public required bool IsPreview { get; init; }
}

/// <summary>本地仓库的一次只读采样：分支、HEAD、工作区改动与最近提交。</summary>
public sealed class GitRepositorySnapshot
{
    public required string Branch { get; init; }
    public required string HeadShortHash { get; init; }
    public required string RootPath { get; init; }
    public required bool IsDetached { get; init; }
    public required int ChangedCount { get; init; }
    public required int UntrackedCount { get; init; }

    /// <summary>已有文件进入索引（可被提交）的数量。</summary>
    public required int StagedCount { get; init; }

    public required IReadOnlyList<GitFileStatus> Files { get; init; }
    public required IReadOnlyList<GitCommitInfo> Commits { get; init; }
}

/// <summary>blame 的一行：行号、提交短哈希、作者、作者时间（日期）、提交标题、这一行的原文。</summary>
public sealed record GitBlameLine(
    int LineNumber,
    string ShortHash,
    string Author,
    string Date,
    string Summary,
    string Content);

/// <summary>
/// blame 的结果。Ok=false 时 Message 说明为什么没算（文件不在 HEAD 里 / 太大要确认 / git 报错）；
/// NeedsConfirm=true 表示只是等用户点“仍然计算”，不是失败。
/// </summary>
public sealed record GitBlameResult(
    bool Ok,
    bool NeedsConfirm,
    string Message,
    int TotalLines,
    IReadOnlyList<GitBlameLine> Lines)
{
    public static GitBlameResult Fail(string message) => new(false, false, message, 0, []);
}

/// <summary>
/// 提交历史的一组过滤条件：信息、作者、日期区间、路径、内容（pickaxe 或 grep）。
/// 空串表示这一项不参与过滤；只有内容项需要一个正则开关。
/// </summary>
public sealed record GitCommitQuery(
    string Message,
    string Author,
    string Since,
    string Until,
    string Path,
    string Content,
    bool UseRegex,
    bool Pickaxe)
{
    public static GitCommitQuery Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, false, true);

    /// <summary>除“正则开关”外是否一个条件都没填。</summary>
    public bool IsEmpty =>
        Message.Length == 0 && Author.Length == 0 && Since.Length == 0 &&
        Until.Length == 0 && Path.Length == 0 && Content.Length == 0;

    /// <summary>给搜索历史用的一行摘要，例如“作者=alice 内容=-S render”。</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Message.Length > 0) parts.Add($"信息={Message}");
        if (Author.Length > 0) parts.Add($"作者={Author}");
        if (Since.Length > 0) parts.Add($"自={Since}");
        if (Until.Length > 0) parts.Add($"至={Until}");
        if (Path.Length > 0) parts.Add($"路径={Path}");
        if (Content.Length > 0) parts.Add($"{(Pickaxe ? "pickaxe" : "grep")}={(UseRegex ? "正则:" : string.Empty)}{Content}");
        return parts.Count == 0 ? "（无条件）" : string.Join(" · ", parts);
    }
}

/// <summary>
/// 过滤结果。Ok=false 时 Message 说清是日期格式不对还是 git 报错；
/// Total 是命中的提交数（不是返回条数）；Truncated 表示命中超过上限、只取前 N 条。
/// </summary>
public sealed record GitCommitQueryResult(
    bool Ok,
    string Message,
    int Total,
    bool Truncated,
    IReadOnlyList<GitCommitInfo> Commits)
{
    public static GitCommitQueryResult Fail(string message) => new(false, message, 0, false, []);
}

/// <summary>
/// COMMIT-08 提交前检查的只读快照：冲突、合并/变基现场、暂存与未暂存数量、HEAD 是否已推送。
/// 冲突未解决一律不能提交；合并中允许提交（会生成合并提交），但要在界面上说清。
/// </summary>
public sealed record GitCommitPreflight(
    bool HasHead,
    int StagedCount,
    int UnstagedCount,
    IReadOnlyList<string> ConflictPaths,
    bool MergeInProgress,
    bool RebaseInProgress,
    string UpstreamName,
    bool HeadPushed)
{
    public bool HasConflicts => ConflictPaths.Count > 0;

    /// <summary>一行状态，直接放在提交区下面。</summary>
    public string StatusText
    {
        get
        {
            var parts = new List<string> { $"已暂存 {StagedCount} 个文件" };
            if (UnstagedCount > 0)
            {
                parts.Add($"另有 {UnstagedCount} 个未暂存（只提交已暂存内容）");
            }

            if (HasConflicts)
            {
                parts.Add($"{ConflictPaths.Count} 个冲突文件未解决");
            }

            if (MergeInProgress)
            {
                parts.Add("当前处于合并中，这次提交会作为合并提交");
            }

            if (RebaseInProgress)
            {
                parts.Add("当前处于变基中，提交会落到变基现场");
            }

            if (HeadPushed)
            {
                parts.Add($"HEAD 已在 {UpstreamName} 上");
            }

            return string.Join(" · ", parts);
        }
    }
}

/// <summary>单个 hook 的执行结果：Skipped 表示仓库里没有这个 hook。</summary>
public sealed record GitHookStep(string Name, string DisplayName, bool Skipped, bool Ok, int ExitCode, string Output);

/// <summary>
/// COMMIT-05 提交前校验结果：Ok=false 时 FailureText 说明卡在哪个 hook；
/// LogText 是完整原始日志（含被跳过的 hook 与每步退出码），LogPath 是落盘副本。
/// </summary>
public sealed record GitHookRunResult(
    bool Ok,
    bool TimedOut,
    bool Cancelled,
    bool NeedsTerminal,
    string FailureText,
    string LogText,
    string LogPath,
    int TimeoutSeconds,
    string FailedHook,
    IReadOnlyList<GitHookStep> Steps)
{
    public static GitHookRunResult None(string note) =>
        new(true, false, false, false, string.Empty, note, string.Empty, 0, string.Empty, []);
}

/// <summary>COMMIT-09 撤销上次提交的只读描述与执行结果。</summary>
public sealed record GitUndoCommitResult(
    bool Ok,
    bool WasPushed,
    string Subject,
    string Command,
    string UpstreamName,
    string Message);

/// <summary>
/// 通过系统 git 命令行只读读取本地仓库，不写仓库、不改配置、不联网。
/// 只做 rev-parse / log / status 三个查询；git 缺失或缺权限时抛带原文的异常。
/// </summary>
public sealed class LocalGitService
{
    private const int TimeoutMs = 10000;
    private const int MaxDiffChars = 20000;

    /// <summary>打开仓库的失败分类。每种都要能单独给出“接下来照做什么”，不能笼统报打开失败。</summary>
    public enum GitOpenFailure
    {
        None,
        EmptyPath,
        RelativePath,
        NotFound,
        NotRepository,
        PermissionDenied,
        UnsafeDirectory,
        Corrupt
    }

    /// <summary>
    /// 一次打开诊断。InputPath 保留用户填的（可能是符号链接别名），RealPath 是解掉链接后的真实路径；
    /// RootPath 只在能定位到仓库根时有值；FixCommand 只在有可复制修复命令时非空。
    /// </summary>
    public sealed record GitOpenDiagnosis(
        GitOpenFailure Kind,
        string InputPath,
        string RealPath,
        string RootPath,
        bool IsBare,
        bool IsWorktreeFile,
        bool ReadOnly,
        string Message,
        string FixCommand)
    {
        public bool Ok => Kind == GitOpenFailure.None;
    }

    /// <summary>
    /// 打开前的体检：路径形态 → 是否存在 → 是不是仓库 → git 认不认（safe.directory / 权限 / 损坏）。
    /// 正常仓库返回 Kind=None，并把已经跑通的 root / bare / worktree 形态带回去，省得 Read 再查一遍。
    /// </summary>
    public GitOpenDiagnosis Diagnose(string repositoryPath)
    {
        var input = (repositoryPath ?? string.Empty).Trim();
        if (input.Length == 0)
        {
            return Diagnosis(GitOpenFailure.EmptyPath, input, string.Empty, string.Empty, "还没有填仓库路径。");
        }

        // 从资源管理器复制来的长路径常带 \\?\ 前缀，git 不认，判断前先剥掉；显示时仍用用户原样。
        var stripped = StripLongPathPrefix(input);
        if (!Path.IsPathFullyQualified(stripped))
        {
            return Diagnosis(GitOpenFailure.RelativePath, input, string.Empty, string.Empty,
                "只能打开绝对路径。相对路径分不清参照物，从资源管理器复制完整路径再打开。");
        }

        var real = ResolveRealPath(stripped);
        if (!Directory.Exists(real))
        {
            return Diagnosis(GitOpenFailure.NotFound, input, real, string.Empty, "这个路径不存在。检查盘符或目录名是不是写错了。");
        }

        var bareResult = Run(real, "rev-parse", "--is-bare-repository");
        var isBare = bareResult.ExitCode == 0
            && bareResult.Output.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

        var topResult = Run(real, "rev-parse", "--show-toplevel");
        var gitEntry = FindGitEntry(real);
        var rootPath = topResult.ExitCode == 0 && topResult.Output.Trim().Length > 0
            ? NormalizePath(topResult.Output.Trim())
            : isBare ? real : string.Empty;

        if (!isBare && rootPath.Length == 0)
        {
            var error = string.Concat(topResult.Error, " ", bareResult.Error);
            var kind = ClassifyGitError(error);
            var fix = kind == GitOpenFailure.UnsafeDirectory
                ? BuildSafeDirectoryCommand(real)
                : string.Empty;

            if (gitEntry is null && kind == GitOpenFailure.NotRepository)
            {
                return Diagnosis(GitOpenFailure.NotRepository, input, real, string.Empty,
                    "这里不是仓库，往上也没找到 .git。可以在这里新建一个仓库。");
            }

            return Diagnosis(kind, input, real, string.Empty, DescribeGitError(kind, error), fix);
        }

        // 引用能定位不代表对象还在：HEAD 指向的对象读不出来就是损坏。这一步要在体检里就判掉，
        // 否则 Read 里 log/status 各自容错，坏仓库会「看起来能打开」，等于把损坏藏起来。
        var showRef = Run(real, "show-ref", "--head");
        if (showRef.ExitCode != 0
            && (showRef.Output + showRef.Error).Contains("bad ref", StringComparison.OrdinalIgnoreCase))
        {
            return Diagnosis(GitOpenFailure.Corrupt, input, real, rootPath,
                $"这个仓库的数据坏了：分支指针不指向任何提交（git 报 bad ref）。已进诊断入口，先看 git fsck 怎么说，别急着改。");
        }

        var headLine = showRef.Output
            .Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.EndsWith(" HEAD", StringComparison.Ordinal));
        if (headLine is { Length: > 8 })
        {
            var headSha = headLine[..headLine.IndexOf(' ')];
            var objectProbe = Run(real, "cat-file", "-e", headSha);
            if (objectProbe.ExitCode != 0)
            {
                return Diagnosis(GitOpenFailure.Corrupt, input, real, rootPath,
                    $"这个仓库的数据坏了：HEAD 指向一个读不出来的对象（{headSha[..8]}…）。已进诊断入口，先看 git fsck 怎么说，别急着改。");
            }
        }

        // 仓库形态已经能定位了，再确认能不能写：不能写就进只读模式，不能装作能改。
        var gitDir = ResolveGitDirectory(real, isBare);
        var writable = gitDir.Length > 0 && ProbeWritable(gitDir);
        var isWorktreeFile = gitEntry is not null && gitEntry.Value.IsFile;
        var note = writable
            ? string.Empty
            : "这个仓库只能读：它所在的目录不允许写入（可能是权限，也可能是只读盘）。改动类操作会失败，看和比照常可用。";

        return new GitOpenDiagnosis(
            GitOpenFailure.None,
            input,
            real,
            rootPath,
            isBare,
            isWorktreeFile,
            !writable,
            note,
            string.Empty);
    }

    /// <summary>空仓库（还没有任何提交）不算损坏；损坏指 git 自己都读不动对象库。</summary>
    public string SummarizeCorruption(string repositoryPath)
    {
        var real = ResolveRealPath(StripLongPathPrefix((repositoryPath ?? string.Empty).Trim()));
        var fsck = Run(real, "fsck", "--connectivity-only", "--no-progress");
        var text = string.Concat(fsck.Output, "\n", fsck.Error).Trim();
        if (text.Length == 0)
        {
            return "git 没有报告具体问题。";
        }

        var lines = text.Split('\n')
            .Select(line => line.TrimEnd('\r').Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("Checking", StringComparison.OrdinalIgnoreCase))
            .Take(6)
            .ToList();
        return lines.Count == 0 ? "git 没有报告具体问题。" : string.Join("\n", lines);
    }

    private static GitOpenDiagnosis Diagnosis(
        GitOpenFailure kind,
        string input,
        string real,
        string root,
        string message,
        string fix = "")
        => new(kind, input, real, root, false, false, false, message, fix);

    private static string DescribeGitError(GitOpenFailure kind, string error)
    {
        var detail = (error ?? string.Empty).Trim();
        var tail = detail.Length == 0 ? string.Empty : $"（git 说：{FirstLine(detail)}）";
        return kind switch
        {
            GitOpenFailure.UnsafeDirectory =>
                $"git 拒绝打开：这个仓库属于别的用户，git 为了保护它会拒绝读取。{tail}",
            GitOpenFailure.PermissionDenied =>
                $"没有权限读这个目录。换一个有权限的位置，或者让管理员放开这个目录。{tail}",
            GitOpenFailure.Corrupt =>
                $"这个仓库的数据看起来坏了，git 读不动它。{tail}",
            _ => $"这里不是仓库，找不到 .git{tail}"
        };
    }

    private static string FirstLine(string text)
    {
        var index = text.IndexOfAny(new[] { '\r', '\n' });
        return (index < 0 ? text : text[..index]).Trim();
    }

    private static GitOpenFailure ClassifyGitError(string error)
    {
        var text = (error ?? string.Empty).ToLowerInvariant();
        if (text.Contains("dubious ownership") || text.Contains("safe.directory"))
        {
            return GitOpenFailure.UnsafeDirectory;
        }

        if (text.Contains("permission denied") || text.Contains("access is denied") || text.Contains("cannot open"))
        {
            return GitOpenFailure.PermissionDenied;
        }

        if (text.Contains("corrupt") || text.Contains("bad object") || text.Contains("bad revision")
            || text.Contains("not a valid object name") || text.Contains("unable to read"))
        {
            return GitOpenFailure.Corrupt;
        }

        return GitOpenFailure.NotRepository;
    }

    /// <summary>git 给的修法要能整条复制走；路径用引号包住，带空格也不会被拆开。</summary>
    private static string BuildSafeDirectoryCommand(string path)
        => $"git config --global --add safe.directory \"{path.Replace("\\", "/", StringComparison.Ordinal)}\"";

    private static string StripLongPathPrefix(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            return path[4..];
        }

        if (path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return path[4..];
        }

        return path;
    }

    /// <summary>符号链接按真实路径解析；解析不了就退回原文，不让链接本身成为打开失败的理由。</summary>
    private static string ResolveRealPath(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            var target = info.ResolveLinkTarget(true);
            var resolved = target?.FullName ?? info.FullName;
            return Path.GetFullPath(resolved);
        }
        catch
        {
            return path;
        }
    }

    /// <summary>从当前目录往上找 .git：目录形式是普通仓库，文件形式是 worktree 或 submodule。</summary>
    private static (string Path, bool IsFile)? FindGitEntry(string start)
    {
        try
        {
            var current = new DirectoryInfo(Path.GetFullPath(start));
            while (current is not null)
            {
                var asDirectory = Path.Combine(current.FullName, ".git");
                if (Directory.Exists(asDirectory))
                {
                    return (asDirectory, false);
                }

                if (File.Exists(asDirectory))
                {
                    return (asDirectory, true);
                }

                current = current.Parent;
            }
        }
        catch
        {
            // 权限或路径异常都不该把诊断本身弄崩，交给调用方按“找不到 .git”处理。
        }

        return null;
    }

    /// <summary>能写的判断点在真正的 git 目录上：worktree 的 .git 是文件，要让里面那行 gitdir 指到的地方去试。</summary>
    private static string ResolveGitDirectory(string workTree, bool isBare)
    {
        if (isBare)
        {
            return workTree;
        }

        var entry = FindGitEntry(workTree);
        if (entry is null)
        {
            return string.Empty;
        }

        if (!entry.Value.IsFile)
        {
            return entry.Value.Path;
        }

        try
        {
            var first = File.ReadLines(entry.Value.Path).FirstOrDefault() ?? string.Empty;
            const string prefix = "gitdir:";
            if (!first.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            var target = first.TrimStart()[prefix.Length..].Trim();
            var resolved = Path.IsPathFullyQualified(target)
                ? target
                : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(entry.Value.Path) ?? workTree, target));
            return Directory.Exists(resolved) ? resolved : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>写一个立刻就删的探针文件；这个仓库能不能改，看它就够了。</summary>
    private static bool ProbeWritable(string directory)
    {
        var probe = Path.Combine(directory, $".gitdesk-probe-{Guid.NewGuid():N}.tmp");
        try
        {
            using var stream = new FileStream(
                probe,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                1,
                FileOptions.DeleteOnClose);
            stream.WriteByte(0);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public GitRepositorySnapshot Read(string repositoryPath, int maxCommits = 5)
    {
        var path = (repositoryPath ?? string.Empty).Trim();
        if (path.Length == 0)
        {
            throw new InvalidOperationException("填写本地仓库路径后再打开。");
        }

        if (!Directory.Exists(path))
        {
            throw new InvalidOperationException($"路径不存在：{path}");
        }

        var inside = Run(path, "rev-parse", "--is-inside-work-tree");
        if (inside.ExitCode != 0 || inside.Output.Trim() != "true")
        {
            throw new InvalidOperationException($"这里不是 Git 仓库（找不到 .git）：{path}");
        }

        var branchResult = Run(path, "rev-parse", "--abbrev-ref", "HEAD");
        var branch = branchResult.ExitCode == 0 ? branchResult.Output.Trim() : string.Empty;

        // 允许打开仓库的子目录，但要告诉用户实际仓库根在哪。
        var rootResult = Run(path, "rev-parse", "--show-toplevel");
        var rootPath = rootResult.ExitCode == 0 && rootResult.Output.Trim().Length > 0
            ? NormalizePath(rootResult.Output.Trim())
            : path;

        var headResult = Run(path, "rev-parse", "--short", "HEAD");
        var head = headResult.ExitCode == 0 ? headResult.Output.Trim() : string.Empty;

        var isDetached = string.Equals(branch, "HEAD", StringComparison.OrdinalIgnoreCase);

        var logResult = Run(
            path,
            "log",
            $"-n{Math.Clamp(maxCommits, 1, 50)}",
            "--pretty=format:%h%x1f%an%x1f%ad%x1f%s",
            "--date=format:%Y-%m-%d %H:%M");

        var commits = new List<GitCommitInfo>();
        if (logResult.ExitCode == 0)
        {
            foreach (var line in logResult.Output.Split('\n'))
            {
                var text = line.TrimEnd('\r');
                if (text.Length == 0)
                {
                    continue;
                }

                // 提交标题里可能含竖线等字符，所以用 \u001f 分隔字段，不按可见符号切。
                var parts = text.Split('\u001f');
                if (parts.Length < 4)
                {
                    continue;
                }

                commits.Add(new GitCommitInfo(parts[0], parts[1], parts[2], parts[3]));
            }
        }

        var statusResult = Run(path, "status", "--porcelain=v1");
        var files = new List<GitFileStatus>();
        var changed = 0;
        var untracked = 0;
        var staged = 0;
        if (statusResult.ExitCode == 0)
        {
            foreach (var line in statusResult.Output.Split('\n'))
            {
                var text = line.TrimEnd('\r');
                if (text.Length < 4)
                {
                    continue;
                }

                var code = text[..2];
                var filePath = text[3..].Trim();
                var originalPath = string.Empty;
                var arrow = filePath.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrow > 0)
                {
                    originalPath = filePath[..arrow];
                    filePath = filePath[(arrow + 4)..];
                }

                if (filePath.Length == 0)
                {
                    continue;
                }

                if (code.StartsWith("??", StringComparison.Ordinal))
                {
                    untracked++;
                }
                else
                {
                    changed++;
                    if (code[0] != ' ')
                    {
                        staged++;
                    }
                }

                // 单个仓库的改动清单不该无限撑开界面，超过 200 条只保留前 200 条。
                if (files.Count < 200)
                {
                    files.Add(new GitFileStatus(code, LabelFor(code), filePath) { OriginalPath = originalPath });
                }
            }
        }

        // git status 对工作区里的改名只会报“ D 旧 + ?? 新”两条；内容一致就配对成一条重命名行，让人能一眼认出来。
        var paired = PairWorktreeRenames(path, files);
        untracked -= paired;

        return new GitRepositorySnapshot
        {
            Branch = string.IsNullOrEmpty(branch) ? "(未命名分支)" : branch,
            HeadShortHash = string.IsNullOrEmpty(head) ? "—" : head,
            RootPath = rootPath,
            IsDetached = isDetached,
            ChangedCount = changed,
            UntrackedCount = untracked,
            StagedCount = staged,
            Files = files,
            Commits = commits
        };
    }

    /// <summary>本地分支名清单（只读）。远程分支不在此列，避免把远端名当成可直接切的目标。</summary>
    public IReadOnlyList<string> ReadBranches(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var result = Run(root, "branch", "--format=%(refname:short)");
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Error.Trim());
        }

        var names = new List<string>();
        foreach (var line in result.Output.Split('\n'))
        {
            var name = line.Trim();
            if (name.Length > 0)
            {
                names.Add(name);
            }
        }

        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>远程跟踪分支的短名（origin/main 这种），给"从远程分支建"当起点候选。</summary>
    public IReadOnlyList<string> ReadRemoteBranchRefs(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var result = Run(root, "for-each-ref", "refs/remotes", "--format=%(refname:short)");
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Error.Trim());
        }

        var names = new List<string>();
        foreach (var line in result.Output.Split('\n'))
        {
            var name = line.Trim();
            if (name.Length == 0 || name.EndsWith("/HEAD", StringComparison.Ordinal))
            {
                continue;
            }

            names.Add(name);
        }

        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    /// <summary>
    /// 子模块状态（`git submodule status`，只读）：切换分支后看一眼有没有没跟上的子模块。
    /// 没有 .gitmodules 时返回空列表。
    /// </summary>
    public IReadOnlyList<string> ReadSubmoduleStatus(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var result = Run(root, "submodule", "status");
        if (result.ExitCode != 0)
        {
            return [];
        }

        return SplitLines(result.Output);
    }

    /// <summary>一条 stash：序号（stash@{n} 的 n）、引用、说明、连带存走的未跟踪文件数。</summary>
    public sealed record GitStashEntry(int Index, string Ref, string Message, int UntrackedCount = 0);

    /// <summary>stash 列表，最近的在最前面（和 git 一致）。</summary>
    public IReadOnlyList<GitStashEntry> ReadStashes(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var result = Run(root, "stash", "list", "--format=%gd%x1f%gs");
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Error.Trim());
        }

        var entries = new List<GitStashEntry>();
        foreach (var line in SplitLines(result.Output))
        {
            var parts = line.Split('\u001f');
            if (parts.Length < 2)
            {
                continue;
            }

            var reference = parts[0].Trim();
            var indexText = reference.StartsWith("stash@{", StringComparison.Ordinal) && reference.EndsWith('}')
                ? reference[7..^1]
                : string.Empty;
            if (!int.TryParse(indexText, out var index))
            {
                continue;
            }

            entries.Add(new GitStashEntry(index, reference, parts[1].Trim()));
        }

        entries.Sort((left, right) => left.Index.CompareTo(right.Index));
        return entries;
    }

    /// <summary>把当前改动存进 stash；工作区干净时直接拒绝，空 stash 没有意义。</summary>
    public GitStashEntry SaveStash(string repositoryPath, string message, bool includeUntracked)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        if (!HasWorktreeChanges(root, includeUntracked))
        {
            throw new InvalidOperationException("工作区是干净的，没有可暂存的改动。");
        }

        var text = (message ?? string.Empty).Trim();
        var untrackedCount = includeUntracked ? CountUntrackedFiles(root) : 0;
        var args = new List<string> { "stash", "push" };
        if (includeUntracked)
        {
            args.Add("--include-untracked");
        }

        if (text.Length > 0)
        {
            args.Add("-m");
            args.Add(text);
        }

        var result = Run(root, [.. args]);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(Truncate(result.Error.Trim()));
        }

        var entries = ReadStashes(root);
        return entries.Count > 0
            ? entries[0] with { UntrackedCount = untrackedCount }
            : new GitStashEntry(0, "stash@{0}", text, untrackedCount);
    }

    /// <summary>`git stash -u` 会把仓库里所有未跟踪文件一起带走，先数一遍好如实告诉人。</summary>
    private int CountUntrackedFiles(string root)
    {
        var status = Run(root, "status", "--porcelain=v1", "--untracked-files=normal");
        if (status.ExitCode != 0)
        {
            return 0;
        }

        return SplitLines(status.Output).Count(line => line.StartsWith("??", StringComparison.Ordinal));
    }

    /// <summary>
    /// 看一条 stash 的差异（只读）。带 --include-untracked：存的时候勾了"带上未跟踪文件"，
    /// 那部分在 stash 的第三父提交里，不带这个开关会看不到，人会以为存空了。
    /// 老 git 不认这个开关就退回普通 show。
    /// </summary>
    public string ReadStashDiff(string repositoryPath, int index)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var entry = ReadStashes(root).FirstOrDefault(item => item.Index == index)
            ?? throw new InvalidOperationException($"没有 stash@{{{index}}} 了，列表可能刚变过，刷新一下。");
        var result = Run(root, "stash", "show", "-p", "--include-untracked", entry.Ref);
        if (result.ExitCode != 0)
        {
            result = Run(root, "stash", "show", "-p", entry.Ref);
        }

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(Truncate(result.Error.Trim()));
        }

        var text = result.Output;
        return text.Length == 0
            ? "这条 stash 没有内容差异（可能只暂存了文件模式或空改动）。"
            : text.Length > MaxDiffChars ? Truncate(text) : text;
    }

    /// <summary>一次 stash 应用的结果；冲突时 stash 必须留着，不能替用户 drop。</summary>
    public sealed record GitStashResult(bool Ok, bool Conflicted, string Message);

    /// <summary>apply 保留 stash，pop 成功才删；冲突一律保留并交给冲突面板。</summary>
    public GitStashResult ApplyStash(string repositoryPath, int index, bool pop)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var entry = ReadStashes(root).FirstOrDefault(item => item.Index == index)
            ?? throw new InvalidOperationException($"没有 stash@{{{index}}} 了，列表可能刚变过，刷新一下。");
        var result = Run(root, "stash", pop ? "pop" : "apply", entry.Ref);
        if (result.ExitCode == 0)
        {
            return new GitStashResult(
                true,
                false,
                pop ? $"已弹出 {entry.Ref}（stash 已删除）" : $"已应用 {entry.Ref}，stash 还留着");
        }

        var conflicted = result.Output.Contains("CONFLICT", StringComparison.Ordinal)
            || ReadUnmergedFiles(root).Count > 0;
        if (conflicted)
        {
            return new GitStashResult(
                false,
                true,
                $"应用 {entry.Ref} 有冲突：stash 没删，先去冲突面板处理，处理完再决定 drop。");
        }

        throw new InvalidOperationException(Truncate(result.Error.Trim().Length > 0 ? result.Error.Trim() : result.Output.Trim()));
    }

    /// <summary>删掉一条 stash。删了就找不回来，界面上要先确认。</summary>
    public void DropStash(string repositoryPath, int index)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var entry = ReadStashes(root).FirstOrDefault(item => item.Index == index)
            ?? throw new InvalidOperationException($"没有 stash@{{{index}}} 了，列表可能刚变过，刷新一下。");
        var result = Run(root, "stash", "drop", entry.Ref);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(Truncate(result.Error.Trim()));
        }
    }

    /// <summary>
    /// 名字能不能用：空串表示可以，非空就是要给用户看的那句话。
    /// 只做判断不抛异常，供输入框边打边提示。
    /// </summary>
    public string CheckBranchName(string repositoryPath, string branch)
    {
        var name = (branch ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return string.Empty;
        }

        if (repositoryPath.Trim().Length == 0)
        {
            return string.Empty;
        }

        var root = RequireRepositoryRoot(repositoryPath);
        try
        {
            var checkedName = ValidateBranchName(root, name);
            if (ReadBranches(root).Contains(checkedName, StringComparer.Ordinal))
            {
                return $"已经有分支 {checkedName} 了。";
            }
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }

        return string.Empty;
    }

    /// <summary>一条远端：名字 + 拉取/推送地址。地址展示前要脱敏，别把 token 打到界面上。</summary>
    public sealed record GitRemoteInfo(string Name, string FetchUrl, string PushUrl);

    /// <summary>一次远端探测的结果：成功与否、能看到多少分支、给用户看的一句话。</summary>
    public sealed record GitRemoteProbe(bool Ok, int RefCount, string Message, GitDeskRemoteDiagnosis? Diagnosis = null);

    /// <summary>本地配置里的远端清单（`git remote -v`，只读）。推拉地址不同时会分别给出。</summary>
    public IReadOnlyList<GitRemoteInfo> ReadRemotes(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var result = Run(root, "remote", "-v");
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Error.Trim());
        }

        var order = new List<string>();
        var fetch = new Dictionary<string, string>(StringComparer.Ordinal);
        var push = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in result.Output.Split('\n'))
        {
            var text = line.TrimEnd('\r').Trim();
            if (text.Length == 0)
            {
                continue;
            }

            var parts = text.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var name = parts[0].Trim();
            var url = parts[1].Trim();
            var isPush = url.EndsWith("(push)", StringComparison.Ordinal);
            url = url.Replace("(fetch)", string.Empty, StringComparison.Ordinal)
                .Replace("(push)", string.Empty, StringComparison.Ordinal)
                .Trim();

            if (!order.Contains(name))
            {
                order.Add(name);
            }

            if (isPush)
            {
                push[name] = url;
            }
            else
            {
                fetch[name] = url;
            }
        }

        return order
            .Select(name => new GitRemoteInfo(
                name,
                fetch.TryGetValue(name, out var fetchUrl) ? fetchUrl : string.Empty,
                push.TryGetValue(name, out var pushUrl) ? pushUrl : fetch.TryGetValue(name, out var fallback) ? fallback : string.Empty))
            .ToList();
    }

    /// <summary>
    /// 测试远端连接：`git ls-remote --heads` 只读列出分支，不写任何引用。
    /// 关掉终端交互（GIT_TERMINAL_PROMPT=0 / GCM_INTERACTIVE=never），凭据缺失时立刻失败而不是挂着等输入。
    /// </summary>
    public GitRemoteProbe TestRemote(string repositoryPath, string remoteName)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var name = (remoteName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new InvalidOperationException("先选一个远端。");
        }

        if (!ReadRemotes(root).Any(remote => string.Equals(remote.Name, name, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"没有名为 {name} 的远端。");
        }

        var result = RunNetwork(root, 20000, "ls-remote", "--heads", name);
        if (result.ExitCode == 0)
        {
            var count = result.Output
                .Split('\n')
                .Count(line => line.Trim().Length > 0);
            return new GitRemoteProbe(true, count, $"连接正常，可见 {count} 个分支");
        }

        var error = RedactUrl(result.Error.Trim());
        if (error.Length == 0)
        {
            error = "git 没有返回错误详情";
        }

        // 留着旧的分类文案（兼容既有调用），同时补一份可判定“能不能重试、要不要改凭据”的诊断。
        var diagnosis = GitDeskRemoteDiagnoser.Classify(error, result.ExitCode);
        return new GitRemoteProbe(false, 0, ClassifyRemoteError(error), diagnosis);
    }

    /// <summary>一次抓取的结果：成功与否、更新了多少个远端分支、给用户看的说明。</summary>
    public sealed record GitFetchResult(bool Ok, int UpdatedRefs, string Message, GitDeskRemoteDiagnosis? Diagnosis = null);

    /// <summary>
    /// 抓取远端：`git fetch <remote>` 只更新 `refs/remotes/*`，不动本地分支、索引与工作区。
    /// 不加 `--prune`（删引用属于另一种破坏性操作），也不自动合并——合并是下一步的事。
    /// </summary>
    public GitFetchResult FetchRemote(string repositoryPath, string remoteName)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var name = (remoteName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new InvalidOperationException("先选一个远端。");
        }

        if (!ReadRemotes(root).Any(remote => string.Equals(remote.Name, name, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"没有名为 {name} 的远端。");
        }

        var result = RunNetwork(root, 60000, "fetch", name);

        // git fetch 把进度与引用变化都写在 stderr：`+ abc..def main -> origin/main`，只数带“->”的行。
        var updated = result.Error
            .Split('\n')
            .Count(line => line.Contains("->", StringComparison.Ordinal));

        if (result.ExitCode == 0)
        {
            return updated > 0
                ? new GitFetchResult(true, updated, $"已抓取，更新 {updated} 个远端分支（本地分支与工作区未动）")
                : new GitFetchResult(true, 0, "已抓取，远端没有新内容（本地分支与工作区未动）");
        }

        var error = RedactUrl(result.Error.Trim());
        if (error.Length == 0)
        {
            error = "git 没有返回错误详情";
        }

        var diagnosis = GitDeskRemoteDiagnoser.Classify(error, result.ExitCode, result.ExitCode == -1);
        return new GitFetchResult(false, 0, "抓取失败：" + diagnosis.Summary, diagnosis);
    }

    /// <summary>带重试的抓取：只重试“网络类”失败，认证/权限/地址类失败一次就停，避免把账号刷锁。</summary>
    public sealed record GitFetchRetryResult(bool Ok, int Attempts, GitFetchResult Last, IReadOnlyList<string> AttemptLog);

    /// <summary>
    /// 抓取是幂等的（只动 refs/remotes/*），所以失败可以原地重试。
    /// 每次失败都记一行“第 N 次：类别”，全失败时把这三行直接给用户看。
    /// </summary>
    public GitFetchRetryResult FetchRemoteWithRetry(string repositoryPath, string remoteName, int maxAttempts = 3, int delayMs = 600)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var attempts = Math.Clamp(maxAttempts, 1, 5);
        var log = new List<string>();
        GitFetchResult last = new(true, 0, "没有执行");

        for (var index = 1; index <= attempts; index++)
        {
            last = FetchRemote(root, remoteName);
            if (last.Ok)
            {
                log.Add($"第 {index} 次：成功");
                return new GitFetchRetryResult(true, index, last, log);
            }

            var kind = last.Diagnosis?.Kind ?? GitDeskRemoteFailureKind.Unknown;
            log.Add($"第 {index} 次：{KindText(kind)}");
            if (last.Diagnosis is { CanRetry: false })
            {
                log.Add("这一类失败重试没有意义，已停止。");
                return new GitFetchRetryResult(false, index, last, log);
            }

            if (index < attempts && delayMs > 0)
            {
                Thread.Sleep(delayMs);
            }
        }

        return new GitFetchRetryResult(false, attempts, last, log);
    }

    private static string KindText(GitDeskRemoteFailureKind kind) => kind switch
    {
        GitDeskRemoteFailureKind.Auth => "认证失败",
        GitDeskRemoteFailureKind.Permission => "权限不足",
        GitDeskRemoteFailureKind.Network => "网络中断",
        GitDeskRemoteFailureKind.Certificate => "证书问题",
        GitDeskRemoteFailureKind.Proxy => "代理问题",
        GitDeskRemoteFailureKind.RepositoryMissing => "仓库不存在",
        GitDeskRemoteFailureKind.Timeout => "超时",
        GitDeskRemoteFailureKind.Lfs => "LFS 失败",
        GitDeskRemoteFailureKind.Unknown => "未知失败",
        _ => "没有失败"
    };

    /// <summary>当前分支相对上游的位置：有没有上游、领先/落后几个提交。</summary>
    public sealed record GitPushStatus(string Branch, string Upstream, string RemoteName, string RemoteBranch, int Ahead, int Behind)
    {
        public bool HasUpstream => Upstream.Length > 0;

        public bool CanPush => HasUpstream && Ahead > 0 && Behind == 0;

        /// <summary>只有“本地有独有提交、远端也有本地没有的提交”时才需要安全强制推送。</summary>
        public bool CanForcePush => HasUpstream && Ahead > 0 && Behind > 0;
    }

    /// <summary>一次推送的结果：成功与否、推了几个提交、给用户看的说明。</summary>
    public sealed record GitPushResult(bool Ok, int PushedCommits, string Message, GitDeskRemoteDiagnosis? Diagnosis = null);

    /// <summary>读当前分支的上游与领先/落后计数（只读）。游离 HEAD 或没有上游时返回空上游。</summary>
    public GitPushStatus ReadPushStatus(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var branchResult = Run(root, "rev-parse", "--abbrev-ref", "HEAD");
        var branch = branchResult.ExitCode == 0 ? branchResult.Output.Trim() : string.Empty;
        if (branch.Length == 0 || string.Equals(branch, "HEAD", StringComparison.Ordinal))
        {
            return new GitPushStatus(branch, string.Empty, string.Empty, string.Empty, 0, 0);
        }

        var upstreamResult = Run(root, "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}");
        var upstream = upstreamResult.ExitCode == 0 ? upstreamResult.Output.Trim() : string.Empty;
        if (upstream.Length == 0)
        {
            return new GitPushStatus(branch, string.Empty, string.Empty, string.Empty, 0, 0);
        }

        var slash = upstream.IndexOf('/');
        var remoteName = slash > 0 ? upstream[..slash] : upstream;
        var remoteBranch = slash > 0 && slash + 1 < upstream.Length ? upstream[(slash + 1)..] : upstream;

        var ahead = 0;
        var behind = 0;
        var counts = Run(root, "rev-list", "--left-right", "--count", $"{upstream}...HEAD");
        if (counts.ExitCode == 0)
        {
            // 左边是上游独有（落后）、右边是本地独有（领先）。
            var parts = counts.Output.Trim().Split(['\t', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0)
            {
                int.TryParse(parts[0], out behind);
            }

            if (parts.Length > 1)
            {
                int.TryParse(parts[1], out ahead);
            }
        }

        return new GitPushStatus(branch, upstream, remoteName, remoteBranch, ahead, behind);
    }

    /// <summary>
    /// 推送当前分支到它的上游：没有上游、落后于远端、非快进一律拒绝；永不 force。
    /// 只发提交，不动工作区；远端拒绝时把 git 原文按类翻译成可操作的话。
    /// </summary>
    public GitPushResult Push(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var status = ReadPushStatus(root);
        if (!status.HasUpstream)
        {
            throw new InvalidOperationException(
                $"当前分支 {status.Branch} 没有上游分支，先在命令行建立跟踪：git push -u <remote> {status.Branch}。");
        }

        if (status.Behind > 0)
        {
            throw new InvalidOperationException($"远端有 {status.Behind} 个本地没有的提交，先抓取并合并，再推送。");
        }

        if (status.Ahead == 0)
        {
            return new GitPushResult(true, 0, "没有需要推送的提交");
        }

        var result = RunNetwork(root, 120000, "push");
        if (result.ExitCode == 0)
        {
            return new GitPushResult(true, status.Ahead, $"已推送 {status.Ahead} 个提交到 {status.Upstream}");
        }

        var error = RedactUrl((result.Error + "\n" + result.Output).Trim());
        if (error.Length == 0)
        {
            error = "git 没有返回错误详情";
        }

        var diagnosis = GitDeskRemoteDiagnoser.Classify(error, result.ExitCode, result.ExitCode == -1);
        return new GitPushResult(false, 0, "推送失败：" + diagnosis.Summary, diagnosis);
    }

    /// <summary>
    /// 安全强制推送：只走 <c>--force-with-lease</c>，期望值就是本地那个远端跟踪分支（上次抓取时的远端状态），
    /// 所以不会自动 fetch，别人在我们上次抓取后推的提交会被 lease 拦下。永远不发裸 <c>--force</c>。
    /// </summary>
    public GitPushResult ForcePush(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var status = ReadPushStatus(root);
        if (!status.HasUpstream)
        {
            throw new InvalidOperationException(
                $"当前分支 {status.Branch} 没有上游分支，不能强制推送；先建立跟踪：git push -u <remote> {status.Branch}。");
        }

        var lease = Run(root, "rev-parse", "-q", "--verify", $"refs/remotes/{status.Upstream}");
        if (lease.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"本地没有 {status.Upstream} 这个远端跟踪分支，先抓取一次再强制推送（否则没有可校验的基准）。");
        }

        if (status.Ahead == 0)
        {
            throw new InvalidOperationException(status.Behind > 0
                ? $"本地没有独有提交（落后 {status.Behind} 个），没有可以覆盖远端的内容。"
                : "本地和上游一致，没有要推送的提交。");
        }

        var result = RunNetwork(root, 120000, "push", "--force-with-lease");
        if (result.ExitCode == 0)
        {
            var covered = status.Behind > 0 ? $"，覆盖了 {status.Behind} 个远端提交" : string.Empty;
            return new GitPushResult(true, status.Ahead, $"已安全强制推送 {status.Ahead} 个提交到 {status.Upstream}（--force-with-lease{covered}）");
        }

        var error = RedactUrl((result.Error + "\n" + result.Output).Trim());
        if (error.Length == 0)
        {
            error = "git 没有返回错误详情";
        }

        var forceDiagnosis = GitDeskRemoteDiagnoser.Classify(error, result.ExitCode, result.ExitCode == -1);
        return new GitPushResult(false, 0, "强制推送失败：" + forceDiagnosis.Summary, forceDiagnosis);
    }

    /// <summary>改写一条中间提交的信息：只换 commit 对象、不动树，后代提交用 rebase --onto 重放。</summary>
    public sealed record GitRewordResult(bool Ok, string OldHash, string NewHash, string Message);

    /// <summary>读一条提交的完整信息（标题 + 正文），用于“改写信息”预填。</summary>
    public string ReadCommitMessage(string repositoryPath, string commitHash)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var target = Run(root, "rev-parse", "--verify", $"{commitHash}^{{commit}}");
        if (target.ExitCode != 0)
        {
            throw new InvalidOperationException($"当前仓库里找不到提交 {commitHash}。");
        }

        var message = Run(root, "log", "-1", "--format=%B", target.Output.Trim());
        if (message.ExitCode != 0)
        {
            throw new InvalidOperationException($"读取提交信息失败：{message.Error.Trim()}");
        }

        return message.Output.Replace("\r\n", "\n").TrimEnd('\n');
    }

    /// <summary>
    /// 改写中间提交的提交信息（reword 的单条版）：
    /// 用 commit-tree 造一条同树、同父、同作者、只换信息的新提交，再 `rebase --onto` 把后代重放到它上面。
    /// 边界：工作区必须干净、无合并、无 rebase 进行中；目标必须是当前分支上、且尚未推送到上游的普通提交（一个父）。
    /// 失败自动 `rebase --abort` 回滚，不留半个变基态。
    /// </summary>
    public GitRewordResult RewordCommit(string repositoryPath, string commitHash, string message)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        if (Run(root, "rev-parse", "-q", "--verify", "MERGE_HEAD").ExitCode == 0)
        {
            throw new InvalidOperationException("合并进行中，先把冲突处理完再改写提交。");
        }

        if (Directory.Exists(Path.Combine(root, ".git", "rebase-merge"))
            || Directory.Exists(Path.Combine(root, ".git", "rebase-apply")))
        {
            throw new InvalidOperationException("已经有一个变基/改写在进行中，先完成或 abort。");
        }

        var dirty = Run(root, "status", "--porcelain", "--untracked-files=no").Output.Trim();
        if (dirty.Length > 0)
        {
            throw new InvalidOperationException("工作区还有未提交的改动，先提交或撤销再改写（改写要在干净的工作区上做）。");
        }

        var normalized = NormalizeCommitMessage(message);
        ValidateCommitMessage(normalized);

        var targetResult = Run(root, "rev-parse", "--verify", $"{commitHash}^{{commit}}");
        if (targetResult.ExitCode != 0)
        {
            throw new InvalidOperationException($"当前仓库里找不到提交 {commitHash}。");
        }

        var target = targetResult.Output.Trim();
        var status = ReadPushStatus(root);
        if (!status.HasUpstream)
        {
            throw new InvalidOperationException(
                $"当前分支 {status.Branch} 没有上游分支，判断不了哪些提交还没推送，先建立跟踪再改写。");
        }

        if (Run(root, "merge-base", "--is-ancestor", target, "HEAD").ExitCode != 0)
        {
            throw new InvalidOperationException("只支持改写当前分支历史上的提交。");
        }

        if (Run(root, "merge-base", "--is-ancestor", target, status.Upstream).ExitCode == 0)
        {
            throw new InvalidOperationException(
                $"这条提交已经在 {status.Upstream} 上了，改写会重写已发布的历史；真要改就得改完再安全强制推送，本工具不替你做这个决定。");
        }

        var parentLine = Run(root, "rev-list", "--parents", "-n", "1", target).Output.Trim();
        var parts = parentLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
        {
            throw new InvalidOperationException("只支持只有一个父提交的普通提交；合并提交和仓库第一条提交不能在这里改写。");
        }

        var parent = parts[1];
        var tree = Run(root, "rev-parse", $"{target}^{{tree}}").Output.Trim();
        var author = Run(root, "log", "-1", "--format=%an%x00%ae%x00%aI", target).Output.TrimEnd('\n').Split('\0');
        if (author.Length < 3)
        {
            throw new InvalidOperationException("读取原提交的作者信息失败，为安全起见不改写。");
        }

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["GIT_AUTHOR_NAME"] = author[0],
            ["GIT_AUTHOR_EMAIL"] = author[1],
            ["GIT_AUTHOR_DATE"] = author[2]
        };

        var created = RunWithEnv(root, environment, "commit-tree", tree, "-p", parent, "-m", normalized);
        if (created.ExitCode != 0)
        {
            throw new InvalidOperationException($"造新提交失败：{created.Error.Trim()}");
        }

        var newHash = created.Output.Trim();
        var rebase = Run(root, "rebase", "--onto", newHash, target, status.Branch);
        if (rebase.ExitCode != 0)
        {
            Run(root, "rebase", "--abort");
            var detail = (rebase.Error + "\n" + rebase.Output).Trim();
            throw new InvalidOperationException($"改写失败，已回滚到改写前（rebase --abort）：{Truncate(detail)}");
        }

        return new GitRewordResult(true, target, newHash,
            $"已改写提交 {Short(target)} 的信息 → {Short(newHash)}，后续提交已重放到它上面（代码未动）");
    }

    private static string Short(string hash) => hash.Length > 7 ? hash[..7] : hash;

    private static string ClassifyPushError(string error)
    {
        var firstLine = error.Split('\n')[0].Trim();
        var text = error.ToLowerInvariant();

        if (text.Contains("stale info", StringComparison.Ordinal)
            || text.Contains("force-with-lease", StringComparison.Ordinal))
        {
            return $"远端在你上次抓取之后又有了新提交，lease 校验不通过，先抓取确认再决定要不要覆盖。{firstLine}";
        }

        if (text.Contains("non-fast-forward", StringComparison.Ordinal)
            || text.Contains("fetch first", StringComparison.Ordinal)
            || text.Contains("rejected", StringComparison.Ordinal))
        {
            return $"远端有更新的提交（非快进被拒），先抓取并合并再推。{firstLine}";
        }

        if (text.Contains("protected branch", StringComparison.Ordinal)
            || text.Contains("pre-receive hook declined", StringComparison.Ordinal))
        {
            return $"远端策略拒绝了这次推送（分支保护或钩子校验）。{firstLine}";
        }

        if (text.Contains("permission denied", StringComparison.Ordinal)
            || text.Contains("authentication failed", StringComparison.Ordinal)
            || text.Contains("could not read username", StringComparison.Ordinal)
            || text.Contains("could not read password", StringComparison.Ordinal)
            || text.Contains("terminal prompts disabled", StringComparison.Ordinal)
            || text.Contains("403", StringComparison.Ordinal))
        {
            return $"认证失败或没有推送权限：检查 SSH key / 令牌作用域。{firstLine}";
        }

        return ClassifyRemoteError(error);
    }

    /// <summary>一次拉取的结果：成功与否、拉进来几个提交、给用户看的说明。</summary>
    public sealed record GitPullResult(bool Ok, int PulledCommits, string Message, bool ConflictKept = false, GitDeskRemoteDiagnosis? Diagnosis = null);

    /// <summary>合并中的状态：是否停在冲突里、冲突文件（路径 + 两字母状态码）、被合入的提交。</summary>
    public sealed record GitMergeState(bool InProgress, IReadOnlyList<GitConflictedFile> Conflicts, string MergeHeadShort)
    {
        public static GitMergeState None { get; } = new(false, [], string.Empty);
    }

    public sealed record GitConflictedFile(string Path, string Code);

    /// <summary>冲突文件的三方内容（base 在“两端都新增”时不存在，此时 BaseText 为空且 HasBase=false）。</summary>
    public sealed record GitConflictPreview(string Path, string Ours, string Base, string Theirs, bool HasBase, bool Truncated);

    /// <summary>工作区里带冲突标记的合并文件（未解决时才有），超过上限会截断。</summary>
    public sealed record GitConflictMerged(string Path, string Text, bool Truncated);

    /// <summary>一处冲突块：Start/Length 是标记区在原文里的位置，Ours/Theirs 是两边的正文（不含标记行）。</summary>
    public sealed record GitConflictBlock(int Index, int Start, int Length, string Ours, string Theirs);

    /// <summary>
    /// 解析合并标记：普通的 `&lt;&lt;&lt;&lt;&lt;&lt;&lt; … ======= … &gt;&gt;&gt;&gt;&gt;&gt;&gt;` 两段式，
    /// 以及 diff3 的三段式（多一段 `|||||||` 共同祖先）。标记不完整的块不算。
    /// </summary>
    public static IReadOnlyList<GitConflictBlock> ParseConflictBlocks(string? text)
    {
        var blocks = new List<GitConflictBlock>();
        if (string.IsNullOrEmpty(text))
        {
            return blocks;
        }

        // 逐行扫描并记住绝对偏移：标记行起点 + 每个区段正文的起止。
        var state = 0; // 0 无、1 我的、2 共同祖先、3 对方的
        var blockStart = 0;
        var oursStart = 0;
        var oursEnd = 0;
        var theirsStart = 0;
        var theirsEnd = 0;
        var pos = 0;
        while (pos <= text.Length)
        {
            var newline = text.IndexOf('\n', pos);
            var lineEnd = newline < 0 ? text.Length : newline;
            var next = newline < 0 ? text.Length + 1 : newline + 1;
            var line = text[pos..lineEnd].TrimEnd('\r');

            if (line.StartsWith("<<<<<<<", StringComparison.Ordinal))
            {
                state = 1;
                blockStart = pos;
                oursStart = next;
                oursEnd = oursStart;
                theirsStart = oursStart;
                theirsEnd = oursStart;
            }
            else if (state == 1 && line.StartsWith("|||||||", StringComparison.Ordinal))
            {
                oursEnd = pos;
                state = 2;
            }
            else if ((state == 1 || state == 2) && line == "=======")
            {
                if (state == 1)
                {
                    oursEnd = pos;
                }

                state = 3;
                theirsStart = next;
                theirsEnd = theirsStart;
            }
            else if (state == 3 && line.StartsWith(">>>>>>>", StringComparison.Ordinal))
            {
                theirsEnd = pos;
                blocks.Add(new GitConflictBlock(
                    blocks.Count + 1,
                    blockStart,
                    next - blockStart,
                    TrimBlockText(text[oursStart..oursEnd]),
                    TrimBlockText(text[theirsStart..theirsEnd])));
                state = 0;
            }

            if (newline < 0)
            {
                break;
            }

            pos = next;
        }

        return blocks;
    }

    private static string TrimBlockText(string text)
    {
        var trimmed = text.TrimEnd('\n');
        return trimmed.EndsWith('\r') ? trimmed[..^1] : trimmed;
    }

    /// <summary>读工作区里带冲突标记的合并文件，供“逐块选边”使用；不是冲突文件或还没写盘都直接拒绝。</summary>
    public GitConflictMerged ReadConflictMerged(string repositoryPath, string path)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var relative = ValidateRelativePath(path);
        var state = ReadMergeState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的合并。");
        }

        if (!state.Conflicts.Any(file => string.Equals(file.Path, relative, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"{relative} 不在冲突清单里，先刷新仓库。");
        }

        var rootFull = Path.GetFullPath(root);
        var target = Path.GetFullPath(Path.Combine(rootFull, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"拒绝读取仓库之外的路径：{relative}");
        }

        if (!File.Exists(target))
        {
            throw new InvalidOperationException($"{relative} 在工作区里不存在（可能是删除/改名冲突），只能整份取一侧。");
        }

        var text = File.ReadAllText(target);
        var truncated = text.Length > MaxDiffChars * 10;
        return new GitConflictMerged(relative, truncated ? text[..(MaxDiffChars * 10)] : text, truncated);
    }

    /// <summary>
    /// 拉取当前分支的上游：fetch + merge，从不 rebase。
    /// 工作区必须干净；冲突时 keepConflict=false 先列文件再 `merge --abort`（回到拉取前），
    /// true 则保留合并现场，交给冲突面板逐个解决。
    /// </summary>
    public GitPullResult Pull(string repositoryPath, bool keepConflict = false)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var status = ReadPushStatus(root);
        if (!status.HasUpstream)
        {
            throw new InvalidOperationException(
                $"当前分支 {status.Branch} 没有上游分支，先在命令行建立跟踪：git push -u <remote> {status.Branch}。");
        }

        if (status.Behind == 0)
        {
            return new GitPullResult(true, 0, "没有需要拉取的提交");
        }

        var dirty = Run(root, "status", "--porcelain", "--untracked-files=no").Output.Trim();
        if (dirty.Length > 0)
        {
            throw new InvalidOperationException("工作区还有未提交的改动，先提交或撤销再拉取。");
        }

        var fetch = RunNetwork(root, 120000, "fetch", status.RemoteName);
        if (fetch.ExitCode != 0)
        {
            var fetchError = RedactUrl(fetch.Error.Trim());
            if (fetchError.Length == 0)
            {
                fetchError = "git 没有返回错误详情";
            }

            var fetchDiagnosis = GitDeskRemoteDiagnoser.Classify(fetchError, fetch.ExitCode, fetch.ExitCode == -1);
            return new GitPullResult(false, 0, "拉取失败：" + fetchDiagnosis.Summary, false, fetchDiagnosis);
        }

        var merge = Run(root, "merge", "--no-edit", status.Upstream);
        if (merge.ExitCode == 0)
        {
            return new GitPullResult(
                true,
                status.Behind,
                status.Ahead == 0
                    ? $"已拉取 {status.Behind} 个提交（快进）"
                    : $"已拉取 {status.Behind} 个提交（已生成合并提交）");
        }

        var merging = Run(root, "rev-parse", "-q", "--verify", "MERGE_HEAD");
        if (merging.ExitCode == 0)
        {
            var conflicts = Run(root, "diff", "--name-only", "--diff-filter=U")
                .Output
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToList();
            var names = conflicts.Count == 0 ? "有文件冲突" : $"{conflicts.Count} 个文件（{string.Join("、", conflicts)}）";
            if (keepConflict)
            {
                return new GitPullResult(
                    false,
                    0,
                    $"拉取产生冲突：{names}，已保留合并现场；在冲突面板里逐个解决后再完成合并。",
                    true);
            }

            var abort = Run(root, "merge", "--abort");
            return abort.ExitCode == 0
                ? new GitPullResult(false, 0, $"拉取产生冲突：{names}，已回退合并（仓库回到拉取前）；冲突需在命令行解决。")
                : new GitPullResult(false, 0, $"拉取产生冲突：{names}，自动回退失败，请检查仓库状态（git status）。");
        }

        var error = RedactUrl(merge.Error.Trim());
        if (error.Length == 0)
        {
            error = RedactUrl(merge.Output.Trim());
        }

        if (error.Length == 0)
        {
            error = "git 没有返回错误详情";
        }

        return new GitPullResult(false, 0, "拉取失败：" + ClassifyPushError(error));
    }

    /// <summary>读合并现场：有 MERGE_HEAD 才算“合并中”，冲突文件取 `status --porcelain` 里带 U/AA/DD 的行。</summary>
    public GitMergeState ReadMergeState(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var merging = Run(root, "rev-parse", "-q", "--verify", "MERGE_HEAD");
        if (merging.ExitCode != 0)
        {
            return GitMergeState.None;
        }

        var mergeHead = Run(root, "rev-parse", "--short", "MERGE_HEAD");
        var conflicts = new List<GitConflictedFile>();
        var status = Run(root, "status", "--porcelain=v1", "--untracked-files=no");
        foreach (var raw in status.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length < 4)
            {
                continue;
            }

            var code = line[..2];
            if (!IsUnmergedCode(code))
            {
                continue;
            }

            var path = line[3..].Trim();
            var arrow = path.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0)
            {
                path = path[(arrow + 4)..];
            }

            if (path.Length > 0)
            {
                conflicts.Add(new GitConflictedFile(path, code));
            }
        }

        return new GitMergeState(true, conflicts, mergeHead.ExitCode == 0 ? mergeHead.Output.Trim() : string.Empty);
    }

    /// <summary>读冲突文件的三方内容：`git show :1/:2/:3:path`；没有 base（两端都新增）时 HasBase=false。</summary>
    public GitConflictPreview ReadConflictPreview(string repositoryPath, string path)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var relative = ValidateRelativePath(path);
        var state = ReadMergeState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的合并。");
        }

        if (!state.Conflicts.Any(file => string.Equals(file.Path, relative, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"{relative} 不在冲突清单里，先刷新仓库。");
        }

        var ours = ReadStage(root, relative, 2);
        var matchedBase = ReadStage(root, relative, 1);
        var theirs = ReadStage(root, relative, 3);
        var truncated = ours.Length > MaxDiffChars || matchedBase.Length > MaxDiffChars || theirs.Length > MaxDiffChars;
        return new GitConflictPreview(
            relative,
            Truncate(ours),
            Truncate(matchedBase),
            Truncate(theirs),
            matchedBase.Length > 0,
            truncated);
    }

    /// <summary>用一侧的内容解决整个文件：checkout --ours/--theirs 覆盖工作区，再 git add 标记已解决。</summary>
    public void ResolveConflictWithSide(string repositoryPath, string path, bool useOurs)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var relative = ValidateRelativePath(path);
        var state = ReadMergeState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的合并。");
        }

        if (!state.Conflicts.Any(file => string.Equals(file.Path, relative, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"{relative} 已经不在冲突清单里，先刷新仓库。");
        }

        var side = useOurs ? "ours" : "theirs";
        var checkout = Run(root, "checkout", $"--{side}", "--", relative);
        if (checkout.ExitCode != 0)
        {
            var reason = checkout.Error.Trim();
            throw new InvalidOperationException(
                reason.Length == 0 ? $"git checkout --{side} 失败。" : RedactUrl(reason));
        }

        var add = Run(root, "add", "--", relative);
        if (add.ExitCode != 0)
        {
            var reason = add.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "git add 失败。" : RedactUrl(reason));
        }

        var left = Run(root, "diff", "--name-only", "--diff-filter=U", "--", relative);
        if (left.ExitCode == 0 && left.Output.Trim().Length > 0)
        {
            throw new InvalidOperationException($"{relative} 仍然处于冲突状态，解决没有生效。");
        }
    }

    /// <summary>
    /// 用编辑后的整份内容解决冲突：写工作区文件（UTF-8 无 BOM）→ git add 标记已解决 → 复核 U 清单。
    /// 路径必须仍在仓库根之内，且确实在冲突清单里。
    /// </summary>
    public void ResolveConflictWithContent(string repositoryPath, string path, string content)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var relative = ValidateRelativePath(path);
        var state = ReadMergeState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的合并。");
        }

        if (!state.Conflicts.Any(file => string.Equals(file.Path, relative, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"{relative} 已经不在冲突清单里，先刷新仓库。");
        }

        var rootFull = Path.GetFullPath(root);
        var target = Path.GetFullPath(Path.Combine(rootFull, relative.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"拒绝写入仓库之外的路径：{relative}");
        }

        var parent = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        File.WriteAllText(target, content ?? string.Empty, new UTF8Encoding(false));
        var add = Run(root, "add", "--", relative);
        if (add.ExitCode != 0)
        {
            var reason = add.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "git add 失败。" : RedactUrl(reason));
        }

        var left = Run(root, "diff", "--name-only", "--diff-filter=U", "--", relative);
        if (left.ExitCode == 0 && left.Output.Trim().Length > 0)
        {
            throw new InvalidOperationException($"{relative} 仍然处于冲突状态，解决没有生效。");
        }
    }

    /// <summary>冲突全部解决后收尾：commit --no-edit 生成合并提交，返回短哈希。</summary>
    public string CompleteMerge(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var state = ReadMergeState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的合并。");
        }

        if (state.Conflicts.Count > 0)
        {
            throw new InvalidOperationException(
                $"还有 {state.Conflicts.Count} 个冲突文件没解决：{string.Join("、", state.Conflicts.Select(file => file.Path))}。");
        }

        var commit = Run(root, "commit", "--no-edit");
        if (commit.ExitCode != 0)
        {
            var reason = RedactUrl(commit.Error.Trim());
            if (reason.Length == 0)
            {
                reason = RedactUrl(commit.Output.Trim());
            }

            throw new InvalidOperationException(reason.Length == 0 ? "git commit 失败。" : reason);
        }

        var head = Run(root, "rev-parse", "--short", "HEAD");
        return head.ExitCode == 0 ? head.Output.Trim() : string.Empty;
    }

    /// <summary>放弃合并现场：`merge --abort`，仓库回到拉取前。</summary>
    public void AbortMerge(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var state = ReadMergeState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的合并。");
        }

        var abort = Run(root, "merge", "--abort");
        if (abort.ExitCode != 0)
        {
            var reason = abort.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "git merge --abort 失败。" : reason);
        }
    }

    private static bool IsUnmergedCode(string code)
        => code is "DD" or "AU" or "UD" or "UA" or "DU" or "AA" or "UU";

    private static string ReadStage(string root, string path, int stage)
    {
        var show = Run(root, "show", $":{stage}:{path}");
        return show.ExitCode == 0 ? show.Output : string.Empty;
    }

    private static string Truncate(string text)
        => text.Length <= MaxDiffChars ? text : text[..MaxDiffChars] + "\n…（内容过长，已截断）";

    /// <summary>把 URL 里的“用户:令牌@”整段抹掉，日志与界面只留 host 之后的路径。</summary>
    public static string RedactUrl(string text)
        => string.IsNullOrEmpty(text)
            ? string.Empty
            : Regex.Replace(text, @"://[^/@\s]+@", "://***@", RegexOptions.None, TimeSpan.FromSeconds(1));

    private static string ClassifyRemoteError(string error)
    {
        var firstLine = error.Split('\n')[0].Trim();
        var text = error.ToLowerInvariant();

        if (text.Contains("permission denied", StringComparison.Ordinal)
            || text.Contains("authentication failed", StringComparison.Ordinal)
            || text.Contains("could not read username", StringComparison.Ordinal)
            || text.Contains("could not read password", StringComparison.Ordinal)
            || text.Contains("terminal prompts disabled", StringComparison.Ordinal)
            || text.Contains("access denied", StringComparison.Ordinal))
        {
            return $"认证失败：检查 SSH key 或访问令牌（这里不会弹输入框）。{firstLine}";
        }

        if (text.Contains("host key verification failed", StringComparison.Ordinal)
            || text.Contains("remote host identification has changed", StringComparison.Ordinal)
            || text.Contains("no matching host key", StringComparison.Ordinal))
        {
            return $"主机指纹未确认：先在命令行执行一次 ssh -T 确认 host key。{firstLine}";
        }

        if (text.Contains("could not resolve host", StringComparison.Ordinal)
            || text.Contains("failed to connect", StringComparison.Ordinal)
            || text.Contains("connection timed out", StringComparison.Ordinal)
            || text.Contains("network is unreachable", StringComparison.Ordinal)
            || text.Contains("unable to access", StringComparison.Ordinal))
        {
            return $"网络不通：检查地址、代理或 VPN。{firstLine}";
        }

        if (text.Contains("repository not found", StringComparison.Ordinal)
            || text.Contains("does not appear to be a git repository", StringComparison.Ordinal)
            || text.Contains("not found", StringComparison.Ordinal)
            || text.Contains("no such file or directory", StringComparison.Ordinal))
        {
            return $"仓库不存在或当前账号无权限。{firstLine}";
        }

        return $"连接失败：{firstLine}";
    }

    /// <summary>网络类 git 调用：禁止终端交互，超时放宽到 20 秒（远端握手比本地命令慢）。</summary>
    private static GitResult RunNetwork(string workingDirectory, int timeoutMs, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GCM_INTERACTIVE"] = "never";

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 git 进程。");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"调用 git 失败，确认已安装 Git 并加入 PATH：{ex.Message}", ex);
        }

        using (process)
        {
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();

            if (!process.WaitForExit(timeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // 进程已退出，忽略。
                }

                return new GitResult(-1, output, $"远端操作超时（{timeoutMs / 1000} 秒），检查网络或代理。");
            }

            return new GitResult(process.ExitCode, output, error);
        }
    }

    /// <summary>
    /// 从远端克隆一份到父目录下：目标目录必须还不存在，避免把已有文件盖掉。
    /// 握手走 RunNetwork（禁终端交互 + 长超时），失败先抹掉 URL 里的凭据再按连接/权限/不存在分类。
    /// </summary>
    public string Clone(string parentDirectory, string url, string folderName, int timeoutMs = 180000)
    {
        var parent = (parentDirectory ?? string.Empty).Trim();
        if (parent.Length == 0)
        {
            throw new InvalidOperationException("先填克隆到哪个目录。");
        }

        if (!Directory.Exists(parent))
        {
            throw new InvalidOperationException($"父目录不存在：{parent}");
        }

        var source = (url ?? string.Empty).Trim();
        if (source.Length == 0)
        {
            throw new InvalidOperationException("先填仓库地址。");
        }

        var name = (folderName ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            name = SuggestFolderName(source);
        }

        if (!IsValidFolderName(name))
        {
            throw new InvalidOperationException($"目录名不合法：{name}");
        }

        var target = NormalizePath(Path.Combine(Path.GetFullPath(parent), name));
        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new InvalidOperationException($"目标已经存在，换个名字或先挪走：{target}");
        }

        var result = RunNetwork(parent, Math.Clamp(timeoutMs, 30000, 900000), "clone", "--progress", source, target);
        if (result.ExitCode != 0)
        {
            var raw = result.Error.Trim().Length > 0 ? result.Error : result.Output;
            throw new InvalidOperationException(ClassifyRemoteError(RedactUrl(raw)));
        }

        var inside = Run(target, "rev-parse", "--is-inside-work-tree");
        if (inside.ExitCode != 0 || inside.Output.Trim() != "true")
        {
            throw new InvalidOperationException($"克隆返回成功，但目标目录不像 Git 仓库：{target}");
        }

        return NormalizePath(target);
    }

    /// <summary>
    /// 在空目录上 `git init`：目录不存在就建一层（上一级必须存在），已经是仓库时直接拒绝。
    /// 只初始化，不写提交、不配远端、不动全局配置。
    /// </summary>
    public string Init(string directory)
    {
        var path = (directory ?? string.Empty).Trim();
        if (path.Length == 0)
        {
            throw new InvalidOperationException("先填新仓库放在哪个目录。");
        }

        var full = NormalizePath(Path.GetFullPath(path));
        if (Directory.Exists(full))
        {
            var probe = Run(full, "rev-parse", "--is-inside-work-tree");
            if (probe.ExitCode == 0 && probe.Output.Trim() == "true")
            {
                throw new InvalidOperationException($"这里已经是 Git 仓库，直接打开就行：{full}");
            }
        }
        else
        {
            var parent = Path.GetDirectoryName(full);
            if (parent is null || !Directory.Exists(parent))
            {
                throw new InvalidOperationException($"上一层目录不存在：{parent}");
            }

            Directory.CreateDirectory(full);
        }

        var result = Run(full, "init");
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Error.Trim());
        }

        var inside = Run(full, "rev-parse", "--is-inside-work-tree");
        if (inside.ExitCode != 0 || inside.Output.Trim() != "true")
        {
            throw new InvalidOperationException($"git init 返回成功，但目录仍不是仓库：{full}");
        }

        return full;
    }

    /// <summary>从仓库地址猜目录名：取最后一段，去掉 .git；猜不出合法名就用 repo。</summary>
    public static string SuggestFolderName(string url)
    {
        var text = (url ?? string.Empty).Trim().TrimEnd('/', '\\');
        var cut = text.LastIndexOfAny(['/', '\\', ':']);
        var tail = cut >= 0 ? text[(cut + 1)..] : text;
        if (tail.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            tail = tail[..^4];
        }

        return IsValidFolderName(tail) ? tail : "repo";
    }

    /// <summary>目录名只做保守校验：非空、不超过 64 字符、不含路径分隔符与 Windows 非法字符。</summary>
    public static bool IsValidFolderName(string name)
    {
        var text = (name ?? string.Empty).Trim();
        if (text.Length == 0 || text.Length > 64 || text is "." or "..")
        {
            return false;
        }

        return text.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && !text.Contains('/')
            && !text.Contains('\\');
    }

    /// <summary>
    /// 切分支：只在工作区/索引干净时放行，脏工作区一律拒绝——git 会把未提交改动带到新分支上，
    /// 用户看不出自己换了一条线。未跟踪文件不拦（git 自己会拒绝冲突的情况）。
    /// </summary>
    public void SwitchBranch(string repositoryPath, string branch)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var name = (branch ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new InvalidOperationException("先选一个分支。");
        }

        if (!ReadBranches(root).Contains(name, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"本地没有分支 {name}。");
        }

        var status = Run(root, "status", "--porcelain=v1", "--untracked-files=no");
        if (status.ExitCode != 0)
        {
            throw new InvalidOperationException(status.Error.Trim());
        }

        if (status.Output.Trim().Length > 0)
        {
            throw new InvalidOperationException("工作区还有未提交的改动，先提交或撤销再切分支。");
        }

        var current = Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
        if (string.Equals(current, name, StringComparison.Ordinal))
        {
            return;
        }

        var result = Run(root, "switch", name);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Error.Trim());
        }
    }

    /// <summary>工作区不干净时，新建分支前用户能选的三条路。</summary>
    public enum DirtyWorktreeAction
    {
        /// <summary>直接拒绝，让人先提交或撤销。</summary>
        Refuse,

        /// <summary>把改动带着一起切过去（git 不允许时由 git 自己报错）。</summary>
        Carry,

        /// <summary>先 stash，切完再 pop；pop 冲突就留在 stash 里。</summary>
        Stash
    }

    /// <summary>合并策略。</summary>
    public enum GitMergeStrategy
    {
        Default,
        FfOnly,
        NoFf,
        Squash
    }

    /// <summary>一次新建分支的结果。</summary>
    public sealed record GitBranchCreateResult(string Branch, bool Switched, bool Stashed, string Message);

    /// <summary>只读合并预演：能不能快进、涉及多少提交与文件、哪些文件会冲突。</summary>
    public sealed record GitMergePreview(
        bool CanFastForward,
        bool UpToDate,
        int CommitCount,
        IReadOnlyList<string> Files,
        IReadOnlyList<string> Conflicts,
        string Message);

    /// <summary>
    /// 新建分支：名字先交给 git 自己判（check-ref-format），重名直接拒。
    /// 要顺手切过去时，工作区不干净的三条路交给调用方选（拒绝 / 带着走 / 先 stash）。
    /// </summary>
    public void CreateBranch(string repositoryPath, string branch, bool switchToIt = true)
        => CreateBranch(repositoryPath, branch, null, switchToIt, DirtyWorktreeAction.Refuse, false);

    /// <summary>新建分支（带起点、脏工作区策略、是否设置 upstream）。</summary>
    public GitBranchCreateResult CreateBranch(
        string repositoryPath,
        string branch,
        string? startPoint,
        bool switchToIt,
        DirtyWorktreeAction dirtyAction,
        bool setUpstream)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var name = ValidateBranchName(root, branch);
        if (ReadBranches(root).Contains(name, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"已经有分支 {name} 了。");
        }

        var from = (startPoint ?? string.Empty).Trim();
        if (from.Length > 0 && !RefExists(root, from))
        {
            throw new InvalidOperationException($"找不到起点 {from}（要一个提交、标签或远程分支）。");
        }

        var dirty = HasWorktreeChanges(root);
        if (dirty && dirtyAction == DirtyWorktreeAction.Refuse)
        {
            throw new InvalidOperationException("工作区还有未提交的改动：可以选“带上改动”或“先暂存再切”，也可以先提交。");
        }

        var stashed = false;
        if (dirty && dirtyAction == DirtyWorktreeAction.Stash)
        {
            var stash = Run(root, "stash", "push", "--include-untracked", "-m", "GitDesk：切分支前自动暂存");
            if (stash.ExitCode != 0)
            {
                throw new InvalidOperationException(Truncate(stash.Error.Trim()));
            }

            stashed = true;
        }

        var result = switchToIt
            ? Run(root, BuildCreateSwitchArgs(root, name, from, setUpstream))
            : Run(root, from.Length > 0 ? ["branch", name, from] : ["branch", name]);
        if (result.ExitCode != 0)
        {
            if (stashed)
            {
                Run(root, "stash", "pop");
            }

            throw new InvalidOperationException(Truncate(result.Error.Trim()));
        }

        var restored = true;
        if (stashed)
        {
            var pop = Run(root, "stash", "pop");
            restored = pop.ExitCode == 0;
        }

        var where = from.Length > 0 ? $"（从 {from} 起）" : string.Empty;
        var message = switchToIt
            ? $"已新建并切到分支 {name}{where}"
            : $"已新建分支 {name}{where}，没有切过去";
        if (!restored)
        {
            message += "；改动还留在 stash 里，pop 有冲突需要处理";
        }

        return new GitBranchCreateResult(name, switchToIt, stashed, message);
    }

    /// <summary>切新建分支的参数：带起点的、要跟踪远程的，走 `switch -c A --track B`。</summary>
    private static string[] BuildCreateSwitchArgs(string root, string name, string from, bool setUpstream)
    {
        var args = new List<string> { "switch", "-c", name };
        if (from.Length == 0)
        {
            return [.. args];
        }

        if (setUpstream && from.Contains('/'))
        {
            args.Add("--track");
        }

        args.Add(from);
        return [.. args];
    }

    /// <summary>这个 ref 是不是真能解析成一个提交。</summary>
    private bool RefExists(string root, string reference)
        => Run(root, "rev-parse", "--verify", "--quiet", $"{reference}^{{commit}}").ExitCode == 0;

    /// <summary>工作区有没有未提交改动（不含未跟踪文件，与切分支的口径一致）。</summary>
    // includeUntracked：勾了"带上未跟踪文件"时，只有未跟踪文件也算有东西可存。
    // 不勾时不看未跟踪（切分支也走这里，未跟踪文件不该拦住切分支）。
    private bool HasWorktreeChanges(string root, bool includeUntracked = false)
    {
        var status = Run(root, "status", "--porcelain=v1", includeUntracked ? "--untracked-files=normal" : "--untracked-files=no");
        return status.ExitCode == 0 && status.Output.Trim().Length > 0;
    }

    /// <summary>
    /// 删分支：不允许删当前所在分支（人站在上面删等于把自己脚下抽走）。
    /// 默认只删已经合进 HEAD 的；未合并的要显式 force——保留"别顺手丢提交"这道闸。
    /// </summary>
    public void DeleteBranch(string repositoryPath, string branch, bool force = false)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var name = ValidateBranchName(root, branch);
        var current = Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
        if (string.Equals(current, name, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"当前就在 {name} 上，先切到别的分支再删。");
        }

        if (!ReadBranches(root).Contains(name, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"本地没有分支 {name}。");
        }

        if (!force && !IsBranchMerged(root, name))
        {
            throw new InvalidOperationException($"分支 {name} 上还有没合进当前分支的提交，直接删会把它们弄丢；确认不要了再用强制删除。");
        }

        var result = Run(root, "branch", force ? "-D" : "-d", name);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(result.Error.Trim());
        }
    }

    /// <summary>一次合并的结果。冲突时停在合并里，交给已有的冲突面板处理，不在这里 abort。</summary>
    public sealed record GitMergeResult(bool Ok, bool Conflicted, IReadOnlyList<string> ConflictedFiles, string Message);

    /// <summary>
    /// 变基前的体检：工作区干不干净、当前分支、目标、要重放几个提交、这个分支推没推过。
    /// 体检只读，不建备份 ref——备份在真正开始时才建，免得留下一堆用不上的 ref。
    /// </summary>
    public sealed record GitRebasePreflight(
        bool Clean,
        string Branch,
        string Target,
        string TargetShort,
        int CommitCount,
        bool Pushed,
        string Text);

    /// <summary>变基现场：停在第几步、共几步、哪些文件冲突、卡在哪个提交上、开始前的备份 ref。</summary>
    public sealed record GitRebaseState(
        bool InProgress,
        int Step,
        int Total,
        IReadOnlyList<string> ConflictedFiles,
        string CurrentCommit,
        string BackupRef)
    {
        public static GitRebaseState None { get; } = new(false, 0, 0, [], string.Empty, string.Empty);

        public bool HasConflict => ConflictedFiles.Count > 0;

        public string ProgressText => !InProgress
            ? "当前没有进行中的变基"
            : Total > 0
                ? $"变基中 · 第 {Step}/{Total} 步"
                : "变基中";
    }

    /// <summary>一次变基动作的结果。冲突时停在变基里，等用户继续 / 跳过 / 中止，不在这里擅自收尾。</summary>
    public sealed record GitRebaseResult(
        bool Ok,
        bool Conflicted,
        IReadOnlyList<string> ConflictedFiles,
        string BackupRef,
        string Message);

    public enum GitResetMode
    {
        Soft,
        Mixed,
        Hard,
    }

    /// <summary>Reset 预演：会丢几个提交、会动哪些文件、推没推过、备份点叫什么。</summary>
    public sealed record GitResetPreflight(
        string Target,
        string TargetShort,
        GitResetMode Mode,
        string CurrentShort,
        int CommitsLost,
        IReadOnlyList<string> LostCommits,
        IReadOnlyList<string> FilesTouched,
        bool Pushed,
        string BackupRef,
        string Text);

    /// <summary>一次 Reset 的结果；BackupRef 用来“回到重置前”。</summary>
    public sealed record GitResetResult(
        string Mode,
        string From,
        string To,
        string BackupRef,
        string Message);

    /// <summary>操作前自动打的一个本地备份点，只在 GitDesk 里看得见（refs/gitdesk/backup/…）。</summary>
    public sealed record GitBackupRef(
        string RefName,
        string ShortName,
        string ShortHash,
        string Subject,
        string CreatedText)
    {
        public string Display => $"{ShortName}  {ShortHash}  {Subject}";
    }

    /// <summary>
    /// 把某个本地分支合进当前分支：要求工作区干净，`--no-edit` 不做交互式编辑器。
    /// 出现冲突时保留合并现场（别 abort），因为冲突预览/选边/完成/放弃那套已经做好了。
    /// 其他失败（比如未跟踪文件会被覆盖）才回滚。
    /// </summary>
    public GitMergeResult MergeBranch(string repositoryPath, string branch)
        => MergeBranch(repositoryPath, branch, GitMergeStrategy.Default, null);

    /// <summary>
    /// 带策略的合并：`--ff-only` 只允许快进、`--no-ff` 强制生成合并提交、`--squash` 压成一个提交。
    /// 冲突一律停在合并里，交给冲突面板；只有非冲突失败才 `--abort` 回滚。
    /// </summary>
    public GitMergeResult MergeBranch(
        string repositoryPath,
        string branch,
        GitMergeStrategy strategy,
        string? message)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var name = ValidateBranchName(root, branch);
        var current = Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
        if (string.Equals(current, name, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"已经在 {name} 上，合并到自己没有意义。");
        }

        if (!ReadBranches(root).Contains(name, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"本地没有分支 {name}。");
        }

        EnsureCleanWorktree(root, "合并分支");

        var text = (message ?? string.Empty).Trim();
        var args = new List<string> { "merge" };
        switch (strategy)
        {
            case GitMergeStrategy.FfOnly:
                args.Add("--ff-only");
                break;
            case GitMergeStrategy.NoFf:
                args.Add("--no-ff");
                break;
            case GitMergeStrategy.Squash:
                args.Add("--squash");
                break;
            default:
                args.Add("--no-edit");
                break;
        }

        if (strategy == GitMergeStrategy.NoFf)
        {
            args.Add("-m");
            args.Add(text.Length > 0 ? text : $"Merge branch '{name}'");
        }

        args.Add(name);
        var result = Run(root, [.. args]);
        if (result.ExitCode == 0)
        {
            if (strategy == GitMergeStrategy.Squash)
            {
                var squashMessage = text.Length > 0 ? text : $"Squash merge {name}";
                var commit = Run(root, "commit", "-m", squashMessage);
                if (commit.ExitCode != 0)
                {
                    throw new InvalidOperationException(Truncate(commit.Error.Trim()));
                }

                return new GitMergeResult(true, false, [], $"已把 {name} 压成一个提交合进 {current}。");
            }

            return new GitMergeResult(true, false, [], $"已把 {name} 合进 {current}。");
        }

        var conflicted = ReadUnmergedFiles(root);
        if (conflicted.Count > 0)
        {
            return new GitMergeResult(
                false,
                true,
                conflicted,
                $"合并没有一次做完：{conflicted.Count} 个文件冲突，已停在合并里，去冲突面板处理。");
        }

        Run(root, "merge", "--abort");
        throw new InvalidOperationException(Truncate(result.Error.Trim()));
    }

    /// <summary>变基体检：只读。工作区不干净不抛异常，只是把话说明白，让界面先拦住人。</summary>
    public GitRebasePreflight ReadRebasePreflight(string repositoryPath, string target)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var spec = ResolveCommitSpec(root, target);
        var branch = Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
        if (branch.Length == 0)
        {
            branch = "HEAD";
        }

        // 变基会把未跟踪文件也撞掉（远端带同名文件时），所以这里连未跟踪一起算脏。
        var clean = !HasWorktreeChanges(root, includeUntracked: true);
        var countText = Run(root, "rev-list", "--count", $"{spec}..HEAD").Output.Trim();
        var commitCount = int.TryParse(countText, out var parsed) ? parsed : 0;
        var targetShort = Run(root, "rev-parse", "--short", spec).Output.Trim();
        var pushed = ReadPushedState(root);

        string text;
        if (!clean)
        {
            text = "工作区还有未提交的改动（含未跟踪文件），先提交或 stash 再变基。";
        }
        else if (commitCount == 0)
        {
            text = $"{branch} 上没有要重放到 {targetShort} 的提交，已经在它上面了。";
        }
        else
        {
            text = $"把 {branch} 上的 {commitCount} 个提交重放到 {targetShort} 上；开始前会先打一个备份点。";
            if (pushed)
            {
                text += "这个分支推送过，变基之后远端就得强推。";
            }
        }

        return new GitRebasePreflight(clean, branch, spec, targetShort, commitCount, pushed, text);
    }

    /// <summary>
    /// 变基：先体检（脏工作区、没有要重放的提交都不让开始），再打备份 ref，
    /// 最后 `git rebase <target>`。冲突就停在变基里，由继续 / 跳过 / 中止接手。
    /// </summary>
    public GitRebaseResult StartRebase(string repositoryPath, string target)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var state = ReadRebaseState(root);
        if (state.InProgress)
        {
            throw new InvalidOperationException("已经有一次变基没做完，先继续或中止它。");
        }

        var preflight = ReadRebasePreflight(root, target);
        if (!preflight.Clean)
        {
            throw new InvalidOperationException("工作区还有未提交的改动，先提交或 stash 再变基。");
        }

        if (preflight.CommitCount == 0)
        {
            throw new InvalidOperationException($"{preflight.Branch} 上没有要重放到 {preflight.TargetShort} 的提交。");
        }

        var backup = CreateBackupRef(root, "rebase");
        if (backup.Length > 0)
        {
            WriteRebaseBackupMarker(root, backup);
        }

        var result = Run(root, "rebase", preflight.Target);
        return BuildRebaseResult(
            root,
            result,
            backup,
            preflight.Branch,
            preflight.TargetShort,
            preflight.CommitCount,
            preflight.Pushed);
    }

    /// <summary>读变基现场：先看 rebase-merge（新式），再看 rebase-apply（`--apply` / am 走的那条）。</summary>
    public GitRebaseState ReadRebaseState(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var mergeDir = ResolveGitPath(root, "rebase-merge");
        var applyDir = ResolveGitPath(root, "rebase-apply");
        var dir = string.Empty;
        var step = 0;
        var total = 0;
        if (mergeDir.Length > 0 && Directory.Exists(mergeDir))
        {
            dir = mergeDir;
            step = ReadIntFile(Path.Combine(dir, "msgnum"));
            total = ReadIntFile(Path.Combine(dir, "end"));
        }
        else if (applyDir.Length > 0 && Directory.Exists(applyDir))
        {
            dir = applyDir;
            step = ReadIntFile(Path.Combine(dir, "next"));
            total = ReadIntFile(Path.Combine(dir, "last"));
        }

        if (dir.Length == 0)
        {
            return GitRebaseState.None;
        }

        var conflicts = ReadUnmergedFiles(root);
        var current = string.Empty;
        var rebaseHead = Run(root, "rev-parse", "-q", "--verify", "REBASE_HEAD");
        if (rebaseHead.ExitCode == 0)
        {
            var sha = rebaseHead.Output.Trim();
            var log = Run(root, "log", "-1", "--pretty=%h %s", sha);
            current = log.ExitCode == 0 ? log.Output.Trim() : sha[..Math.Min(7, sha.Length)];
        }

        return new GitRebaseState(true, step, total, conflicts, current, ReadRebaseBackupMarker(root));
    }

    /// <summary>继续变基：冲突没处理完就拦住，别让 git 把半成品提交进去。</summary>
    public GitRebaseResult ContinueRebase(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var state = ReadRebaseState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的变基。");
        }

        if (state.HasConflict)
        {
            throw new InvalidOperationException($"还有 {state.ConflictedFiles.Count} 个冲突文件没解决，先把冲突处理完再继续。");
        }

        var branch = Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
        var result = Run(root, "rebase", "--continue");
        return BuildRebaseResult(root, result, state.BackupRef, branch, string.Empty, 0, false);
    }

    /// <summary>跳过当前这个提交继续重放；后面还可能再冲突，所以照样返回现场。</summary>
    public GitRebaseResult SkipRebaseCommit(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var state = ReadRebaseState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的变基。");
        }

        var branch = Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
        var result = Run(root, "rebase", "--skip");
        return BuildRebaseResult(root, result, state.BackupRef, branch, string.Empty, 0, false);
    }

    /// <summary>中止变基：git 自己会把分支和 HEAD 还原到开始前，备份 ref 留着当第二道保险。</summary>
    public GitRebaseResult AbortRebase(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var state = ReadRebaseState(root);
        if (!state.InProgress)
        {
            throw new InvalidOperationException("当前没有进行中的变基。");
        }

        var result = Run(root, "rebase", "--abort");
        if (result.ExitCode != 0)
        {
            var reason = result.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "git rebase --abort 失败。" : RedactUrl(reason));
        }

        var branch = Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
        var message = $"已中止变基，{branch} 回到变基前的状态。";
        if (state.BackupRef.Length > 0)
        {
            message += $"备份点 {ShortenRef(state.BackupRef)} 还在，确认不要了可以删。";
        }

        return new GitRebaseResult(true, false, [], state.BackupRef, message);
    }

    /// <summary>Reset 预演：只读算账——丢几个提交、动哪些文件、推没推过，一个字都不改。</summary>
    public GitResetPreflight ReadResetPreflight(string repositoryPath, string target, GitResetMode mode)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var spec = ResolveCommitSpec(root, target);
        var targetShort = Run(root, "rev-parse", "--short", spec).Output.Trim();
        var currentShort = Run(root, "rev-parse", "--short", "HEAD").Output.Trim();
        var onHistory = Run(root, "merge-base", "--is-ancestor", spec, "HEAD").ExitCode == 0;
        var lostText = Run(root, "rev-list", "--count", $"{spec}..HEAD").Output.Trim();
        var lost = int.TryParse(lostText, out var parsed) ? parsed : 0;
        var lostList = SplitLines(Run(root, "log", "--format=%h %s", "-n", "20", $"{spec}..HEAD").Output);
        var files = SplitLines(Run(root, "diff", "--name-only", spec, "HEAD").Output);
        var pushed = ReadPushedState(root);
        var backup = $"refs/gitdesk/backup/reset-{ModeName(mode).ToLowerInvariant()}-<时间>";

        string text;
        if (!onHistory)
        {
            text = $"目标不在当前分支的历史上：重置会丢掉从分叉点之后的所有提交（共 {lost} 个），只能靠备份点找回。";
        }
        else if (lost == 0)
        {
            text = "当前分支已经在目标上，没有提交会被丢掉。";
        }
        else
        {
            text = mode switch
            {
                GitResetMode.Soft => $"回退 {lost} 个提交，改动全部留在暂存区（工作区文件不动）。",
                GitResetMode.Mixed => $"回退 {lost} 个提交，改动留在工作区但不再暂存。",
                _ => $"回退 {lost} 个提交，暂存区和工作区都会被盖成目标的模样——这 {files.Count} 个文件的当前改动会丢。",
            };
        }

        if (pushed && lost > 0)
        {
            text += "这些提交推送过，远端已经能看到，重置后要强推才能对上。";
        }

        return new GitResetPreflight(
            spec,
            targetShort,
            mode,
            currentShort,
            lost,
            lostList,
            files,
            pushed,
            backup,
            text);
    }

    /// <summary>执行 Reset：一律先打备份 ref（hard 是必须，soft/mixed 也顺手留着），失败不动任何东西。</summary>
    public GitResetResult ResetToCommit(string repositoryPath, string target, GitResetMode mode)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var spec = ResolveCommitSpec(root, target);
        var preflight = ReadResetPreflight(root, spec, mode);
        var backup = CreateBackupRef(root, $"reset-{ModeName(mode).ToLowerInvariant()}");
        if (backup.Length == 0)
        {
            throw new InvalidOperationException("仓库还没有提交，没有可以重置的对象。");
        }

        var flag = mode switch
        {
            GitResetMode.Soft => "--soft",
            GitResetMode.Mixed => "--mixed",
            _ => "--hard",
        };

        var result = Run(root, "reset", flag, spec);
        if (result.ExitCode != 0)
        {
            var reason = result.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? $"git reset {flag} 失败。" : RedactUrl(reason));
        }

        var message = mode switch
        {
            GitResetMode.Soft => $"已软重置到 {preflight.TargetShort}：{preflight.CommitsLost} 个提交的改动都还在暂存区。",
            GitResetMode.Mixed => $"已混合重置到 {preflight.TargetShort}：{preflight.CommitsLost} 个提交的改动留在工作区，不再暂存。",
            _ => $"已硬重置到 {preflight.TargetShort}：{preflight.CommitsLost} 个提交、{preflight.FilesTouched.Count} 个文件的改动被覆盖。",
        };
        message += $"回到重置前用 {ShortenRef(backup)}。";

        return new GitResetResult(ModeName(mode), preflight.CurrentShort, preflight.TargetShort, backup, message);
    }

    /// <summary>“回到重置前”：硬回到 GitDesk 自己打的备份点，索引和工作区一起还原。</summary>
    public GitResetResult ResetBackToBackup(string repositoryPath, string backupRef)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var name = (backupRef ?? string.Empty).Trim();
        if (!name.StartsWith("refs/gitdesk/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("只能回到 GitDesk 自己打的备份点。");
        }

        if (Run(root, "rev-parse", "-q", "--verify", name).ExitCode != 0)
        {
            throw new InvalidOperationException($"备份点 {name} 不在了，可能已经被清理。");
        }

        var from = Run(root, "rev-parse", "--short", "HEAD").Output.Trim();
        var to = Run(root, "rev-parse", "--short", name).Output.Trim();
        var result = Run(root, "reset", "--hard", name);
        if (result.ExitCode != 0)
        {
            var reason = result.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "回到备份点失败。" : RedactUrl(reason));
        }

        return new GitResetResult(
            "Hard",
            from,
            to,
            name,
            $"已回到重置前：{from} → {to}，暂存区和工作区都按备份点还原。");
    }

    /// <summary>列出手动打过的备份点（新的在前），给“回到重置前”挑用。</summary>
    public IReadOnlyList<GitBackupRef> ReadBackupRefs(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var result = Run(
            root,
            "for-each-ref",
            "--sort=-creatordate",
            "--count=20",
            "--format=%(refname)\u001f%(refname:short)\u001f%(objectname:short)\u001f%(subject)\u001f%(creatordate:format:%m-%d %H:%M)",
            "refs/gitdesk/backup");
        if (result.ExitCode != 0)
        {
            return [];
        }

        var list = new List<GitBackupRef>();
        foreach (var line in result.Output.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            if (text.Trim().Length == 0)
            {
                continue;
            }

            var parts = text.Split('\u001f');
            if (parts.Length < 5)
            {
                continue;
            }

            list.Add(new GitBackupRef(parts[0], parts[1], parts[2], parts[3], parts[4]));
        }

        return list;
    }

    /// <summary>
    /// MAINT-01：把“版本 / Git 版本与路径 / 仓库状态摘要 / 最近操作 / 日志”五段拼成可勾选的诊断内容。
    /// 只读，不跑 gc、不修改任何 ref；仓库打不开时只有版本与 Git 两段，其余段给出原因而不是抛异常。
    /// </summary>
    public IReadOnlyList<DiagnosticSection> BuildDiagnosticSections(string? repositoryPath, GitDeskLogger logger)
    {
        var sections = new List<DiagnosticSection>();

        var version = string.Join(
            Environment.NewLine,
            [
                $"GitDesk 版本：{typeof(LocalGitService).Assembly.GetName().Version}",
                $"运行时：{Environment.Version}",
                $"操作系统：{Environment.OSVersion}（{(Environment.Is64BitProcess ? "x64" : "x86")}）",
                $"机器名：{Environment.MachineName}",
                $"当前目录：{Environment.CurrentDirectory}"
            ]);
        sections.Add(new DiagnosticSection("version", "版本信息", "应用与运行时版本、操作系统", version));

        var gitVersion = Run(Environment.CurrentDirectory, "--version");
        var gitPath = Run(Environment.CurrentDirectory, "--exec-path");
        var gitText = string.Join(
            Environment.NewLine,
            [
                $"git --version：{(gitVersion.ExitCode == 0 ? gitVersion.Output.Trim() : $"失败（{Truncate(gitVersion.Error)}）")}",
                $"git --exec-path：{(gitPath.ExitCode == 0 ? gitPath.Output.Trim() : $"失败（{Truncate(gitPath.Error)}）")}",
                $"PATH 中能找到 git：{(gitVersion.ExitCode == 0 ? "是" : "否")}"
            ]);
        sections.Add(new DiagnosticSection("git", "Git 版本与路径", "实际生效的 git 版本与安装路径", gitText));

        var repoText = BuildRepositorySummary(repositoryPath);
        sections.Add(new DiagnosticSection("repository", "仓库状态摘要", "当前分支、HEAD、改动与未跟踪数量", repoText));

        var recentLines = logger.Tail(GitDeskLogLevel.Info, 30);
        var recentText = recentLines.Count == 0
            ? "（本次启动还没有记录到操作）"
            : string.Join(Environment.NewLine, recentLines);
        sections.Add(new DiagnosticSection("recent", "最近操作", "最近 30 条信息级操作记录", recentText));

        var logLines = logger.Tail(500);
        var logText = logLines.Count == 0
            ? "（还没有日志）"
            : string.Join(Environment.NewLine, logLines);
        sections.Add(new DiagnosticSection("log", "脱敏后的日志", $"最多 500 行；日志文件 {GitDeskRedactor.Redact(logger.LogPath)}", logText));

        return sections;
    }

    private static string BuildRepositorySummary(string? repositoryPath)
    {
        var root = (repositoryPath ?? string.Empty).Trim();
        if (root.Length == 0 || !Directory.Exists(root))
        {
            return "（还没有打开仓库）";
        }

        if (!Directory.Exists(Path.Combine(root, ".git")) && !File.Exists(Path.Combine(root, ".git")))
        {
            return $"不是 Git 仓库：{root}";
        }

        var branch = Run(root, "rev-parse", "--abbrev-ref", "HEAD");
        var head = Run(root, "log", "-1", "--date=iso", "--pretty=format:%h%x1f%ad%x1f%s");
        var status = Run(root, "status", "--porcelain=v1", "--untracked-files=all");
        var changed = 0;
        var untracked = 0;
        foreach (var line in status.Output.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            if (text.Trim().Length == 0)
            {
                continue;
            }

            if (text.StartsWith("??", StringComparison.Ordinal))
            {
                untracked++;
            }
            else
            {
                changed++;
            }
        }

        var backupCount = Run(root, "for-each-ref", "--count=50", "refs/gitdesk/backup").Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;

        return string.Join(
            Environment.NewLine,
            [
                $"仓库路径：{root}",
                $"当前分支：{(branch.ExitCode == 0 ? branch.Output.Trim() : "(未知)")}",
                $"HEAD：{(head.ExitCode == 0 ? head.Output.Trim().Replace('\u001f', ' ') : "(还没有提交)")}",
                $"已跟踪改动：{changed} 个文件",
                $"未跟踪文件：{untracked} 个",
                $"GitDesk 备份点：{backupCount} 个"
            ]);
    }

    /// <summary>给 HEAD 打一个只在本地的备份 ref；还没有提交时返回空串（没东西可备份）。</summary>
    public string CreateBackupRef(string repositoryPath, string label)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        if (Run(root, "rev-parse", "-q", "--verify", "HEAD").ExitCode != 0)
        {
            return string.Empty;
        }

        var safe = new string((label ?? "backup").Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        if (safe.Length == 0)
        {
            safe = "backup";
        }

        var name = $"refs/gitdesk/backup/{safe}-{DateTime.Now:yyyyMMdd-HHmmss}";
        var created = Run(root, "update-ref", name, "HEAD");
        if (created.ExitCode != 0)
        {
            throw new InvalidOperationException(Truncate(created.Error.Trim()));
        }

        return name;
    }

    private GitRebaseResult BuildRebaseResult(
        string root,
        GitResult result,
        string backup,
        string branch,
        string targetShort,
        int commitCount,
        bool pushed)
    {
        var state = ReadRebaseState(root);
        if (result.ExitCode == 0 && !state.InProgress)
        {
            var name = branch.Length > 0 ? branch : Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
            var message = commitCount > 0 && targetShort.Length > 0
                ? $"{name} 已经变基到 {targetShort}：{commitCount} 个提交重放完成。"
                : $"{name} 的变基已经完成。";
            if (backup.Length > 0)
            {
                message += $"开始前的状态备份在 {ShortenRef(backup)}。";
            }

            if (pushed)
            {
                message += "这个分支推送过，要更新远端得用强推。";
            }

            return new GitRebaseResult(true, false, [], backup, message);
        }

        if (state.InProgress)
        {
            var message = state.HasConflict
                ? $"变基停在 {state.ConflictedFiles.Count} 个冲突文件上，解决后可以继续、跳过这个提交或中止。"
                : "变基没有做完，可以选择继续或中止。";
            if (state.CurrentCommit.Length > 0)
            {
                message += $"卡住的提交：{state.CurrentCommit}。";
            }

            if (state.HasConflict)
            {
                var head = string.Join("、", state.ConflictedFiles.Take(5));
                message += $"（{head}{(state.ConflictedFiles.Count > 5 ? " 等" : string.Empty)}）";
            }

            return new GitRebaseResult(false, state.HasConflict, state.ConflictedFiles, backup, message);
        }

        // 既没成功也没进变基：一般是目标非法或工作区又脏了，git 自己已经退回去，把原文给出去。
        var error = result.Error.Trim();
        throw new InvalidOperationException(error.Length == 0 ? "git rebase 失败。" : RedactUrl(error));
    }

    /// <summary>目标可以是分支名、标签、提交号或相对写法（HEAD~3），能解析成提交就认。</summary>
    private static string ResolveCommitSpec(string root, string target)
    {
        var text = (target ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            throw new InvalidOperationException("先填一个目标分支或提交。");
        }

        if (text.StartsWith('-'))
        {
            throw new InvalidOperationException($"目标不能以减号开头：{text}");
        }

        var verify = Run(root, "rev-parse", "--verify", "--quiet", $"{text}^{{commit}}");
        if (verify.ExitCode != 0)
        {
            throw new InvalidOperationException($"找不到 {text} 这个分支或提交。");
        }

        return text;
    }

    /// <summary>当前分支推没推过：有 upstream，且 HEAD 已经被 upstream 包含。</summary>
    private static bool ReadPushedState(string root)
    {
        var upstream = Run(root, "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}");
        if (upstream.ExitCode != 0 || upstream.Output.Trim().Length == 0)
        {
            return false;
        }

        return Run(root, "merge-base", "--is-ancestor", "HEAD", "@{u}").ExitCode == 0;
    }

    private static string ResolveGitPath(string root, string name)
    {
        var path = Run(root, "rev-parse", "--git-path", name).Output.Trim();
        if (path.Length == 0)
        {
            return string.Empty;
        }

        return Path.IsPathRooted(path) ? path : Path.Combine(root, path);
    }

    private static int ReadIntFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return 0;
            }

            return int.TryParse(File.ReadAllText(path).Trim(), out var value) ? value : 0;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
    }

    private static void WriteRebaseBackupMarker(string root, string backupRef)
    {
        try
        {
            var path = ResolveGitPath(root, "gitdesk-rebase-backup");
            if (path.Length == 0)
            {
                return;
            }

            File.WriteAllText(path, backupRef, new UTF8Encoding(false));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string ReadRebaseBackupMarker(string root)
    {
        try
        {
            var path = ResolveGitPath(root, "gitdesk-rebase-backup");
            return path.Length > 0 && File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;
        }
        catch (IOException)
        {
            return string.Empty;
        }
        catch (UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static string ShortenRef(string refName)
    {
        var name = (refName ?? string.Empty).Trim();
        const string prefix = "refs/gitdesk/backup/";
        return name.StartsWith(prefix, StringComparison.Ordinal) ? name[prefix.Length..] : name;
    }

    private static string ModeName(GitResetMode mode) => mode switch
    {
        GitResetMode.Soft => "Soft",
        GitResetMode.Mixed => "Mixed",
        _ => "Hard",
    };

    /// <summary>
    /// 只读合并预演：不动工作区、不动索引。能快进与否看 `merge-base --is-ancestor`，
    /// 冲突清单用 `merge-tree --write-tree --name-only`（老版本 git 不支持时按"未知"处理，不拦人）。
    /// </summary>
    public GitMergePreview PreviewMerge(string repositoryPath, string branch)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var name = ValidateBranchName(root, branch);
        var current = Run(root, "rev-parse", "--abbrev-ref", "HEAD").Output.Trim();
        if (string.Equals(current, name, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"已经在 {name} 上，合并到自己没有意义。");
        }

        if (!ReadBranches(root).Contains(name, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"本地没有分支 {name}。");
        }

        var canFastForward = Run(root, "merge-base", "--is-ancestor", "HEAD", name).ExitCode == 0;
        var countText = Run(root, "rev-list", "--count", $"HEAD..{name}").Output.Trim();
        var commitCount = int.TryParse(countText, out var parsed) ? parsed : 0;
        var files = SplitLines(Run(root, "diff", "--name-only", $"HEAD...{name}").Output);
        var conflicts = ReadMergeTreeConflicts(root, name);

        var upToDate = commitCount == 0
            && Run(root, "merge-base", "--is-ancestor", name, "HEAD").ExitCode == 0;
        if (upToDate)
        {
            return new GitMergePreview(
                true,
                true,
                commitCount,
                files,
                conflicts,
                "已经是最新的：这个分支没有要合进来的提交");
        }

        var head = canFastForward ? "可以快进" : "要生成合并提交";
        var conflictPart = conflicts.Count > 0 ? $"，其中 {conflicts.Count} 个文件会冲突" : "，没有冲突";
        return new GitMergePreview(
            canFastForward,
            false,
            commitCount,
            files,
            conflicts,
            $"{head}：{commitCount} 个提交、{files.Count} 个文件{conflictPart}");
    }

    /// <summary>用 merge-tree 在对象库里算一次合并，拿到会冲突的文件名；不碰工作区。</summary>
    private IReadOnlyList<string> ReadMergeTreeConflicts(string root, string name)
    {
        var result = Run(root, "merge-tree", "--write-tree", "--name-only", "HEAD", name);
        if (result.ExitCode != 1)
        {
            return [];
        }

        var lines = SplitLines(result.Output);
        if (lines.Count == 0)
        {
            return [];
        }

        // 首行是合并出来的 tree oid，后面是冲突文件与说明行；只取像路径的行。
        return [.. lines.Skip(1).Where(line => !line.Contains(' ') && line.Length > 0).Distinct(StringComparer.Ordinal)];
    }

    private static List<string> SplitLines(string text)
    {
        var list = new List<string>();
        foreach (var line in (text ?? string.Empty).Split('\n'))
        {
            var value = line.Trim();
            if (value.Length > 0)
            {
                list.Add(value);
            }
        }

        return list;
    }

    /// <summary>分支名合法性：非空、不太长、不以减号开头，剩下交给 git 判。</summary>
    private string ValidateBranchName(string root, string branch)
    {
        var name = (branch ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            throw new InvalidOperationException("先给分支起个名字。");
        }

        if (name.Length > 100)
        {
            throw new InvalidOperationException("分支名太长了（超过 100 个字符）。");
        }

        if (name.StartsWith('-'))
        {
            throw new InvalidOperationException("分支名不能以减号开头。");
        }

        var check = Run(root, "check-ref-format", "--branch", name);
        if (check.ExitCode != 0)
        {
            throw new InvalidOperationException($"git 不接受这个名字：{name}");
        }

        return name;
    }

    /// <summary>工作区是否干净（不看未跟踪文件，git 自己会拦冲突的情况）。</summary>
    private void EnsureCleanWorktree(string root, string action)
    {
        var status = Run(root, "status", "--porcelain=v1", "--untracked-files=no");
        if (status.ExitCode != 0)
        {
            throw new InvalidOperationException(status.Error.Trim());
        }

        if (status.Output.Trim().Length > 0)
        {
            throw new InvalidOperationException($"工作区还有未提交的改动，先提交或撤销再{action}。");
        }
    }

    /// <summary>某分支是否已经合进 HEAD。</summary>
    private bool IsBranchMerged(string root, string name)
    {
        var merged = Run(root, "branch", "--merged", "HEAD", "--format=%(refname:short)");
        if (merged.ExitCode != 0)
        {
            return false;
        }

        foreach (var line in merged.Output.Split('\n'))
        {
            if (string.Equals(line.Trim(), name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>合并/变基留下的冲突文件清单（读索引里的未合并项）。</summary>
    private IReadOnlyList<string> ReadUnmergedFiles(string root)
    {
        var result = Run(root, "diff", "--name-only", "--diff-filter=U");
        if (result.ExitCode != 0)
        {
            return [];
        }

        var files = new List<string>();
        foreach (var line in result.Output.Split('\n'))
        {
            var text = line.Trim();
            if (text.Length > 0)
            {
                files.Add(text);
            }
        }

        return files;
    }

    /// <summary>
    /// 只把某一处改动段（hunk）放进索引：从 `git diff` 原文里抠出该段，连同文件头拼成补丁，
    /// 用 `git apply --cached -` 只写索引。工作区内容不变，可再用“取消暂存”整文件撤回。
    /// </summary>
    public void StageHunk(string repositoryPath, string relativePath, int hunkIndex)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var path = ValidateRelativePath(relativePath);

        var diff = Run(root, "diff", "--no-color", "--unified=3", "--", path);
        if (diff.ExitCode != 0)
        {
            throw new InvalidOperationException($"读取改动失败：{diff.Error.Trim()}");
        }

        var patch = BuildSingleHunkPatch(diff.Output.Replace("\r\n", "\n"), hunkIndex);
        if (patch.Length == 0)
        {
            throw new InvalidOperationException("找不到这一段改动，先刷新仓库再试。");
        }

        var apply = RunWithInput(root, patch, "apply", "--cached", "--whitespace=nowarn", "-");
        if (apply.ExitCode != 0)
        {
            var reason = apply.Error.Trim();
            throw new InvalidOperationException(reason.Length > 0 ? $"暂存这一段失败：{reason}" : "暂存这一段失败。");
        }
    }

    /// <summary>
    /// 只把索引里某一处改动段撤回工作区一侧：从 `git diff --cached` 原文抠该段，
    /// 用 `git apply --cached --reverse -` 反向写索引。工作区文件不动。
    /// </summary>
    public void UnstageHunk(string repositoryPath, string relativePath, int hunkIndex)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var path = ValidateRelativePath(relativePath);

        var diff = Run(root, "diff", "--no-color", "--cached", "--unified=3", "--", path);
        if (diff.ExitCode != 0)
        {
            throw new InvalidOperationException($"读取已暂存改动失败：{diff.Error.Trim()}");
        }

        var patch = BuildSingleHunkPatch(diff.Output.Replace("\r\n", "\n"), hunkIndex);
        if (patch.Length == 0)
        {
            throw new InvalidOperationException("找不到这一段改动，先刷新仓库再试。");
        }

        var apply = RunWithInput(root, patch, "apply", "--cached", "--reverse", "--whitespace=nowarn", "-");
        if (apply.ExitCode != 0)
        {
            var reason = apply.Error.Trim();
            throw new InvalidOperationException(reason.Length > 0 ? $"取消暂存这一段失败：{reason}" : "取消暂存这一段失败。");
        }
    }

    /// <summary>
    /// 按“行”暂存/撤回：只把选中的新增行、删除行写进（或撤出）索引，工作区文件不变。
    /// 用 `git diff --unified=0` 取行号最小的原文，逐行重算 hunk 头，
    /// 再以 `git apply --cached --unidiff-zero` 一次整补丁应用——整补丁原子，中途不会只落一半。
    /// </summary>
    public void ApplyLines(string repositoryPath, string relativePath, IReadOnlyList<GitDiffSelection> selection, bool reverse)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var path = ValidateRelativePath(relativePath);

        var diff = reverse
            ? Run(root, "diff", "--no-color", "--cached", "--unified=0", "--", path)
            : Run(root, "diff", "--no-color", "--unified=0", "--", path);
        if (diff.ExitCode != 0)
        {
            throw new InvalidOperationException($"读取改动失败：{diff.Error.Trim()}");
        }

        var patch = BuildLinePatch(diff.Output.Replace("\r\n", "\n"), selection);
        if (patch.Length == 0)
        {
            throw new InvalidOperationException("没有可应用的选中行，先刷新仓库再试。");
        }

        var arguments = reverse
            ? new[] { "apply", "--cached", "--reverse", "--unidiff-zero", "--whitespace=nowarn", "-" }
            : ["apply", "--cached", "--unidiff-zero", "--whitespace=nowarn", "-"];
        var apply = RunWithInput(root, patch, arguments);
        if (apply.ExitCode != 0)
        {
            var reason = apply.Error.Trim();
            throw new InvalidOperationException(reason.Length > 0 ? $"按行应用失败：{reason}" : "按行应用失败。");
        }
    }

    /// <summary>
    /// 把选中的变化行重建成一份 -U0 补丁：文件头原样保留，正文里只留被选中的行，
    /// 每段连续的选中行自成一段 hunk，行号按已应用段数累积的偏移量重算。
    /// </summary>
    private static string BuildLinePatch(string diff, IReadOnlyList<GitDiffSelection> selection)
    {
        if (selection.Count == 0 || diff.Length == 0)
        {
            return string.Empty;
        }

        var wanted = new HashSet<(bool Removed, int Number)>(selection.Select(s => (s.Removed, s.Number)));
        var lines = diff.TrimEnd('\n').Split('\n');
        var header = new List<string>();
        var cursor = 0;
        while (cursor < lines.Length && !lines[cursor].StartsWith("@@", StringComparison.Ordinal))
        {
            header.Add(lines[cursor]);
            cursor++;
        }

        if (header.Count == 0)
        {
            return string.Empty;
        }

        var patch = new List<string>();
        var matched = 0;
        while (cursor < lines.Length)
        {
            if (!TryParseHunkRange(lines[cursor], out var oldStart, out var oldCount, out var newStart))
            {
                return string.Empty;
            }

            cursor++;
            var body = new List<string>();
            while (cursor < lines.Length && !lines[cursor].StartsWith("@@", StringComparison.Ordinal))
            {
                body.Add(lines[cursor]);
                cursor++;
            }

            var delta = newStart - oldStart;
            var oldLine = oldStart;
            var newLine = newStart;
            // -U0 把每处改动切成独立 hunk：删除在前、新增在后。只选中新增行时，
            // 插入点要落在这一组删除之前，所以取 hunk 的旧起点前一行为锚，而不是“最后一条被删的行”。
            var insertAnchor = oldCount == 0 ? oldStart : oldStart - 1;
            var run = new List<string>();
            var runRemoved = 0;
            var runAdded = 0;
            var runAnchor = 0;
            var runStarted = false;

            void Flush()
            {
                if (run.Count == 0)
                {
                    return;
                }

                var oldPart = runRemoved > 0 ? $"-{runAnchor},{runRemoved}" : $"-{runAnchor},0";
                patch.Add($"@@ {oldPart} +{runAnchor + delta},{runAdded} @@");
                patch.AddRange(run);
                delta += runAdded - runRemoved;
                run.Clear();
                runRemoved = 0;
                runAdded = 0;
                runStarted = false;
            }

            foreach (var text in body)
            {
                if (text.Length == 0)
                {
                    continue;
                }

                // `\ No newline at end of file` 紧跟前一行，只有前一行被选中时才带上它。
                if (text[0] == '\\')
                {
                    if (run.Count > 0)
                    {
                        run.Add(text);
                    }

                    continue;
                }

                if (text[0] == '-')
                {
                    if (wanted.Contains((true, oldLine)))
                    {
                        if (!runStarted)
                        {
                            runAnchor = oldLine;
                            runStarted = true;
                        }

                        run.Add(text);
                        runRemoved++;
                        matched++;
                    }
                    else
                    {
                        Flush();
                    }

                    oldLine++;
                    continue;
                }

                if (text[0] == '+')
                {
                    if (wanted.Contains((false, newLine)))
                    {
                        if (!runStarted)
                        {
                            runAnchor = insertAnchor;
                            runStarted = true;
                        }

                        run.Add(text);
                        runAdded++;
                        matched++;
                    }
                    else
                    {
                        Flush();
                    }

                    newLine++;
                    continue;
                }

                // -U0 里没有上下文行；出现就说明不是预期的补丁形状，宁可不做。
                Flush();
            }

            Flush();
        }

        if (matched == 0 || patch.Count == 0)
        {
            return string.Empty;
        }

        var output = new List<string>(header.Count + patch.Count);
        output.AddRange(header);
        output.AddRange(patch);
        return string.Join("\n", output) + "\n";
    }

    /// <summary>解析 `@@ -a,b +c,d @@`，-U0 里缺省的计数按 1 处理（`-a` 等价 `-a,1`）。</summary>
    private static bool TryParseHunkRange(string text, out int oldStart, out int oldCount, out int newStart)
    {
        oldStart = 0;
        oldCount = 0;
        newStart = 0;
        var match = Regex.Match(text, @"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@");
        if (!match.Success)
        {
            return false;
        }

        oldStart = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        oldCount = match.Groups[2].Success ? int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
        newStart = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>
    /// 从一段 diff 原文里抠出“文件头 + 指定 hunk”。索引越界或没有 hunk 时返回空串。
    /// 补丁必须逐行原样带前缀，末尾补换行，否则 git apply 会判成 corrupt patch。
    /// </summary>
    private static string BuildSingleHunkPatch(string diff, int hunkIndex)
    {
        if (hunkIndex < 0 || diff.Length == 0)
        {
            return string.Empty;
        }

        var lines = diff.TrimEnd('\n').Split('\n');
        var header = new List<string>();
        var hunks = new List<List<string>>();
        List<string>? current = null;

        foreach (var line in lines)
        {
            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                current = [line];
                hunks.Add(current);
                continue;
            }

            if (current is null)
            {
                header.Add(line);
            }
            else
            {
                current.Add(line);
            }
        }

        if (header.Count == 0 || hunkIndex >= hunks.Count)
        {
            return string.Empty;
        }

        var patchLines = new List<string>(header.Count + hunks[hunkIndex].Count);
        patchLines.AddRange(header);
        patchLines.AddRange(hunks[hunkIndex]);
        return string.Join("\n", patchLines) + "\n";
    }

    /// <summary>
    /// 读单个文件的改动差异，只读：已跟踪文件用 `git diff`（工作区）或 `git diff --cached`（索引），
    /// 未跟踪的新文件没有 diff，改为读内容做预览（每行按新增显示）。
    /// </summary>
    public GitWorkingDiff ReadWorkingDiff(string repositoryPath, string relativePath, bool staged, bool untracked, string originalPath = "")
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var paths = BuildPathspec(relativePath, originalPath);

        if (untracked)
        {
            return BuildUntrackedPreview(root, paths[0]);
        }

        // 重命名必须带 -M 并同时给新旧路径，否则只能看到“旧文件被删”。
        var arguments = staged
            ? new[] { "diff", "--no-color", "--cached", "-M", "--unified=3", "--" }.Concat(paths).ToArray()
            : new[] { "diff", "--no-color", "-M", "--unified=3", "--" }.Concat(paths).ToArray();
        var result = Run(root, arguments);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"读取差异失败：{result.Error.Trim()}");
        }

        var raw = result.Output.Replace("\r\n", "\n").TrimEnd();
        var truncated = raw.Length > MaxDiffChars;
        var diffText = truncated
            ? raw[..MaxDiffChars] + $"\n\n…（diff 过长，已截断到 {MaxDiffChars} 字符）"
            : raw;
        var lines = ParseDiff(diffText);

        return new GitWorkingDiff
        {
            Lines = lines,
            DiffText = diffText,
            AddedLines = lines.Count(l => l.IsAdded),
            RemovedLines = lines.Count(l => l.IsRemoved),
            Truncated = truncated,
            IsPreview = false
        };
    }

    /// <summary>未跟踪文件：最多读 200 行做预览，不写索引、不调 git，路径仍在仓库根之下。</summary>
    private GitWorkingDiff BuildUntrackedPreview(string root, string relativePath)
    {
        var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
        var rootFull = Path.GetFullPath(root);
        if (!fullPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
        {
            throw new InvalidOperationException($"文件不存在：{relativePath}");
        }

        var content = File.ReadAllText(fullPath).Replace("\r\n", "\n");
        var allLines = content.TrimEnd('\n').Split('\n');
        var take = Math.Min(allLines.Length, 200);
        var lines = new List<GitDiffLine>(take + 1);
        for (var i = 0; i < take; i++)
        {
            lines.Add(new GitDiffLine(i + 1, "+" + allLines[i], GitDiffLineKind.Added));
        }

        var text = string.Join("\n", allLines.Take(take));
        var truncated = allLines.Length > take;
        if (truncated)
        {
            text += $"\n\n…（文件较长，预览前 {take} 行，共 {allLines.Length} 行）";
        }

        return new GitWorkingDiff
        {
            Lines = lines,
            DiffText = text,
            AddedLines = take,
            RemovedLines = 0,
            Truncated = truncated,
            IsPreview = true
        };
    }

    /// <summary>
    /// 按条件过滤提交历史（一次 git log 查询）。条件之间是“并且”：
    /// 信息走 --grep，作者走 --author，日期区间走 --since/--until，路径走 -- &lt;path&gt;，
    /// 内容走 -S（pickaxe，数出现次数）或 -G（grep，匹配差异行）。
    /// 内容搜索在后台线程执行，token 取消时直接 kill 掉 git 进程。
    /// </summary>
    public GitCommitQueryResult QueryCommits(
        string repositoryPath,
        GitCommitQuery query,
        int maxCount = 200,
        CancellationToken cancellationToken = default)
    {
        var path = (repositoryPath ?? string.Empty).Trim();
        if (path.Length == 0)
        {
            return GitCommitQueryResult.Fail("还没打开仓库。");
        }

        if (!Directory.Exists(path))
        {
            return GitCommitQueryResult.Fail($"路径不存在：{path}");
        }

        var inside = Run(path, "rev-parse", "--is-inside-work-tree");
        if (inside.ExitCode != 0 || inside.Output.Trim() != "true")
        {
            return GitCommitQueryResult.Fail($"这里不是 Git 仓库（找不到 .git）：{path}");
        }

        if (query.IsEmpty)
        {
            return GitCommitQueryResult.Fail("至少填一项条件（信息 / 作者 / 日期 / 路径 / 内容）。");
        }

        foreach (var (label, value) in new[] { ("起始日期", query.Since), ("截止日期", query.Until) })
        {
            if (value.Length == 0)
            {
                continue;
            }

            if (!DateTime.TryParse(value, out _))
            {
                return GitCommitQueryResult.Fail($"{label}格式不对，按 2026-12-10 这样填。");
            }
        }

        var limit = Math.Clamp(maxCount, 1, 2000);
        var arguments = new List<string>
        {
            "log",
            $"-n{limit}",
            "--pretty=format:%h%x1f%an%x1f%ad%x1f%s",
            "--date=format:%Y-%m-%d %H:%M"
        };

        if (query.Message.Length > 0)
        {
            arguments.Add($"--grep={query.Message}");
            arguments.Add(query.UseRegex ? "--extended-regexp" : "--fixed-strings");
        }

        if (query.Author.Length > 0)
        {
            arguments.Add($"--author={query.Author}");
        }

        if (query.Since.Length > 0)
        {
            arguments.Add($"--since={query.Since}");
        }

        if (query.Until.Length > 0)
        {
            arguments.Add($"--until={query.Until}");
        }

        if (query.Content.Length > 0)
        {
            arguments.Add(query.Pickaxe ? $"-S{query.Content}" : $"-G{query.Content}");
            if (!query.Pickaxe && !query.UseRegex)
            {
                arguments.Add("--fixed-strings");
            }
        }

        var relativePath = string.Empty;
        if (query.Path.Length > 0)
        {
            try
            {
                relativePath = ValidateRelativePath(query.Path);
            }
            catch (InvalidOperationException ex)
            {
                return GitCommitQueryResult.Fail(ex.Message);
            }

            arguments.Add("--");
            arguments.Add(relativePath);
        }

        GitResult logResult;
        try
        {
            logResult = RunCancellable(path, arguments.ToArray(), cancellationToken, 120000);
        }
        catch (OperationCanceledException)
        {
            return GitCommitQueryResult.Fail("搜索已取消。");
        }

        if (logResult.ExitCode != 0)
        {
            var detail = string.IsNullOrWhiteSpace(logResult.Error) ? logResult.Output : logResult.Error;
            var first = detail.Split('\n').FirstOrDefault(line => line.Trim().Length > 0)?.Trim() ?? string.Empty;
            return GitCommitQueryResult.Fail(first.Length == 0 ? "git log 查询失败。" : first);
        }

        var commits = new List<GitCommitInfo>();
        foreach (var line in logResult.Output.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            if (text.Length == 0)
            {
                continue;
            }

            var parts = text.Split('\u001f');
            if (parts.Length < 4)
            {
                continue;
            }

            commits.Add(new GitCommitInfo(parts[0], parts[1], parts[2], parts[3]));
        }

        var truncated = commits.Count >= limit;
        var message = truncated
            ? $"命中至少 {commits.Count} 条提交（超过上限，只取最近 {limit} 条）"
            : $"命中 {commits.Count} 条提交";
        return new GitCommitQueryResult(true, message, commits.Count, truncated, commits);
    }

    /// <summary>读一个提交的文件清单与 diff；合并提交或无差异时返回空 diff，不报错。</summary>
    public GitCommitDetail ReadCommit(string repositoryPath, string shortHash)
    {
        var path = (repositoryPath ?? string.Empty).Trim();
        if (path.Length == 0 || string.IsNullOrWhiteSpace(shortHash))
        {
            throw new InvalidOperationException("没有可读取的提交。");
        }

        if (!Directory.Exists(path))
        {
            throw new InvalidOperationException($"路径不存在：{path}");
        }

        var headerResult = Run(
            path,
            "show",
            "--no-color",
            $"--pretty=format:%h%x1f%an%x1f%ad%x1f%s",
            "--date=format:%Y-%m-%d %H:%M",
            "--no-patch",
            shortHash);

        var headerParts = headerResult.ExitCode == 0
            ? headerResult.Output.Split('\u001f')
            : [];

        var files = ReadNameStatus(path, ["show", "--no-color", "--format=", "--name-status", shortHash]);
        var diffText = ReadDiffText(path, ["show", "--no-color", "--format=", "--patch", "--unified=3", shortHash], out var truncated);
        var stats = ReadNumStat(path, ["show", "--no-color", "--format=", "--numstat", shortHash]);

        return new GitCommitDetail
        {
            ShortHash = headerParts.Length >= 1 ? headerParts[0] : shortHash,
            AuthorAndDate = headerParts.Length >= 3 ? $"{headerParts[1]} · {headerParts[2]}" : string.Empty,
            Subject = headerParts.Length >= 4 ? headerParts[3] : string.Empty,
            Files = files,
            FileStats = stats,
            Lines = ParseDiff(diffText),
            DiffText = diffText,
            AddedLines = stats.Sum(s => s.Added),
            RemovedLines = stats.Sum(s => s.Removed),
            Truncated = truncated
        };
    }

    /// <summary>
    /// 单个文件的历史：`git log --follow -- <path>`，按时间倒序，只读。
    /// `--follow` 会跟着改名继续往前追，所以列表里的提交可能早于文件当前名字。
    /// 只取首行标题（%s），不做逐提交 diff，保证一次拉取不卡住界面。
    /// </summary>
    public IReadOnlyList<GitCommitInfo> ReadFileHistory(string repositoryPath, string relativePath, int maxCount = 50)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var path = ValidateRelativePath(relativePath);
        if (maxCount <= 0)
        {
            maxCount = 1;
        }

        var result = Run(
            root,
            "log",
            "--follow",
            $"--max-count={maxCount}",
            "--date=short",
            "--pretty=format:%h%x1f%an%x1f%ad%x1f%s",
            "--",
            path);

        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException(Truncate(result.Error.Length > 0 ? result.Error : "读取文件历史失败。"));
        }

        var commits = new List<GitCommitInfo>();
        foreach (var line in SplitNonEmptyLines(result.Output))
        {
            var parts = line.Split('\u001f');
            if (parts.Length < 4)
            {
                continue;
            }

            commits.Add(new GitCommitInfo(parts[0], parts[1], parts[2], parts[3]));
        }

        return commits;
    }

    /// <summary>
    /// 逐行 blame（`git blame --line-porcelain HEAD -- path`），只读。
    /// 只看 HEAD：工作区没提交的改动不该混进“这一行是谁写的”，所以调用方要在界面上说清“blame 基于 HEAD”。
    /// 超过 2 万行或 2 MB 时先要一次确认（confirmLarge），免得点一下就卡住几十秒。
    /// </summary>
    public GitBlameResult ReadBlame(
        string repositoryPath,
        string relativePath,
        bool ignoreWhitespace = false,
        bool ignoreRevsFile = false,
        bool confirmLarge = false)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var path = ValidateRelativePath(relativePath);

        var sizeResult = Run(root, "cat-file", "-s", $"HEAD:{path}");
        if (sizeResult.ExitCode != 0)
        {
            return GitBlameResult.Fail("这个文件不在最后一次提交里，没有可 blame 的内容（可能是新文件或已删除）。");
        }

        var bytes = long.TryParse(sizeResult.Output.Trim(), out var parsedBytes) ? parsedBytes : 0;
        var tooBigBySize = bytes > 2_000_000;
        var totalLines = 0;
        if (!tooBigBySize)
        {
            var show = Run(root, "show", $"HEAD:{path}");
            if (show.ExitCode == 0)
            {
                totalLines = CountLines(show.Output);
            }
        }

        if (!confirmLarge && (tooBigBySize || totalLines > 20000))
        {
            var sizeText = tooBigBySize ? $"{bytes / 1024} KB" : $"{totalLines} 行";
            var result = new GitBlameResult(
                false,
                true,
                $"这个文件有 {sizeText}，逐行 blame 会比较慢（可能几十秒）。确定要算就再点一次。",
                totalLines,
                []);
            return result;
        }

        var arguments = new List<string> { "blame", "--line-porcelain" };
        if (ignoreWhitespace)
        {
            arguments.Add("-w");
        }

        if (ignoreRevsFile)
        {
            arguments.Add("--ignore-revs-file=.git-blame-ignore-revs");
        }

        arguments.Add("HEAD");
        arguments.Add("--");
        arguments.Add(path);

        var blame = RunLong(root, 60000, arguments.ToArray());
        if (blame.ExitCode != 0)
        {
            var error = blame.Error.Length > 0 ? blame.Error : "git blame 失败。";
            if (error.Contains("ignore-revs-file", StringComparison.OrdinalIgnoreCase))
            {
                return GitBlameResult.Fail("仓库根上没有 .git-blame-ignore-revs 文件，先把它加进来，或者关掉这个勾选。");
            }

            return GitBlameResult.Fail(Truncate(error));
        }

        var lines = new List<GitBlameLine>();
        var hash = string.Empty;
        var author = string.Empty;
        var date = string.Empty;
        var summary = string.Empty;
        var lineNumber = 0;

        foreach (var raw in blame.Output.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith('\t'))
            {
                lineNumber++;
                lines.Add(new GitBlameLine(
                    lineNumber,
                    hash.Length > 8 ? hash[..8] : hash,
                    author,
                    date,
                    summary,
                    line[1..]));
                continue;
            }

            var space = line.IndexOf(' ');
            if (space <= 0)
            {
                continue;
            }

            var key = line[..space];
            var value = line[(space + 1)..];

            // porcelain 用「40 位 sha + 原行号 + 结果行号」开头一段，见到它就开始新的一条。
            if (key.Length >= 8 && key.All(char.IsAsciiHexDigit))
            {
                hash = key;
                author = string.Empty;
                date = string.Empty;
                summary = string.Empty;
                continue;
            }

            switch (key)
            {
                case "author":
                    author = value;
                    break;
                case "author-time":
                    date = FormatUnixDate(value);
                    break;
                case "summary":
                    summary = value;
                    break;
            }
        }

        var message = lines.Count == 0 ? "git 没有返回任何行（空文件？）。" : $"{lines.Count} 行 · 基于 HEAD";
        return new GitBlameResult(true, false, message, lines.Count, lines);
    }

    private static int CountLines(string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        var count = 0;
        foreach (var ch in text)
        {
            if (ch == '\n')
            {
                count++;
            }
        }

        // 末尾没有换行时最后一行也要算。
        return text[^1] == '\n' ? count : count + 1;
    }

    private static string FormatUnixDate(string value)
    {
        if (!long.TryParse(value, out var seconds))
        {
            return string.Empty;
        }

        return DateTimeOffset.FromUnixTimeSeconds(seconds).ToLocalTime().ToString("yyyy-MM-dd");
    }

    /// <summary>
    /// 比较两次提交（旧 → 新）：走 `git diff A..B`，只读。
    /// 用于“提交间比较”，与单条提交的 `git show` 是同一个渲染口径。
    /// </summary>
    /// <param name="fromMergeBase">
    /// true 时按三点语义（`A...B`）比较：先取两条提交的共同祖先（`git merge-base`），
    /// 再算“共同祖先 → 新”，用于只看这条分支自分叉点起改了什么。
    /// </param>
    public GitCommitDetail ReadComparison(string repositoryPath, string olderHash, string newerHash, bool fromMergeBase = false)
    {
        var path = (repositoryPath ?? string.Empty).Trim();
        if (path.Length == 0 || string.IsNullOrWhiteSpace(olderHash) || string.IsNullOrWhiteSpace(newerHash))
        {
            throw new InvalidOperationException("需要两条提交才能对比。");
        }

        if (!Directory.Exists(path))
        {
            throw new InvalidOperationException($"路径不存在：{path}");
        }

        if (string.Equals(olderHash, newerHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("同一条提交没有可比对的差异。");
        }

        var range = $"{olderHash}..{newerHash}";
        var caption = "两次提交之间的差异（旧 → 新）";
        if (fromMergeBase)
        {
            var baseline = ResolveMergeBase(path, olderHash, newerHash);
            range = $"{baseline}..{newerHash}";
            caption = "从共同祖先起的差异（merge-base → 新）";
        }

        var files = ReadNameStatus(path, ["diff", "--no-color", "-M", "--name-status", range]);
        var diffText = ReadDiffText(path, ["diff", "--no-color", "-M", "--unified=3", range], out var truncated);
        var stats = ReadNumStat(path, ["diff", "--no-color", "-M", "--numstat", range]);

        return new GitCommitDetail
        {
            ShortHash = range,
            AuthorAndDate = caption,
            Subject = string.Empty,
            Files = files,
            FileStats = stats,
            Lines = ParseDiff(diffText),
            DiffText = diffText,
            AddedLines = stats.Sum(s => s.Added),
            RemovedLines = stats.Sum(s => s.Removed),
            Truncated = truncated
        };
    }

    /// <summary>取两条提交的共同祖先（merge-base）。没有共同祖先时说清楚，不悄悄退化成两点比较。</summary>
    private static string ResolveMergeBase(string root, string olderHash, string newerHash)
    {
        var result = Run(root, "merge-base", olderHash, newerHash);
        var baseline = result.Output.Trim();
        if (result.ExitCode != 0 || baseline.Length == 0)
        {
            throw new InvalidOperationException(result.ExitCode == 1
                ? "这两条提交没有共同祖先，无法按“从共同祖先起”比较。"
                : $"读取共同祖先失败：{result.Error.Trim()}");
        }

        return baseline;
    }

    /// <summary>解析 --name-status 输出；重命名/复制取“新路径 + 旧路径”两列。</summary>
    private static List<GitFileStatus> ReadNameStatus(string root, string[] arguments)
    {
        var files = new List<GitFileStatus>();
        var result = Run(root, arguments);
        if (result.ExitCode != 0)
        {
            return files;
        }

        foreach (var line in result.Output.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            if (text.Length < 3 || !char.IsLetter(text[0]))
            {
                continue;
            }

            var parts = text.Split('\t');
            var code = parts[0].Trim();
            if (code.Length == 0)
            {
                continue;
            }

            var letter = code[..1];
            if ((letter == "R" || letter == "C") && parts.Length >= 3)
            {
                files.Add(new GitFileStatus(letter, LabelFor(letter), parts[2].Trim()) { OriginalPath = parts[1].Trim() });
                continue;
            }

            var filePath = parts.Length >= 2 ? parts[1].Trim() : text[1..].Trim();
            if (filePath.Length == 0)
            {
                continue;
            }

            files.Add(new GitFileStatus(letter, LabelFor(letter), filePath));
        }

        return files;
    }

    /// <summary>解析 --numstat 输出；二进制文件 git 给 "-"，按 0 处理。</summary>
    private static List<GitFileStat> ReadNumStat(string root, string[] arguments)
    {
        var stats = new List<GitFileStat>();
        var result = Run(root, arguments);
        if (result.ExitCode != 0)
        {
            return stats;
        }

        foreach (var line in result.Output.Split('\n'))
        {
            var text = line.TrimEnd('\r');
            if (text.Length == 0)
            {
                continue;
            }

            var parts = text.Split('\t');
            if (parts.Length < 3)
            {
                continue;
            }

            var added = int.TryParse(parts[0], out var a) ? a : 0;
            var removed = int.TryParse(parts[1], out var r) ? r : 0;
            stats.Add(new GitFileStat(parts[2].Trim(), added, removed));
        }

        return stats;
    }

    /// <summary>取 diff 原文并统一换行、按上限截断；truncated 表示是否截过。</summary>
    private static string ReadDiffText(string root, string[] arguments, out bool truncated)
    {
        var result = Run(root, arguments);
        var raw = result.ExitCode == 0 ? result.Output.Replace("\r\n", "\n").TrimEnd() : string.Empty;
        truncated = raw.Length > MaxDiffChars;
        return truncated
            ? raw[..MaxDiffChars] + $"\n\n…（diff 过长，已截断到 {MaxDiffChars} 字符）"
            : raw;
    }


    /// <summary>
    /// 把单个文件放进索引（git add）。只改索引，不动工作区内容；路径必须是仓库内的相对路径。
    /// </summary>
    public void StagePath(string repositoryPath, string relativePath, string originalPath = "")
    {
        RunIndexCommand(repositoryPath, new[] { "add", "--" }.Concat(BuildPathspec(relativePath, originalPath)).ToArray());
    }

    /// <summary>
    /// 把索引里单个文件的改动退回工作区（git restore --staged）。不丢工作区内容，可再暂存回来。
    /// </summary>
    public void UnstagePath(string repositoryPath, string relativePath, string originalPath = "")
    {
        RunIndexCommand(repositoryPath, new[] { "restore", "--staged", "--" }.Concat(BuildPathspec(relativePath, originalPath)).ToArray());
    }

    /// <summary>
    /// 把整个仓库的改动一次放进索引（git add -A）。只改索引、不动工作区，可全部取消暂存撤回。
    /// 含新增与删除；不执行 clean / reset / checkout。
    /// </summary>
    public void StageAll(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        RunIndexCommand(root, "add", "-A");
    }

    /// <summary>
    /// 把整个索引退回工作区（git restore --staged .）。不丢工作区内容；没有 HEAD 的仓库无法 restore，直接拒绝。
    /// </summary>
    public void UnstageAll(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var head = Run(root, "rev-parse", "--verify", "HEAD");
        if (head.ExitCode != 0)
        {
            throw new InvalidOperationException("这个仓库还没有提交，暂不支持全部取消暂存。");
        }

        RunIndexCommand(root, "restore", "--staged", ".");
    }

    /// <summary>批量操作的公共前置：仓库根必须存在，避免在空路径上拼命令。</summary>
    private static string RequireRepositoryRoot(string repositoryPath)
    {
        var root = (repositoryPath ?? string.Empty).Trim();
        if (root.Length == 0 || !Directory.Exists(root))
        {
            throw new InvalidOperationException("本地仓库路径无效，先重新打开仓库。");
        }

        return root;
    }

    /// <summary>
    /// 丢弃单个已跟踪文件的工作区改动（git restore -- &lt;path&gt;）。不可恢复，调用方必须先确认。
    /// 只动工作区、不动索引；未跟踪文件不在这里处理。
    /// </summary>
    public void DiscardPath(string repositoryPath, string relativePath, string originalPath = "")
    {
        var paths = BuildPathspec(relativePath, originalPath);
        var root = (repositoryPath ?? string.Empty).Trim();
        if (root.Length == 0 || !Directory.Exists(root))
        {
            throw new InvalidOperationException("本地仓库路径无效，先重新打开仓库。");
        }

        // 先确认这条路径在工作区确实有改动（与索引比）：有差异返回 1，一致返回 0。
        var diff = Run(root, new[] { "diff", "--quiet", "--" }.Concat(paths).ToArray());
        if (diff.ExitCode == 0)
        {
            throw new InvalidOperationException("该文件没有可撤销的工作区改动。");
        }

        if (diff.ExitCode != 1)
        {
            var reason = diff.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "无法读取该文件的工作区状态。" : reason);
        }

        RunIndexCommand(root, new[] { "restore", "--" }.Concat(paths).ToArray());
    }

    /// <summary>
    /// 把一个“已经进索引的重命名”整体还原成旧名字（默认的“取消暂存”只会裂成 D 旧 + ?? 新）。
    /// 顺序：确认索引里确实是重命名 → 把工作区的新文件搬回旧路径 → 把新旧两条路径在索引里都退回 HEAD → 复核状态干净。
    /// 任何一步对不上都抛异常，不在半路留下“搬了一半”的仓库；调用方必须先确认。
    /// </summary>
    public void RestoreRename(string repositoryPath, string newPath, string originalPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var target = ValidateRelativePath(newPath);
        var source = ValidateRelativePath(originalPath);
        if (source.Length == 0 || target.Length == 0)
        {
            throw new InvalidOperationException("重命名缺少旧路径或新路径。");
        }

        var status = Run(root, "status", "--porcelain=v1", "--", source, target);
        if (status.ExitCode != 0)
        {
            var reason = status.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "无法读取这个重命名的状态。" : reason);
        }

        var renameLine = status.Output
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .FirstOrDefault(line => line.Length > 3 && line.StartsWith("R", StringComparison.Ordinal));
        if (renameLine is null)
        {
            throw new InvalidOperationException("索引里已经没有这个重命名，先刷新仓库。");
        }

        var sourceFull = Path.Combine(root, source.Replace('/', Path.DirectorySeparatorChar));
        var targetFull = Path.Combine(root, target.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(sourceFull))
        {
            throw new InvalidOperationException($"旧路径已经存在同名文件，先处理它：{source}");
        }

        if (!File.Exists(targetFull))
        {
            throw new InvalidOperationException($"工作区里找不到改名后的文件：{target}");
        }

        var parent = Path.GetDirectoryName(sourceFull);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        File.Move(targetFull, sourceFull);
        try
        {
            RunIndexCommand(root, "restore", "--staged", "--", source, target);
        }
        catch
        {
            // 索引没退回就把文件搬回原位，保持“要么全成、要么不动”。
            if (File.Exists(sourceFull) && !File.Exists(targetFull))
            {
                File.Move(sourceFull, targetFull);
            }

            throw;
        }

        var remain = Run(root, "status", "--porcelain=v1", "--", source, target);
        if (remain.ExitCode != 0 || remain.Output.Trim().Length > 0)
        {
            var rest = remain.Output.Trim();
            throw new InvalidOperationException(
                rest.Length == 0 ? "还原后仍有未预期状态，请刷新仓库确认。" : $"还原后仍有未预期状态：{rest}");
        }
    }

    /// <summary>
    /// 把工作区侧的一次改名还原成旧文件名：git 对工作区改名只报“ D 旧 + ?? 新”，索引里根本没动过，
    /// 所以只要把新文件搬回旧路径就回到改名前的状态（内容跟着文件走，不做还原）。先确认两条状态都在，再搬。
    /// </summary>
    public void RestoreWorktreeRename(string repositoryPath, string newPath, string originalPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var target = ValidateRelativePath(newPath);
        var source = ValidateRelativePath(originalPath);
        if (source.Length == 0 || target.Length == 0)
        {
            throw new InvalidOperationException("这次改名缺少旧路径或新路径。");
        }

        var status = Run(root, "status", "--porcelain=v1", "--", source, target);
        if (status.ExitCode != 0)
        {
            var reason = status.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "无法读取这次改名的状态。" : reason);
        }

        var lines = status.Output
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.Length > 3)
            .ToList();
        var gone = lines.FirstOrDefault(line => line.StartsWith(" D", StringComparison.Ordinal));
        var fresh = lines.FirstOrDefault(line => line.StartsWith("??", StringComparison.Ordinal));
        if (gone is null || fresh is null)
        {
            throw new InvalidOperationException("这次改名已经不在工作区里了（可能已被暂存或处理过），先刷新仓库。");
        }

        var sourceFull = Path.Combine(root, source.Replace('/', Path.DirectorySeparatorChar));
        var targetFull = Path.Combine(root, target.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(sourceFull))
        {
            throw new InvalidOperationException($"旧路径已经存在同名文件，先处理它：{source}");
        }

        if (!File.Exists(targetFull))
        {
            throw new InvalidOperationException($"工作区里找不到改名后的文件：{target}");
        }

        var parent = Path.GetDirectoryName(sourceFull);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        File.Move(targetFull, sourceFull);

        var remain = Run(root, "status", "--porcelain=v1", "--", source, target);
        if (remain.ExitCode != 0 || remain.Output.Trim().Length > 0)
        {
            var rest = remain.Output.Trim();
            throw new InvalidOperationException(
                rest.Length == 0
                    ? $"已把 {target} 搬回 {source}，但状态仍不一致，请刷新仓库确认。"
                    : $"已把 {target} 搬回 {source}，但仍有未预期状态：{rest}");
        }
    }

    /// <summary>
    /// 工作区侧改名的启发式配对：git 只报“ D 旧 + ?? 新”，这里按“索引里的 blob 与新文件内容一致”认成同一次改名。
    /// 最多配 50 对；内容不匹配就不配，宁可显示成删除 + 未跟踪，也不猜。
    /// </summary>
    private static int PairWorktreeRenames(string root, List<GitFileStatus> files)
    {
        const int maxPairs = 50;
        var deleted = files
            .Where(file => file.Code == " D" && !file.IsRename && file.OriginalPath.Length == 0)
            .Take(maxPairs)
            .ToList();
        if (deleted.Count == 0)
        {
            return 0;
        }

        var untracked = files.Where(file => file.Code == "??").Take(maxPairs).ToList();
        if (untracked.Count == 0)
        {
            return 0;
        }

        var arguments = new List<string> { "ls-files", "-s", "-z", "--" };
        arguments.AddRange(deleted.Select(file => file.Path));
        var staged = Run(root, arguments.ToArray());
        if (staged.ExitCode != 0)
        {
            return 0;
        }

        // 每条：“100644 <blob> 0\t<path>”；同一个内容的多个删除文件会共用同一个 blob。
        var blobOfPath = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in staged.Output.Split('\0'))
        {
            var text = entry.TrimEnd('\r', '\n');
            if (text.Length == 0)
            {
                continue;
            }

            var tab = text.IndexOf('\t');
            if (tab <= 0)
            {
                continue;
            }

            var meta = text[..tab].Split(' ');
            if (meta.Length < 2)
            {
                continue;
            }

            blobOfPath[text[(tab + 1)..]] = meta[1];
        }

        if (blobOfPath.Count == 0)
        {
            return 0;
        }

        var hashArguments = new List<string> { "hash-object", "--" };
        hashArguments.AddRange(untracked.Select(file => file.Path));
        var hashed = Run(root, hashArguments.ToArray());
        if (hashed.ExitCode != 0)
        {
            return 0;
        }

        var hashes = hashed.Output
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
        if (hashes.Count != untracked.Count)
        {
            return 0;
        }

        var paired = 0;
        var usedDeleted = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < untracked.Count; index++)
        {
            var fresh = untracked[index];
            var match = deleted.FirstOrDefault(file =>
                !usedDeleted.Contains(file.Path)
                && blobOfPath.TryGetValue(file.Path, out var blob)
                && string.Equals(blob, hashes[index], StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                continue;
            }

            usedDeleted.Add(match.Path);
            var position = files.IndexOf(match);
            if (position < 0)
            {
                continue;
            }

            files[position] = new GitFileStatus(match.Code, "重命名", fresh.Path)
            {
                OriginalPath = match.Path,
                IsWorktreeRename = true
            };
            files.Remove(fresh);
            paired++;
        }

        // 第二遍：内容不完全一致但很像（≥50%）也认成改名——改名时顺手改内容是常事。
        // 只处理文本、单文件 ≤256KB；拿不到内容就不配，仍然不猜。
        var remainingDeleted = deleted.Where(file => !usedDeleted.Contains(file.Path)).ToList();
        if (remainingDeleted.Count > 0)
        {
            var blobText = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var gone in remainingDeleted)
            {
                blobText[gone.Path] = blobOfPath.TryGetValue(gone.Path, out var blob)
                    ? ReadSmallBlobText(root, blob)
                    : null;
            }

            foreach (var fresh in untracked.Where(files.Contains).ToList())
            {
                var freshFull = Path.Combine(root, fresh.Path.Replace('/', Path.DirectorySeparatorChar));
                var freshText = ReadSmallTextFile(freshFull);
                if (freshText is null)
                {
                    continue;
                }

                GitFileStatus? best = null;
                var bestPercent = 0;
                foreach (var gone in remainingDeleted.Where(file => !usedDeleted.Contains(file.Path)))
                {
                    var oldText = blobText[gone.Path];
                    if (oldText is null)
                    {
                        continue;
                    }

                    var percent = SimilarityPercent(oldText, freshText);
                    if (percent >= 50 && percent > bestPercent)
                    {
                        best = gone;
                        bestPercent = percent;
                    }
                }

                if (best is null)
                {
                    continue;
                }

                var position = files.IndexOf(best);
                if (position < 0)
                {
                    continue;
                }

                usedDeleted.Add(best.Path);
                files[position] = new GitFileStatus(best.Code, "重命名", fresh.Path)
                {
                    OriginalPath = best.Path,
                    IsWorktreeRename = true,
                    RenameSimilarity = bestPercent
                };
                files.Remove(fresh);
                paired++;
            }
        }

        return paired;
    }

    /// <summary>最多读这么大的内容做相似度比较；再大就放弃配对（不做全文比对）。</summary>
    private const int MaxPairTextBytes = 262144;

    /// <summary>按行多重集算相似度：2 × 两边都有的非空行数 ÷ 非空行总数，取整到百分数。空行不算证据。</summary>
    private static int SimilarityPercent(string left, string right)
    {
        var a = SplitNonEmptyLines(left);
        var b = SplitNonEmptyLines(right);
        if (a.Length == 0 || b.Length == 0)
        {
            return 0;
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in a)
        {
            counts.TryGetValue(line, out var seen);
            counts[line] = seen + 1;
        }

        var common = 0;
        foreach (var line in b)
        {
            if (counts.TryGetValue(line, out var seen) && seen > 0)
            {
                counts[line] = seen - 1;
                common++;
            }
        }

        return (int)Math.Round(200.0 * common / (a.Length + b.Length), MidpointRounding.AwayFromZero);
    }

    private static string[] SplitNonEmptyLines(string text)
        => text.Replace("\r\n", "\n")
            .Split('\n')
            .Where(line => line.Trim().Length > 0)
            .ToArray();

    /// <summary>读索引里的 blob 文本；超过上限或含 NUL（二进制）直接返回 null。</summary>
    private static string? ReadSmallBlobText(string root, string blob)
    {
        var size = Run(root, "cat-file", "-s", blob);
        if (size.ExitCode != 0
            || !int.TryParse(size.Output.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes)
            || bytes <= 0
            || bytes > MaxPairTextBytes)
        {
            return null;
        }

        var text = Run(root, "cat-file", "blob", blob);
        if (text.ExitCode != 0 || text.Output.IndexOf('\0') >= 0)
        {
            return null;
        }

        return text.Output;
    }

    /// <summary>读工作区里的文本文件；不存在、太大、二进制都返回 null。</summary>
    private static string? ReadSmallTextFile(string fullPath)
    {
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists || info.Length <= 0 || info.Length > MaxPairTextBytes)
            {
                return null;
            }

            var text = File.ReadAllText(fullPath);
            return text.IndexOf('\0') >= 0 ? null : text;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>把“新路径 + 可选旧路径”变成 git 的路径参数：重命名必须两个都给，其它只要一个。</summary>
    private static string[] BuildPathspec(string relativePath, string originalPath)
    {
        var path = ValidateRelativePath(relativePath);
        if (string.IsNullOrWhiteSpace(originalPath))
        {
            return [path];
        }

        return [ValidateRelativePath(originalPath), path];
    }

    /// <summary>
    /// 丢弃所有未暂存的工作区改动（git restore .）：工作区回到索引内容，已暂存的部分保持不动，未跟踪文件不受影响。
    /// 不可恢复，调用方必须先确认并列出受影响文件。
    /// </summary>
    public void DiscardAll(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);

        // 先确认工作区与索引之间确实有差异：有差异返回 1，一致返回 0。
        var diff = Run(root, "diff", "--quiet");
        if (diff.ExitCode == 0)
        {
            throw new InvalidOperationException("没有可撤销的工作区改动。");
        }

        if (diff.ExitCode != 1)
        {
            var reason = diff.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "无法读取工作区状态。" : reason);
        }

        RunIndexCommand(root, "restore", ".");
    }

    /// <summary>
    /// 提交索引里已暂存的内容（git commit -m）。不带 -a；amend=true 时改写最后一条提交：
    /// 信息为空则 --no-edit 保留原信息，只把暂存内容并进去。allowEmpty=true 时才放行空提交。
    /// 冲突文件未解决一律拒绝（COMMIT-08）。返回新提交的短哈希。
    /// </summary>
    public string CommitStaged(string repositoryPath, string message, bool amend = false, bool allowEmpty = false, bool skipHooks = false)
    {
        var root = (repositoryPath ?? string.Empty).Trim();
        if (root.Length == 0 || !Directory.Exists(root))
        {
            throw new InvalidOperationException("本地仓库路径无效，先重新打开仓库。");
        }

        var text = NormalizeCommitMessage(message);
        if (amend)
        {
            EnsureAmendable(root);
        }

        if (text.Length == 0 && !amend)
        {
            throw new InvalidOperationException("填写提交信息后再提交。");
        }

        if (text.Length > 0)
        {
            ValidateCommitMessage(text);
        }

        // 冲突没解决就提交，git 会直接报错；这里先拦住并把文件清单给出来。
        var preflight = ReadCommitPreflight(root);
        if (preflight.HasConflicts)
        {
            throw new InvalidOperationException(
                $"还有 {preflight.ConflictPaths.Count} 个冲突文件没解决：{string.Join("、", preflight.ConflictPaths.Take(5))}"
                + (preflight.ConflictPaths.Count > 5 ? " 等" : string.Empty)
                + "。先到冲突面板逐个选边，解决后再提交。");
        }

        // 先确认索引里真有内容：--quiet 有差异返回 1，没有返回 0。
        var staged = Run(root, "diff", "--cached", "--quiet");
        var hasStaged = staged.ExitCode == 1;
        if (staged.ExitCode != 0 && staged.ExitCode != 1)
        {
            var reason = staged.Error.Trim();
            throw new InvalidOperationException(reason.Length == 0 ? "无法读取暂存区状态。" : reason);
        }

        if (!hasStaged && !(amend && text.Length > 0) && !allowEmpty)
        {
            // --amend 场景不提示“允许空提交”，那是另一回事。
            throw new InvalidOperationException(amend
                ? "没有已暂存的文件，先点“暂存”再提交。"
                : "没有已暂存的文件，先点“暂存”再提交；确实要留一条空提交，就勾上“允许空提交”。");
        }

        var commit = amend
            ? (text.Length == 0 ? Run(root, "commit", "--amend", "--no-edit") : Run(root, "commit", "--amend", "-m", text))
            : allowEmpty && !hasStaged
                ? Run(root, [.. new[] { "commit", "--allow-empty" }.Concat(skipHooks ? ["--no-verify"] : []).Concat(["-m", text])])
                : Run(root, [.. new[] { "commit" }.Concat(skipHooks ? ["--no-verify"] : []).Concat(["-m", text])]);
        if (commit.ExitCode != 0)
        {
            var reason = commit.Error.Trim();
            if (reason.Length == 0)
            {
                reason = commit.Output.Trim();
            }

            throw new InvalidOperationException(reason.Length == 0 ? "git commit 失败。" : reason);
        }

        var head = Run(root, "rev-parse", "--short", "HEAD");
        return head.ExitCode == 0 ? head.Output.Trim() : string.Empty;
    }

    /// <summary>
    /// 改写最后一条提交前的只读检查：返回空串表示可以改写，否则是拒绝原因。
    /// 已推送到上游的提交一律拒绝改写，避免远端与本地分叉。
    /// </summary>
    public string ReadAmendBlock(string repositoryPath)
    {
        var root = (repositoryPath ?? string.Empty).Trim();
        if (root.Length == 0 || !Directory.Exists(root))
        {
            return "本地仓库路径无效，先重新打开仓库。";
        }

        var head = Run(root, "rev-parse", "--verify", "HEAD");
        if (head.ExitCode != 0)
        {
            return "仓库还没有提交，没有可以改写的对象。";
        }

        var upstream = Run(root, "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}");
        var name = upstream.ExitCode == 0 ? upstream.Output.Trim() : string.Empty;
        if (name.Length == 0)
        {
            return string.Empty;
        }

        var ahead = Run(root, "rev-list", "--count", "@{u}..HEAD");
        if (ahead.ExitCode == 0 && ahead.Output.Trim() == "0")
        {
            return $"最后一条提交已经在 {name} 上，改写它会让远端和本地分叉；本工具不改写已推送的历史。";
        }

        return string.Empty;
    }

    /// <summary>
    /// COMMIT-08 提交前检查：冲突清单、合并/变基现场、暂存/未暂存数量、HEAD 是否已推送。
    /// 只读，不改仓库。
    /// </summary>
    public GitCommitPreflight ReadCommitPreflight(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);

        var head = Run(root, "rev-parse", "--verify", "HEAD");
        var hasHead = head.ExitCode == 0;

        var conflicts = new List<string>();
        var status = Run(root, "status", "--porcelain");
        if (status.ExitCode == 0)
        {
            foreach (var raw in status.Output.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length < 3)
                {
                    continue;
                }

                var code = line[..2];
                if (code is "UU" or "AA" or "DD" or "AU" or "UA" or "DU" or "UD")
                {
                    conflicts.Add(line[3..].Trim());
                }
            }
        }

        var staged = Run(root, "diff", "--cached", "--name-only");
        var stagedCount = staged.ExitCode == 0
            ? staged.Output.Split('\n').Count(line => line.Trim().Length > 0)
            : 0;

        var unstaged = Run(root, "diff", "--name-only");
        var unstagedCount = unstaged.ExitCode == 0
            ? unstaged.Output.Split('\n').Count(line => line.Trim().Length > 0)
            : 0;

        var merging = Run(root, "rev-parse", "-q", "--verify", "MERGE_HEAD").ExitCode == 0;

        var rebasing = false;
        var rebaseMerge = Run(root, "rev-parse", "--git-path", "rebase-merge");
        if (rebaseMerge.ExitCode == 0 && Directory.Exists(Path.Combine(root, rebaseMerge.Output.Trim())))
        {
            rebasing = true;
        }

        var rebaseApply = Run(root, "rev-parse", "--git-path", "rebase-apply");
        if (!rebasing && rebaseApply.ExitCode == 0 && Directory.Exists(Path.Combine(root, rebaseApply.Output.Trim())))
        {
            rebasing = true;
        }

        var upstream = Run(root, "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}");
        var upstreamName = upstream.ExitCode == 0 ? upstream.Output.Trim() : string.Empty;
        var headPushed = false;
        if (hasHead && upstreamName.Length > 0)
        {
            headPushed = Run(root, "merge-base", "--is-ancestor", "HEAD", "@{u}").ExitCode == 0;
        }

        return new GitCommitPreflight(hasHead, stagedCount, unstagedCount, conflicts, merging, rebasing, upstreamName, headPushed);
    }

    /// <summary>
    /// COMMIT-05 依次执行 pre-commit / prepare-commit-msg / commit-msg 三个 hook。
    /// 走 `git hook run`，因此尊重 core.hooksPath 与「hook 不存在就跳过」；
    /// 输出按行回调（界面实时展示），完整日志同时落盘一份供复制。
    /// </summary>
    public GitHookRunResult RunCommitHooks(
        string repositoryPath,
        string message,
        int timeoutSeconds,
        Action<string>? onLine,
        CancellationToken cancellationToken = default)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var timeoutMs = Math.Clamp(timeoutSeconds <= 0 ? 300 : timeoutSeconds, 5, 3600) * 1000;

        var hooksPath = Run(root, "rev-parse", "--git-path", "hooks");
        var hooksDir = hooksPath.ExitCode == 0 && hooksPath.Output.Trim().Length > 0
            ? Path.Combine(root, hooksPath.Output.Trim())
            : Path.Combine(root, ".git", "hooks");

        var messageFile = Path.Combine(root, ".git", "GITDESK_COMMIT_MSG");
        try
        {
            File.WriteAllText(messageFile, message ?? string.Empty, new UTF8Encoding(false));
        }
        catch (IOException)
        {
            // 写不了就按空信息跑：commit-msg 会自己判空。
        }

        var plan = new (string Name, string Display, string[] Args)[]
        {
            ("pre-commit", "pre-commit（提交前检查）", []),
            ("prepare-commit-msg", "prepare-commit-msg（信息准备）", [messageFile, "message"]),
            ("commit-msg", "commit-msg（提交信息校验）", [messageFile])
        };

        var log = new StringBuilder();
        var steps = new List<GitHookStep>();
        var timedOut = false;
        var cancelled = false;
        var needsTerminal = false;
        var failure = string.Empty;
        var failedHook = string.Empty;

        foreach (var item in plan)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            var hookFile = ResolveHookFile(hooksDir, item.Name);
            if (hookFile.Length == 0)
            {
                steps.Add(new GitHookStep(item.Name, item.Display, true, true, 0, string.Empty));
                var skipLine = $"— {item.Display}：仓库里没有这个 hook，跳过";
                log.AppendLine(skipLine);
                onLine?.Invoke(skipLine);
                continue;
            }

            var header = $"▶ {item.Display}（{Path.GetFileName(hookFile)}）";
            log.AppendLine(header);
            onLine?.Invoke(header);

            var arguments = new List<string> { "hook", "run", "--ignore-missing", item.Name };
            if (item.Args.Length > 0)
            {
                arguments.Add("--");
                arguments.AddRange(item.Args);
            }

            var outcome = RunHookProcess(root, [.. arguments], timeoutMs, onLine, cancellationToken);
            var stepOutput = outcome.Result.Output;
            log.Append(stepOutput);
            if (stepOutput.Length > 0 && !stepOutput.EndsWith('\n'))
            {
                log.AppendLine();
            }

            var stepOk = !outcome.TimedOut && !outcome.Cancelled && outcome.Result.ExitCode == 0;
            steps.Add(new GitHookStep(item.Name, item.Display, false, stepOk, outcome.Result.ExitCode, stepOutput));

            if (outcome.TimedOut)
            {
                timedOut = true;
                failedHook = item.Name;
                failure = $"{item.Display} 超过 {timeoutMs / 1000} 秒还没结束，已终止；暂存区和提交信息都还在，可以直接重试或把超时时间调大。";
                log.AppendLine(failure);
                onLine?.Invoke(failure);
                break;
            }

            if (outcome.Cancelled || cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                failedHook = item.Name;
                failure = $"{item.Display} 已被手动终止；暂存区和提交信息都还在。";
                log.AppendLine(failure);
                onLine?.Invoke(failure);
                break;
            }

            if (!stepOk)
            {
                failedHook = item.Name;
                var tail = stepOutput.Trim();
                if (tail.Length > 400)
                {
                    tail = tail[^400..];
                }

                needsTerminal = LooksLikeInteractiveHook(stepOutput);
                failure = $"{item.Display} 没通过（退出码 {outcome.Result.ExitCode}），提交被拦下；暂存区和提交信息都还在。"
                    + (needsTerminal ? "这个 hook 看起来要交互输入，请在终端里手动执行 git commit。" : string.Empty)
                    + (tail.Length > 0 ? $"最后输出：{tail}" : string.Empty);
                log.AppendLine(failure);
                onLine?.Invoke(failure);
                break;
            }

            var okLine = $"✓ {item.Display} 通过（退出码 0）";
            log.AppendLine(okLine);
            onLine?.Invoke(okLine);
        }

        var logText = log.ToString();
        var logPath = string.Empty;
        try
        {
            logPath = Path.Combine(Path.GetTempPath(), $"gitdesk-hook-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            File.WriteAllText(logPath, logText, new UTF8Encoding(false));
        }
        catch (IOException)
        {
            logPath = string.Empty;
        }

        var allOk = failure.Length == 0 && !cancelled && !timedOut;
        if (allOk)
        {
            var done = "全部 hook 通过，可以提交。";
            log.AppendLine(done);
            onLine?.Invoke(done);
            logText = log.ToString();
        }

        return new GitHookRunResult(allOk, timedOut, cancelled, needsTerminal, failure, logText, logPath, timeoutMs / 1000, failedHook, steps);
    }

    /// <summary>hook 在非交互环境里等输入时会吐这些词，命中就提示用户去终端跑。</summary>
    private static bool LooksLikeInteractiveHook(string output)
    {
        var text = (output ?? string.Empty).ToLowerInvariant();
        return text.Contains("not a terminal", StringComparison.Ordinal)
            || text.Contains("stdin is not", StringComparison.Ordinal)
            || text.Contains("no tty", StringComparison.Ordinal)
            || text.Contains("terminal required", StringComparison.Ordinal)
            || text.Contains("requires input", StringComparison.Ordinal)
            || text.Contains("input()", StringComparison.Ordinal)
            || text.Contains("unexpected end of file", StringComparison.Ordinal);
    }

    /// <summary>按 hook 名找实际文件；Windows 上 hook 常带 .cmd/.bat/.exe/.ps1 后缀。</summary>
    private static string ResolveHookFile(string hooksDir, string name)
    {
        foreach (var candidate in new[] { name, name + ".exe", name + ".cmd", name + ".bat", name + ".ps1", name + ".sh" })
        {
            var path = Path.Combine(hooksDir, candidate);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return string.Empty;
    }

    /// <summary>跑一个 hook：实时按行回调输出，支持超时与取消（kill 整个进程树）。</summary>
    private static HookProcessOutcome RunHookProcess(
        string root,
        string[] arguments,
        int timeoutMs,
        Action<string>? onLine,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var text = new StringBuilder();
        var gate = new object();
        void Append(string? line)
        {
            if (line is null)
            {
                return;
            }

            lock (gate)
            {
                text.AppendLine(line);
            }

            onLine?.Invoke(line);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 git 进程。");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"调用 git 失败，确认已安装 Git 并加入 PATH：{ex.Message}", ex);
        }

        using (process)
        {
            process.OutputDataReceived += (_, e) => Append(e.Data);
            process.ErrorDataReceived += (_, e) => Append(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            try
            {
                // hook 读 stdin 时立刻拿到 EOF，不会挂住整个提交流程。
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // 已经关了，忽略。
            }

            var exited = false;
            var deadline = Environment.TickCount64 + timeoutMs;
            while (true)
            {
                if (process.WaitForExit(100))
                {
                    exited = true;
                    break;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (Environment.TickCount64 > deadline)
                {
                    break;
                }
            }

            var cancelled = !exited && cancellationToken.IsCancellationRequested;
            var timedOut = !exited && !cancelled;

            if (!exited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // 进程已经退出，忽略。
                }

                try
                {
                    process.WaitForExit(2000);
                }
                catch (InvalidOperationException)
                {
                    // 忽略。
                }
            }

            var exitCode = process.HasExited ? process.ExitCode : -1;
            lock (gate)
            {
                return new HookProcessOutcome(new GitResult(exitCode, text.ToString(), string.Empty), timedOut, cancelled);
            }
        }
    }

    /// <summary>COMMIT-09 撤销前的只读描述：有没有 HEAD、是不是已经推上去了、等效命令是什么。</summary>
    public GitUndoCommitResult ReadUndoCommit(string repositoryPath)
    {
        var root = RequireRepositoryRoot(repositoryPath);
        var head = Run(root, "rev-parse", "--verify", "HEAD");
        if (head.ExitCode != 0)
        {
            return new GitUndoCommitResult(false, false, string.Empty, string.Empty, string.Empty, "仓库还没有提交，没有可以撤销的对象。");
        }

        var subject = Run(root, "log", "-1", "--pretty=%h %s").Output.Trim();
        var upstream = Run(root, "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}");
        var upstreamName = upstream.ExitCode == 0 ? upstream.Output.Trim() : string.Empty;
        var pushed = upstreamName.Length > 0
            && Run(root, "merge-base", "--is-ancestor", "HEAD", "@{u}").ExitCode == 0;

        var parent = Run(root, "rev-parse", "--verify", "HEAD~1");
        var command = parent.ExitCode == 0 ? "git reset --soft HEAD~1" : "git update-ref -d HEAD";
        return new GitUndoCommitResult(true, pushed, subject, command, upstreamName, string.Empty);
    }

    /// <summary>
    /// COMMIT-09 撤销最近一次提交并保留改动：有父提交就 reset --soft HEAD~1，
    /// 第一条提交则删掉 HEAD 引用（内容仍留在索引里）。不改工作区。
    /// </summary>
    public GitUndoCommitResult UndoLastCommit(string repositoryPath)
    {
        var info = ReadUndoCommit(repositoryPath);
        if (!info.Ok)
        {
            return info;
        }

        var root = RequireRepositoryRoot(repositoryPath);
        var parent = Run(root, "rev-parse", "--verify", "HEAD~1");
        if (parent.ExitCode == 0)
        {
            var reset = Run(root, "reset", "--soft", "HEAD~1");
            if (reset.ExitCode != 0)
            {
                var reason = reset.Error.Trim();
                return info with { Ok = false, Message = reason.Length == 0 ? "git reset --soft 失败。" : reason };
            }

            return info with { Message = $"已撤销 {info.Subject}，改动都还在暂存区（等效 {info.Command}）。" };
        }

        var drop = Run(root, "update-ref", "-d", "HEAD");
        if (drop.ExitCode != 0)
        {
            var reason = drop.Error.Trim();
            return info with { Ok = false, Message = reason.Length == 0 ? "撤销第一条提交失败。" : reason };
        }

        return info with { Message = $"已撤销第一条提交 {info.Subject}，改动都还在暂存区（等效 {info.Command}）。" };
    }

    /// <summary>把换行统一成 LF 并去掉尾部空白行，其余原样保留（正文缩进属于作者表达）。</summary>
    private static string NormalizeCommitMessage(string? message)
    {
        var text = (message ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        return text.TrimEnd('\n', ' ', '\t');
    }

    /// <summary>提交信息规则：第一行是标题，可带正文；标题必填、单行长度与总长度都设上限。</summary>
    private static void ValidateCommitMessage(string text)
    {
        var lines = text.Split('\n');
        var subject = lines[0].Trim();
        if (subject.Length == 0)
        {
            throw new InvalidOperationException("第一行是提交标题，不能为空。");
        }

        if (subject.Length > 200)
        {
            throw new InvalidOperationException($"提交标题最多 200 个字符（现在 {subject.Length} 个）。");
        }

        if (lines.Length > 40)
        {
            throw new InvalidOperationException($"提交信息最多 40 行（现在 {lines.Length} 行）。");
        }

        if (text.Length > 2000)
        {
            throw new InvalidOperationException($"提交信息最多 2000 个字符（现在 {text.Length} 个）。");
        }
    }

    private void EnsureAmendable(string repositoryPath)
    {
        var block = ReadAmendBlock(repositoryPath);
        if (block.Length > 0)
        {
            throw new InvalidOperationException(block);
        }
    }

    private static void RunIndexCommand(string repositoryPath, params string[] arguments)
    {
        var root = (repositoryPath ?? string.Empty).Trim();
        if (root.Length == 0 || !Directory.Exists(root))
        {
            throw new InvalidOperationException("本地仓库路径无效，先重新打开仓库。");
        }

        var result = Run(root, arguments);
        if (result.ExitCode != 0)
        {
            var message = result.Error.Trim();
            if (message.Length == 0)
            {
                message = result.Output.Trim();
            }

            throw new InvalidOperationException(message.Length == 0 ? "git 操作失败。" : message);
        }
    }

    /// <summary>只接受 git status 给出的仓库内相对路径：拒绝绝对路径、选项前缀与 .. 段。</summary>
    private static string ValidateRelativePath(string relativePath)
    {
        var path = (relativePath ?? string.Empty).Trim();
        if (path.Length == 0)
        {
            throw new InvalidOperationException("没有选中要操作的文件。");
        }

        if (path.StartsWith("-", StringComparison.Ordinal) || Path.IsPathRooted(path))
        {
            throw new InvalidOperationException($"拒绝执行不安全的路径：{path}");
        }

        var segments = path.Replace('\\', '/').Split('/');
        if (segments.Any(s => s.Length == 0 || s == "." || s == ".."))
        {
            throw new InvalidOperationException($"拒绝执行不安全的路径：{path}");
        }

        return path;
    }

    /// <summary>把 diff 文本按行分类，并按 hunk 头推出旧/新两侧行号（优先认文件头与 hunk 头，再判增删）。</summary>
    private static List<GitDiffLine> ParseDiff(string diff)
    {
        var lines = new List<GitDiffLine>();
        if (diff.Length == 0)
        {
            return lines;
        }

        var number = 0;
        var oldLine = 0;
        var newLine = 0;
        var inHunk = false;
        foreach (var raw in diff.Split('\n'))
        {
            var text = raw.TrimEnd('\r');
            number++;
            var kind = ClassifyDiffLine(text);

            if (kind == GitDiffLineKind.Hunk && TryParseHunkHeader(text, out var oldStart, out var newStart))
            {
                oldLine = oldStart;
                newLine = newStart;
                inHunk = true;
                lines.Add(new GitDiffLine(number, text, kind));
                continue;
            }

            if (kind == GitDiffLineKind.Meta)
            {
                // 只有文件头才开始新的一段；`\ No newline at end of file` 这类标记留在 hunk 内，
                // 否则它后面的 +/− 行会丢行号（真实仓库里几乎每个末尾无换行的文件都会遇到）。
                if (text.StartsWith("diff --git", StringComparison.Ordinal))
                {
                    inHunk = false;
                }

                lines.Add(new GitDiffLine(number, text, kind));
                continue;
            }

            if (!inHunk || text.Length == 0)
            {
                lines.Add(new GitDiffLine(number, text, kind));
                continue;
            }

            switch (kind)
            {
                case GitDiffLineKind.Added:
                    lines.Add(new GitDiffLine(number, text, kind) { NewNumber = newLine });
                    newLine++;
                    break;
                case GitDiffLineKind.Removed:
                    lines.Add(new GitDiffLine(number, text, kind) { OldNumber = oldLine });
                    oldLine++;
                    break;
                default:
                    lines.Add(new GitDiffLine(number, text, kind) { OldNumber = oldLine, NewNumber = newLine });
                    oldLine++;
                    newLine++;
                    break;
            }
        }

        // 行号栏交给界面用固定宽度的两列表格排版：不靠空格对齐，字体/缩放怎么变都不会错位。
        return lines;
    }

    /// <summary>解析 <c>@@ -12,7 +12,9 @@</c>，拿到两侧起始行号；格式不认识就返回 false。</summary>
    private static bool TryParseHunkHeader(string text, out int oldStart, out int newStart)
    {
        oldStart = 0;
        newStart = 0;
        var match = Regex.Match(text, @"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@");
        if (!match.Success)
        {
            return false;
        }

        return int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out oldStart)
            && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out newStart);
    }

    private static GitDiffLineKind ClassifyDiffLine(string text)
    {
        if (text.Length == 0)
        {
            return GitDiffLineKind.Context;
        }

        if (text.StartsWith("diff --git", StringComparison.Ordinal)
            || text.StartsWith("index ", StringComparison.Ordinal)
            || text.StartsWith("new file mode", StringComparison.Ordinal)
            || text.StartsWith("deleted file mode", StringComparison.Ordinal)
            || text.StartsWith("old mode", StringComparison.Ordinal)
            || text.StartsWith("new mode", StringComparison.Ordinal)
            || text.StartsWith("similarity index", StringComparison.Ordinal)
            || text.StartsWith("rename from", StringComparison.Ordinal)
            || text.StartsWith("rename to", StringComparison.Ordinal)
            // ---/+++ 是文件头，不能当成删除/新增行。
            || text.StartsWith("--- ", StringComparison.Ordinal)
            || text.StartsWith("+++ ", StringComparison.Ordinal)
            || text.StartsWith("\\ No newline", StringComparison.Ordinal)
            || text.StartsWith("Binary files", StringComparison.Ordinal)
            || text.StartsWith("…（diff 过长", StringComparison.Ordinal))
        {
            return GitDiffLineKind.Meta;
        }

        if (text.StartsWith("@@", StringComparison.Ordinal))
        {
            return GitDiffLineKind.Hunk;
        }

        if (text.StartsWith('+'))
        {
            return GitDiffLineKind.Added;
        }

        if (text.StartsWith('-'))
        {
            return GitDiffLineKind.Removed;
        }

        return GitDiffLineKind.Context;
    }

    /// <summary>把 porcelain 的两位状态码翻成中文；两位里任一位置命中取更显著的那个。</summary>
    private static string LabelFor(string code)
    {
        if (code.Length < 1)
        {
            return "改动";
        }

        return code switch
        {
            "??" => "未跟踪",
            "!!" => "已忽略",
            "AA" or "DD" or "UU" => "冲突",
            _ when code.Contains('R') => "重命名",
            _ when code.Contains('C') => "已复制",
            _ when code.Contains('U') => "冲突",
            _ when code.Contains('A') => "新增",
            _ when code.Contains('D') => "已删除",
            _ when code.Contains('T') => "类型变化",
            _ when code.Contains('M') => "已修改",
            _ => "改动"
        };
    }

    /// <summary>git 在 Windows 上回正斜杠路径，统一成本机分隔符便于显示与比较。</summary>
    private static string NormalizePath(string path)
        => OperatingSystem.IsWindows()
            ? path.Replace('/', Path.DirectorySeparatorChar)
            : path;

    private static GitResult Run(string workingDirectory, params string[] arguments)
    {
        return RunCore(workingDirectory, null, arguments);
    }

    /// <summary>带环境变量的 git 调用（改写中间提交时要复制原作者与作者时间）。</summary>
    private static GitResult RunWithEnv(string workingDirectory, IReadOnlyDictionary<string, string>? environment, params string[] arguments)
    {
        return RunCore(workingDirectory, environment, arguments);
    }

    /// <summary>个别只读操作（逐行 blame）天生比其它命令慢，给一条单独的超时通道，别把默认 10 秒套上去。</summary>
    private static GitResult RunLong(string workingDirectory, int timeoutMs, params string[] arguments)
    {
        return RunCore(workingDirectory, null, arguments, timeoutMs);
    }

    private static GitResult RunCore(string workingDirectory, IReadOnlyDictionary<string, string>? environment, string[] arguments, int timeoutMs = TimeoutMs)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        if (environment is not null)
        {
            foreach (var pair in environment)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 git 进程。");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"调用 git 失败，确认已安装 Git 并加入 PATH：{ex.Message}", ex);
        }

        using (process)
        {
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();

            if (!process.WaitForExit(timeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // 进程已经退出，忽略。
                }

                throw new InvalidOperationException($"git 读取超时（{timeoutMs} ms）：{Path.GetFileName(workingDirectory)}");
            }

            return new GitResult(process.ExitCode, output, error);
        }
    }

    /// <summary>
    /// 可取消的一次 git 调用：token 一取消就 kill 掉整个进程树，专门给“后台搜索、随手能停”的场景用。
    /// 取消后抛 <see cref="OperationCanceledException"/>，由调用方翻译成“已取消”。
    /// </summary>
    private static GitResult RunCancellable(string workingDirectory, string[] arguments, CancellationToken cancellationToken, int timeoutMs)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 git 进程。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException($"调用 git 失败，确认已安装 Git 并加入 PATH：{ex.Message}", ex);
        }

        using (process)
        {
            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // 进程已经退出，忽略。
                }
            });

            var exited = process.WaitForExit(timeoutMs);
            var output = outputTask.GetAwaiter().GetResult();
            var error = errorTask.GetAwaiter().GetResult();

            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            if (!exited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // 进程已经退出，忽略。
                }

                throw new InvalidOperationException($"git 查询超时（{timeoutMs} ms）：{Path.GetFileName(workingDirectory)}");
            }

            return new GitResult(process.ExitCode, output, error);
        }
    }

    /// <summary>把补丁从标准输入喂给 git（`git apply --cached -`）；输出很小，先写后读不会堵。</summary>
    private static GitResult RunWithInput(string workingDirectory, string input, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("无法启动 git 进程。");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"调用 git 失败，确认已安装 Git 并加入 PATH：{ex.Message}", ex);
        }

        using (process)
        {
            process.StandardInput.Write(input);
            process.StandardInput.Close();

            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();

            if (!process.WaitForExit(TimeoutMs))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // 进程已经退出，忽略。
                }

                throw new InvalidOperationException($"git 写入超时（{TimeoutMs} ms）：{Path.GetFileName(workingDirectory)}");
            }

            return new GitResult(process.ExitCode, output, error);
        }
    }

    private readonly record struct GitResult(int ExitCode, string Output, string Error);

    /// <summary>hook 进程的三态：正常退出、超时被 kill、被用户终止。</summary>
    private readonly record struct HookProcessOutcome(GitResult Result, bool TimedOut, bool Cancelled);
}
