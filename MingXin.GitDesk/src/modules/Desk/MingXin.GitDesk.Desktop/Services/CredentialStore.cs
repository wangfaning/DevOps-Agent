using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MingXin.GitDesk.Desktop.Services;

/// <summary>凭据落在哪里：优先 Windows 凭据管理器，失败才降级到本地加密文件。</summary>
public enum GitDeskCredentialBackend
{
    WindowsCredentialManager,
    EncryptedFile
}

/// <summary>
/// 一条远端凭据。只存主机、用户名与“口令 / 令牌”二选一的秘密值；
/// 秘密值只在进程内存与系统凭据库之间流动，不落配置文件、不进日志。
/// </summary>
public sealed record GitDeskCredential(string Host, string UserName, string Kind, string Secret)
{
    public const string TokenKind = "token";
    public const string PasswordKind = "password";

    public bool IsToken => string.Equals(Kind, TokenKind, StringComparison.OrdinalIgnoreCase);

    public string KindText => IsToken ? "个人访问令牌" : "口令";

    /// <summary>给界面看的摘要：永远不含秘密值本身。</summary>
    public string Display => $"{UserName} · {KindText}";
}

/// <summary>凭据库的当前状态：用哪个后端、这个主机失败过几次、还能不能重试。</summary>
public sealed record GitDeskCredentialStatus(
    GitDeskCredentialBackend Backend,
    string BackendText,
    int FailureCount,
    bool RetryBlocked,
    string Hint);

/// <summary>
/// 凭据库：Windows 凭据管理器（advapi32 CredWrite/CredRead/CredDelete/CredEnumerate）优先，
/// 拿不到凭据管理器时降级为按主机分文件的 DPAPI 加密文件（CryptProtectData，绑定当前用户）。
/// 两种后端写进去的都是密文；口令与令牌一律不写进 git config、不写进日志。
/// </summary>
public sealed class GitDeskCredentialStore
{
    public const string TargetPrefix = "gitdesk://";
    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;

    private readonly string _directory;
    private readonly bool _preferWindowsStore;
    private bool _windowsChecked;
    private bool _windowsAvailable;

