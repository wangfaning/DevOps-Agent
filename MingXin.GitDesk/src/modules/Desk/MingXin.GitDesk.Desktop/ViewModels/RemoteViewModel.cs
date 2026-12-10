using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MingXin.GitDesk.Desktop.Services;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// 一条远端：只展示脱敏后的地址；“测试连接”走只读的 `git ls-remote`，不改任何引用。
/// 结果分四类（认证失败 / 主机指纹 / 网络 / 仓库不存在），由服务层分类后回填到这里。
/// </summary>
public sealed partial class RemoteViewModel : ObservableObject
{
    private readonly Action<RemoteViewModel> _test;
    private readonly Action<RemoteViewModel> _fetch;

    public RemoteViewModel(LocalGitService.GitRemoteInfo remote, Action<RemoteViewModel> test, Action<RemoteViewModel> fetch)
    {
        Remote = remote;
        _test = test;
        _fetch = fetch;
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

    public string TestLabel => IsProbing ? "测试中…" : "测试连接";

    public string FetchLabel => IsFetching ? "抓取中…" : "抓取";

    public bool IsBusy => IsProbing || IsFetching;

    [RelayCommand]
    private void Test() => _test(this);

    [RelayCommand]
    private void Fetch() => _fetch(this);

    public void ApplyProbe(LocalGitService.GitRemoteProbe probe)
    {
        IsProbeOk = probe.Ok;
        ProbeText = probe.Message;
        HasProbeText = probe.Message.Length > 0;
    }

    public void ApplyFetch(LocalGitService.GitFetchResult result)
    {
        FetchText = result.Message;
        HasFetchText = result.Message.Length > 0;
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
}
