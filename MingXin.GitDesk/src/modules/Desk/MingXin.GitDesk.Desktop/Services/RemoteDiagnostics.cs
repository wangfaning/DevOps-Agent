using System.Text.RegularExpressions;

namespace MingXin.GitDesk.Desktop.Services;

/// <summary>
/// 远端失败的类型。分类的目的不是给错误改名，而是决定“能不能重试、该让用户改哪里”。
/// </summary>
public enum GitDeskRemoteFailureKind
{
    None,
    Auth,
    Permission,
    Network,
    Certificate,
    Proxy,
    RepositoryMissing,
    Timeout,
    Lfs,

    /// <summary>非快进被拒：远端有本地没有的提交，普通推送被拒。不是故障，是护栏。</summary>
    Rejected,

    /// <summary>--force-with-lease 租约过期：远端在本地抓取之后又动了，所以拒绝覆盖。</summary>
    LeaseStale,
    Unknown
}

/// <summary>
/// 一次远端失败的诊断结论：类别、一句话原因、可执行建议、能不能自动重试、是否处于离线态。
/// Detail 里保留脱敏后的 git 原文首行，够定位问题又不带凭据。
/// </summary>
public sealed record GitDeskRemoteDiagnosis(
    GitDeskRemoteFailureKind Kind,
    string Title,
    string Suggestion,
    bool CanRetry,
    bool IsOffline,
    string Detail)
{
    public static GitDeskRemoteDiagnosis None { get; } =
        new(GitDeskRemoteFailureKind.None, "没有失败", string.Empty, false, false, string.Empty);

    public bool IsCredentialProblem => Kind is GitDeskRemoteFailureKind.Auth or GitDeskRemoteFailureKind.Permission;

    /// <summary>给状态行用的一句话：先说要改什么，再给原文。</summary>
    public string Summary
    {
        get
        {
            if (Kind == GitDeskRemoteFailureKind.None)
            {
                return string.Empty;
            }

            var head = string.IsNullOrEmpty(Suggestion) ? Title : $"{Title}：{Suggestion}";
            return Detail.Length == 0 ? head : $"{head}｜{Detail}";
        }
    }
}

/// <summary>
/// 把 git 的远端报错翻成类别 + 建议。顺序敏感：先认认证与证书，再认代理与网络，
/// 最后才用“not found”兜底，否则 404 与凭据失效会互相吃掉。
/// </summary>
public static class GitDeskRemoteDiagnoser
{
    private static readonly Regex CredentialInUrl = new(@"(?<scheme>[a-zA-Z][a-zA-Z0-9+.-]*)://[^/@\s]+@", RegexOptions.Compiled);