    public GitDeskCredentialStore(string? directory = null, bool preferWindowsStore = true)
    {
        _preferWindowsStore = preferWindowsStore;
        _directory = directory
            ?? Environment.GetEnvironmentVariable("GITDESK_CRED_DIR")
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GitDesk",
                "credentials");
    }

    /// <summary>本地加密文件的目录（Windows 凭据管理器可用时这里不会有文件）。</summary>
    public string Directory => _directory;

    public GitDeskCredentialBackend Backend => UseWindowsStore()
        ? GitDeskCredentialBackend.WindowsCredentialManager
        : GitDeskCredentialBackend.EncryptedFile;

    public string BackendText => Backend == GitDeskCredentialBackend.WindowsCredentialManager
        ? "Windows 凭据管理器"
        : $"本地加密文件（DPAPI，{ShortDirectory()}）";

    private bool UseWindowsStore()
    {
        if (!_preferWindowsStore)
        {
            return false;
        }

        // 自检与回归一律走文件后端：GITDESK_CRED_BACKEND=file，避免把测试口令写进真实凭据库。
        if (string.Equals(
                Environment.GetEnvironmentVariable("GITDESK_CRED_BACKEND"),
                "file",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (_windowsChecked)
        {
            return _windowsAvailable;
        }

        _windowsChecked = true;
        _windowsAvailable = ProbeWindowsStore();
        return _windowsAvailable;
    }

    private bool ProbeWindowsStore()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        // 探测：读一个一定存在不了的目标名，只要不是“不支持”就认为凭据管理器可用。
        try
        {
            if (CredReadW(TargetPrefix + "gitdesk-probe.invalid", CredTypeGeneric, 0, out var handle))
            {
                CredFree(handle);
                return true;
            }

            var error = Marshal.GetLastWin32Error();
            // 1168 = ERROR_NOT_FOUND，说明 API 本身能用，只是没这条记录。
            return error == 1168;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private string ShortDirectory()
    {
        return GitDeskRedactor.Redact(_directory);
    }

    /// <summary>真正的写法：能进凭据管理器就进凭据管理器，否则写 DPAPI 文件。</summary>
    public GitDeskCredentialBackend Save(GitDeskCredential credential)
    {
        var host = NormalizeHost(credential.Host);
        if (host.Length == 0)
        {
            throw new ArgumentException("主机不能为空。", nameof(credential));
        }

        if (string.IsNullOrEmpty(credential.Secret))
        {
            throw new ArgumentException("口令或令牌不能为空。", nameof(credential));
        }

        var normalized = credential with { Host = host };

        if (UseWindowsStore() && TryWriteWindows(normalized))
        {
            // 曾经降级写到文件里的旧凭据要清掉，避免两份不一致。
            TryDeleteFile(host);
            return GitDeskCredentialBackend.WindowsCredentialManager;
        }

        WriteFile(normalized);
        return GitDeskCredentialBackend.EncryptedFile;
    }

    public GitDeskCredential? Load(string host)
    {
        var normalized = NormalizeHost(host);
        if (normalized.Length == 0)
        {
            return null;
        }

        if (UseWindowsStore())
        {
            var fromWindows = TryReadWindows(normalized);
            if (fromWindows is not null)
            {
                return fromWindows;
            }
        }

        return ReadFile(normalized);
    }

    public bool Delete(string host)
    {
        var normalized = NormalizeHost(host);
        if (normalized.Length == 0)
        {
            return false;
        }

        var removed = false;
        if (UseWindowsStore())
        {
            removed |= CredDeleteW(TargetPrefix + normalized, CredTypeGeneric, 0);
        }

        removed |= TryDeleteFile(normalized);
        return removed;
    }

    /// <summary>列出已保存的凭据（只有主机与用户名，没有秘密值）。</summary>
    public IReadOnlyList<GitDeskCredential> List()
    {
        var result = new List<GitDeskCredential>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (UseWindowsStore())
        {
            foreach (var item in EnumerateWindows())
            {
                if (seen.Add(item.Host))
                {
                    result.Add(item);
                }
            }
        }

        foreach (var item in EnumerateFiles())
        {
            if (seen.Add(item.Host))
            {
                result.Add(item);
            }
        }

        return result.OrderBy(item => item.Host, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>把 `https://user:token@host/x.git`、`git@host:repo` 之类统一成主机名。</summary>
    public static string NormalizeHost(string? hostOrUrl)
    {
        var text = (hostOrUrl ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return string.Empty;
        }

        if (text.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri))
            {
                return string.Empty;
            }

            return uri.Host.ToLowerInvariant();
        }

        // scp 风格：git@github.com:owner/repo.git
        var at = text.IndexOf('@');
        if (at >= 0)
        {
            text = text[(at + 1)..];
        }

        var colon = text.IndexOf(':');
        if (colon > 0)
        {
            text = text[..colon];
        }

        var slash = text.IndexOf('/');
        if (slash > 0)
        {
            text = text[..slash];
        }

        return text.Trim().ToLowerInvariant();
    }

    // ---------- Windows 凭据管理器 ----------

    private static bool TryWriteWindows(GitDeskCredential credential)
    {
        var secretBytes = Encoding.Unicode.GetBytes(credential.Secret);
        var targetPtr = Marshal.StringToHGlobalUni(TargetPrefix + credential.Host);
        var userPtr = Marshal.StringToHGlobalUni(credential.UserName);
        var commentPtr = Marshal.StringToHGlobalUni($"GitDesk {credential.KindText}");
        var blobPtr = Marshal.AllocHGlobal(secretBytes.Length);

        try
        {
            Marshal.Copy(secretBytes, 0, blobPtr, secretBytes.Length);
            var native = new CREDENTIALW
            {
                Type = CredTypeGeneric,
                TargetName = targetPtr,
                Comment = commentPtr,
                CredentialBlobSize = (uint)secretBytes.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                UserName = userPtr
            };

            return CredWriteW(ref native, 0);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(targetPtr);
            Marshal.FreeHGlobal(userPtr);
            Marshal.FreeHGlobal(commentPtr);
            Marshal.FreeHGlobal(blobPtr);
        }
    }

    private static GitDeskCredential? TryReadWindows(string host)
    {
        try
        {
            if (!CredReadW(TargetPrefix + host, CredTypeGeneric, 0, out var handle) || handle == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var native = Marshal.PtrToStructure<CREDENTIALW>(handle);
                var userName = native.UserName == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(native.UserName) ?? string.Empty;
                var secret = string.Empty;
                if (native.CredentialBlob != IntPtr.Zero && native.CredentialBlobSize > 0)
                {
                    var bytes = new byte[native.CredentialBlobSize];
                    Marshal.Copy(native.CredentialBlob, bytes, 0, bytes.Length);
                    secret = Encoding.Unicode.GetString(bytes);
                }

                if (secret.Length == 0)
                {
                    return null;
                }

                return new GitDeskCredential(host, userName, GitDeskCredential.TokenKind, secret);
            }
            finally
            {
                CredFree(handle);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    private static IEnumerable<GitDeskCredential> EnumerateWindows()
    {
        var results = new List<GitDeskCredential>();
        IntPtr handle = IntPtr.Zero;
        uint count = 0;

        try
        {
            if (!CredEnumerateW(TargetPrefix + "*", 0, out count, out handle) || handle == IntPtr.Zero)
            {
                return results;
            }

            for (var index = 0; index < count; index++)
            {
                var entryPtr = Marshal.ReadIntPtr(handle, index * IntPtr.Size);
                if (entryPtr == IntPtr.Zero)
                {
                    continue;
                }

                var native = Marshal.PtrToStructure<CREDENTIALW>(entryPtr);
                var target = native.TargetName == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(native.TargetName) ?? string.Empty;
                var userName = native.UserName == IntPtr.Zero ? string.Empty : Marshal.PtrToStringUni(native.UserName) ?? string.Empty;
                if (!target.StartsWith(TargetPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var host = target[TargetPrefix.Length..];
                results.Add(new GitDeskCredential(host, userName, GitDeskCredential.TokenKind, string.Empty));
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return results;
        }
        finally
        {
            if (handle != IntPtr.Zero)
            {
                CredFree(handle);
            }
        }

        return results;
    }

    // ---------- 本地加密文件（DPAPI）----------

    private string FilePathFor(string host)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(host))).ToLowerInvariant();
        return Path.Combine(_directory, hash[..32] + ".cred");
    }

    private void WriteFile(GitDeskCredential credential)
    {
        System.IO.Directory.CreateDirectory(_directory);
        var payload = JsonSerializer.Serialize(new CredentialFile(
            credential.Host,
            credential.UserName,
            credential.Kind,
            credential.Secret));
        var protectedBytes = Protect(Encoding.UTF8.GetBytes(payload));
        File.WriteAllBytes(FilePathFor(credential.Host), protectedBytes);
    }

    private GitDeskCredential? ReadFile(string host)
    {
        var path = FilePathFor(host);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var plain = Unprotect(File.ReadAllBytes(path));
            if (plain.Length == 0)
            {
                return null;
            }

            var record = JsonSerializer.Deserialize<CredentialFile>(Encoding.UTF8.GetString(plain));
            if (record is null || string.IsNullOrEmpty(record.Secret))
            {
                return null;
            }

            return new GitDeskCredential(record.Host, record.UserName, record.Kind, record.Secret);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
        {
            return null;
        }
    }

    private bool TryDeleteFile(string host)
    {
        var path = FilePathFor(host);
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private IEnumerable<GitDeskCredential> EnumerateFiles()
    {
        var results = new List<GitDeskCredential>();
        if (!System.IO.Directory.Exists(_directory))
        {
            return results;
        }

        foreach (var path in System.IO.Directory.EnumerateFiles(_directory, "*.cred"))
        {
            try
            {
                var plain = Unprotect(File.ReadAllBytes(path));
                if (plain.Length == 0)
                {
                    continue;
                }

                var record = JsonSerializer.Deserialize<CredentialFile>(Encoding.UTF8.GetString(plain));
                if (record is null)
                {
                    continue;
                }

                results.Add(new GitDeskCredential(record.Host, record.UserName, record.Kind, string.Empty));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
            {
                // 解不开的文件直接跳过：可能换了用户或换了机器。
            }
        }

        return results;
    }

    private static byte[] Protect(byte[] plain)
    {
        if (!OperatingSystem.IsWindows())
        {
            // 非 Windows 上没有 DPAPI：用当前用户目录下的密钥做 AES-GCM，仍是密文，不是明文。
            return ProtectWithLocalKey(plain);
        }

        var input = ToBlob(plain);
        try
        {
            if (!CryptProtectData(ref input, "GitDesk", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var output))
            {
                throw new CryptographicException("DPAPI 加密失败：" + Marshal.GetLastWin32Error());
            }

            try
            {
                return FromBlob(output);
            }
            finally
            {
                if (output.pbData != IntPtr.Zero)
                {
                    LocalFree(output.pbData);
                }
            }
        }
        finally
        {
            if (input.pbData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(input.pbData);
            }
        }
    }

    private static byte[] Unprotect(byte[] cipher)
    {
        if (!OperatingSystem.IsWindows())
        {
            return UnprotectWithLocalKey(cipher);
        }

        var input = ToBlob(cipher);
        try
        {
            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var output))
            {
                return [];
            }

            try
            {
                return FromBlob(output);
            }
            finally
            {
                if (output.pbData != IntPtr.Zero)
                {
                    LocalFree(output.pbData);
                }
            }
        }
        finally
        {
            if (input.pbData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(input.pbData);
            }
        }
    }

    private static byte[] ProtectWithLocalKey(byte[] plain)
    {
        var key = LocalKey();
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return [.. nonce, .. tag, .. cipher];
    }

    private static byte[] UnprotectWithLocalKey(byte[] payload)
    {
        if (payload.Length < 29)
        {
            return [];
        }

        var key = LocalKey();
        var nonce = payload[..12];
        var tag = payload[12..28];
        var cipher = payload[28..];
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }

    private static byte[] LocalKey()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GitDesk",
            "credentials.key");
        if (File.Exists(path))
        {
            var existing = File.ReadAllBytes(path);
            if (existing.Length == 32)
            {
                return existing;
            }
        }

        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(path, key);
        return key;
    }

    private static DATA_BLOB ToBlob(byte[] data)
    {
        var pointer = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, pointer, data.Length);
        return new DATA_BLOB { cbData = data.Length, pbData = pointer };
    }

    private static byte[] FromBlob(DATA_BLOB blob)
    {
        if (blob.pbData == IntPtr.Zero || blob.cbData <= 0)
        {
            return [];
        }

        var bytes = new byte[blob.cbData];
        Marshal.Copy(blob.pbData, bytes, 0, blob.cbData);
        return bytes;
    }

    private sealed record CredentialFile(string Host, string UserName, string Kind, string Secret);

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIALW
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(ref CREDENTIALW credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(string targetName, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(string targetName, uint type, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredEnumerateW(string filter, uint flags, out uint count, out IntPtr credentials);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);

    [DllImport("crypt32.dll", EntryPoint = "CryptProtectData", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB dataIn,
        string description,
        IntPtr entropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DATA_BLOB dataOut);

    [DllImport("crypt32.dll", EntryPoint = "CryptUnprotectData", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB dataIn,
        IntPtr description,
        IntPtr entropy,
        IntPtr reserved,
        IntPtr prompt,
        int flags,
        out DATA_BLOB dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);
}

/// <summary>
/// 同一凭据连续失败计数：到 3 次就停止自动重试，避免企业环境里把账号刷锁。
/// 计数按主机存放，成功一次即清零。
/// </summary>
public sealed class GitDeskCredentialGuard
{
    public const int MaxFailuresBeforeStop = 3;

    private readonly string _statePath;
    private Dictionary<string, int> _counts;

    public GitDeskCredentialGuard(string? statePath = null)
    {
        _statePath = statePath
            ?? Environment.GetEnvironmentVariable("GITDESK_CRED_STATE")
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GitDesk",
                "credential-attempts.json");
        _counts = LoadCounts();
    }

    public string StatePath => _statePath;

    public int FailureCount(string host)
    {
        var key = GitDeskCredentialStore.NormalizeHost(host);
        return key.Length > 0 && _counts.TryGetValue(key, out var count) ? count : 0;
    }

    /// <summary>是否还允许自动重试：失败次数没到上限才可以。</summary>
    public bool ShouldStopRetrying(string host) => FailureCount(host) >= MaxFailuresBeforeStop;

    public int RecordFailure(string host)
    {
        var key = GitDeskCredentialStore.NormalizeHost(host);
        if (key.Length == 0)
        {
            return 0;
        }

        _counts.TryGetValue(key, out var count);
        count++;
        _counts[key] = count;
        Save();
        return count;
    }

    public void RecordSuccess(string host)
    {
        var key = GitDeskCredentialStore.NormalizeHost(host);
        if (key.Length == 0)
        {
            return;
        }

        if (_counts.Remove(key))
        {
            Save();
        }
    }

    public void Reset(string host)
    {
        var key = GitDeskCredentialStore.NormalizeHost(host);
        if (key.Length > 0 && _counts.Remove(key))
        {
            Save();
        }
    }

    public void ResetAll()
    {
        _counts.Clear();
        Save();
    }

    public string Describe(string host)
    {
        var count = FailureCount(host);
        if (count == 0)
        {
            return "这条凭据最近没有失败记录。";
        }

        return ShouldStopRetrying(host)
            ? $"这条凭据已连续失败 {count} 次，自动重试已停止；先更新凭据再手动重试，避免账号被锁。"
            : $"这条凭据已连续失败 {count} 次；到 {MaxFailuresBeforeStop} 次会停止自动重试。";
    }

    private Dictionary<string, int> LoadCounts()
    {
        try
        {
            if (!File.Exists(_statePath))
            {
                return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            }

            var parsed = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(_statePath));
            return parsed is null
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_statePath);
            if (!string.IsNullOrEmpty(directory))
            {
                System.IO.Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_statePath, JsonSerializer.Serialize(_counts, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 计数写不下去不该影响主流程。
        }
    }
}