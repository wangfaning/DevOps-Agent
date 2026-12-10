using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MingXin.GitDesk.Desktop.Services;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// 一条远端：只展示脱敏后的地址；“测试连接”走只读的 `git ls-remote`，不改任何引用。
/// 失败时除了原文，还带一份诊断（类别 / 能不能重试 / 该改哪里），并提供后台重试与诊断包入口。
/// </summary>
public sealed partial class RemoteViewModel : ObservableObject
{
    private readonly Action<RemoteViewModel> _test;
    private readonly Action<RemoteViewModel> _fetch;
    private readonly Action<RemoteViewModel> _credentials;
    private readonly Action<RemoteViewModel> _retry;
    private readonly Action<RemoteViewModel> _diagnostics;

    public RemoteViewModel(
        LocalGitService.GitRemoteInfo remote,
        Action<RemoteViewModel> test,
        Action<RemoteViewModel> fetch,
        Action<RemoteViewModel>? credentials = null,
        Action<RemoteViewModel>? retry = null,
        Action<RemoteViewModel>? diagnostics = null)
    {
        Remote = remote;
        _test = test;
        _fetch = fetch;
        _credentials = credentials ?? (_ => { });
        _retry = retry ?? (_ => { });
        _diagnostics = diagnostics ?? (_ => { });
        Name = remote.Name;
        UrlText = LocalGitService.RedactUrl(remote.FetchUrl);
        PushUrlText = LocalGitService.RedactUrl(remote.PushUrl);
        HasDistinctPushUrl = PushUrlText.Length > 0 && !string.Equals(PushUrlText, UrlText, StringComparison.Ordinal);
    }

    public LocalGitService.GitRemoteInfo Remote { get; }

    public string Name { get; }

    /// <summary>拉取地址（已脱敏）：URL 里的“用户:令牌@”整段变成 `***@`。</summary>
    public string UrlText { get; }

    /// <summary>推送地址（已脱敏）；与拉取地址不同时单独显示。</summary>
    public string PushUrlText { get; }

    public bool HasDistinctPushUrl { get; }

    public string PushUrlLine => $"推送 {PushUrlText}";

    [ObservableProperty] private string _probeText = string.Empty;
    [ObservableProperty] private bool _hasProbeText;
    [ObservableProperty] private bool _isProbeOk;
    [ObservableProperty] private bool _isProbing;

    [ObservableProperty] private string _fetchText = string.Empty;
    [ObservableProperty] private bool _hasFetchText;
    [ObservableProperty] private bool _isFetching;

    /// <summary>诊断一句话：类别 + 建议 + 原文首行；成功时清空。</summary>
    [ObservableProperty] private string _diagnosisText = string.Empty;
    [ObservableProperty] private bool _hasDiagnosis;
    [ObservableProperty] private bool _canRetry;

    /// <summary>同一凭据的失败计数提示；成功一次就消失。</summary>
    [ObservableProperty] private string _credentialGuardText = string.Empty;
    [ObservableProperty] private bool _hasCredentialGuardText;

    /// <summary>失败后残留的锁文件提示（只报告，不自动删）。</summary>
    [ObservableProperty] private string _lockWarningText = string.Empty;
    [ObservableProperty] private bool _hasLockWarning;

    [ObservableProperty] private bool _isRetrying;
    [ObservableProperty] private string _retryText = string.Empty;
    [ObservableProperty] private bool _hasRetryText;

    public string TestLabel => IsProbing ? "测试中…" : "测试连接";

    public string FetchLabel => IsFetching ? "抓取中…" : "抓取";

    public string RetryLabel => IsRetrying ? "重试中…" : "后台重试";

    public bool IsBusy => IsProbing || IsFetching || IsRetrying;

    [RelayCommand]
    private void Test() => _test(this);

    [RelayCommand]
    private void Fetch() => _fetch(this);

    [RelayCommand]
    private void Credentials() => _credentials(this);

    [RelayCommand]
    private void Retry() => _retry(this);

    [RelayCommand]
    private void Diagnostics() => _diagnostics(this);

    public void ApplyProbe(LocalGitService.GitRemoteProbe probe)
    {
        IsProbeOk = probe.Ok;
        ProbeText = probe.Message;
        HasProbeText = probe.Message.Length > 0;
        ApplyDiagnosis(probe.Ok ? null : probe.Diagnosis);
    }

    public void ApplyFetch(LocalGitService.GitFetchResult result)
    {
        FetchText = result.Message;
        HasFetchText = result.Message.Length > 0;
        ApplyDiagnosis(result.Ok ? null : result.Diagnosis);
    }

    public void ApplyRetry(LocalGitService.GitFetchRetryResult retry)
    {
        RetryText = retry.AttemptLog.Count == 0
            ? string.Empty
            : $"重试记录：{string.Join("；", retry.AttemptLog)}";
        HasRetryText = RetryText.Length > 0;
    }

    public void ApplyCredentialGuardHint(string text, int failureCount)
    {
        CredentialGuardText = failureCount > 0 ? text : string.Empty;
        HasCredentialGuardText = failureCount > 0 && text.Length > 0;
    }

    public void ApplyLockWarning(string text)
    {
        LockWarningText = text;
        HasLockWarning = text.Length > 0;
    }

    private void ApplyDiagnosis(GitDeskRemoteDiagnosis? diagnosis)
    {
        if (diagnosis is null || diagnosis.Kind == GitDeskRemoteFailureKind.None)
        {
            DiagnosisText = string.Empty;
            HasDiagnosis = false;
            CanRetry = false;
            return;
        }

        DiagnosisText = diagnosis.Summary;
        HasDiagnosis = true;
        CanRetry = diagnosis.CanRetry;
    }

    partial void OnIsProbingChanged(bool value)
    {
        OnPropertyChanged(nameof(TestLabel));
        OnPropertyChanged(nameof(IsBusy));
    }

    partial void OnIsFetchingChanged(bool value)
    {
        OnPropertyChanged(nameof(FetchLabel));
        OnPropertyChanged(nameof(IsBusy));
    }

    partial void OnIsRetryingChanged(bool value)
    {
        OnPropertyChanged(nameof(RetryLabel));
        OnPropertyChanged(nameof(IsBusy));
    }
}