    public static GitDeskRemoteDiagnosis Classify(string? output, int exitCode, bool timedOut = false)
    {
        if (exitCode == 0)
        {
            return GitDeskRemoteDiagnosis.None;
        }

        var raw = (output ?? string.Empty).Trim();
        var text = raw.ToLowerInvariant();
        var detail = FirstLine(raw);

        if (timedOut || exitCode == -1 || text.Contains("timed out", StringComparison.Ordinal) || text.Contains("timeout", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.Timeout,
                "连接超时",
                "先确认能打开远端首页；仍慢就换 HTTPS/SSH 另一条协议，或检查代理。可以直接重试。",
                true,
                true,
                detail);
        }

        if (text.Contains("ssl certificate problem", StringComparison.Ordinal)
            || text.Contains("certificate verify failed", StringComparison.Ordinal)
            || text.Contains("unable to get local issuer certificate", StringComparison.Ordinal)
            || text.Contains("schannel", StringComparison.Ordinal)
            || text.Contains("self signed certificate", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.Certificate,
                "证书不受信任",
                "企业自签证书要逐个主机确认后加例外；不要用全局关闭校验的办法。重试前先修证书链。",
                false,
                false,
                detail);
        }

        if (text.Contains("proxy", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.Proxy,
                "代理出错",
                "显式配置的代理优先于系统代理；确认 http.proxy 与 no_proxy 后重试。",
                true,
                false,
                detail);
        }

        if (text.Contains("permission denied (publickey", StringComparison.Ordinal)
            || text.Contains("permission to ", StringComparison.Ordinal)
            || text.Contains("403", StringComparison.Ordinal)
            || text.Contains("access denied", StringComparison.Ordinal)
            || text.Contains("write access to repository not granted", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.Permission,
                "账号没有这个仓库的写权限",
                "确认账号在读/写成员里，或换成有权限的凭据；这不是网络问题，重试没有用。",
                false,
                false,
                detail);
        }

        if (text.Contains("authentication failed", StringComparison.Ordinal)
            || text.Contains("could not read username", StringComparison.Ordinal)
            || text.Contains("could not read password", StringComparison.Ordinal)
            || text.Contains("terminal prompts disabled", StringComparison.Ordinal)
            || text.Contains("invalid username or password", StringComparison.Ordinal)
            || text.Contains("401", StringComparison.Ordinal)
            || text.Contains("permission denied", StringComparison.Ordinal)
            || text.Contains("host key verification failed", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.Auth,
                "认证没通过",
                "在“远端凭据”里更新用户名与令牌；连续失败 3 次会停止自动重试，避免账号被锁。",
                false,
                false,
                detail);
        }

        if (text.Contains("lfs", StringComparison.Ordinal) || text.Contains("smudge filter", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.Lfs,
                "LFS 传输失败",
                "普通对象已经推完，只是 LFS 没传上去；装好 git-lfs 后单独重试一次 push。",
                true,
                false,
                detail);
        }

        // 两类“被拒”要在网络类之前判定：推送被拒的原文里也可能带 unable to access 之类的字眼。
        if (text.Contains("stale info", StringComparison.Ordinal)
            || text.Contains("force-with-lease", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.LeaseStale,
                "lease 校验不通过（远端在此期间有新提交）",
                "先抓取看远端新增了什么，再决定要不要改写；这次已停止，本地和远端都没动。",
                false,
                false,
                detail);
        }

        if (text.Contains("non-fast-forward", StringComparison.Ordinal)
            || text.Contains("fetch first", StringComparison.Ordinal)
            || text.Contains("failed to push some refs", StringComparison.Ordinal)
            || text.Contains("[rejected]", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.Rejected,
                "远端有更新的提交（非快进被拒）",
                "先抓取再合并或变基，然后重新推送；不要用 --force 覆盖远端历史。",
                false,
                false,
                detail);
        }

        if (text.Contains("could not resolve host", StringComparison.Ordinal)
            || text.Contains("network is unreachable", StringComparison.Ordinal)
            || text.Contains("failed to connect", StringComparison.Ordinal)
            || text.Contains("connection refused", StringComparison.Ordinal)
            || text.Contains("connection reset", StringComparison.Ordinal)
            || text.Contains("early eof", StringComparison.Ordinal)
            || text.Contains("rpc failed", StringComparison.Ordinal)
            || text.Contains("unable to access", StringComparison.Ordinal)
            || text.Contains("the remote end hung up", StringComparison.Ordinal)
            || text.Contains("broken pipe", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.Network,
                "网络不通或连接中断",
                "检查地址、VPN 或公司网络；部分传输失败可以直接重试，抓取是幂等的。",
                true,
                true,
                detail);
        }

        if (text.Contains("repository not found", StringComparison.Ordinal)
            || text.Contains("does not appear to be a git repository", StringComparison.Ordinal)
            || text.Contains("not found", StringComparison.Ordinal)
            || text.Contains("no such file or directory", StringComparison.Ordinal))
        {
            return new GitDeskRemoteDiagnosis(
                GitDeskRemoteFailureKind.RepositoryMissing,
                "远端仓库不存在或地址写错了",
                "核对地址大小写与路径；私有仓库被隐藏时也会报 not found，先确认账号可见。",
                false,
                false,
                detail);
        }

        return new GitDeskRemoteDiagnosis(
            GitDeskRemoteFailureKind.Unknown,
            "连接失败",
            "可以直接重试一次；连续失败就导出诊断包看完整日志。",
            true,
            false,
            detail);
    }

    /// <summary>
    /// 失败之后检查有没有留下锁文件。只报告不删：删别人的 index.lock 比留着一个锁更危险。
    /// </summary>
    public static IReadOnlyList<string> FindLeftoverLocks(string? repositoryRoot)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(repositoryRoot))
        {
            return result;
        }

        var gitDir = Path.Combine(repositoryRoot, ".git");
        if (!Directory.Exists(gitDir))
        {
            // 可能本身就是 bare 仓库。
            gitDir = repositoryRoot;
        }

        foreach (var name in new[] { "index.lock", "HEAD.lock", "config.lock", "shallow.lock", "ORIG_HEAD.lock" })
        {
            var path = Path.Combine(gitDir, name);
            if (File.Exists(path))
            {
                result.Add(name);
            }
        }

        var refsDir = Path.Combine(gitDir, "refs");
        if (Directory.Exists(refsDir))
        {
            try
            {
                foreach (var path in Directory.EnumerateFiles(refsDir, "*.lock", SearchOption.AllDirectories))
                {
                    result.Add(Path.GetRelativePath(gitDir, path).Replace('\\', '/'));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 枚举失败就当没锁，不阻断主流程。
            }
        }

        return result;
    }

    private static string FirstLine(string raw)
    {
        if (raw.Length == 0)
        {
            return string.Empty;
        }

        var line = raw.Split('\n').Select(item => item.Trim()).FirstOrDefault(item => item.Length > 0) ?? string.Empty;

        // 远端地址里万一带了凭据，原文也不能带出去。
        line = CredentialInUrl.Replace(line, "${scheme}://***@");
        return line.Length > 220 ? line[..220] + "…" : line;
    }
}