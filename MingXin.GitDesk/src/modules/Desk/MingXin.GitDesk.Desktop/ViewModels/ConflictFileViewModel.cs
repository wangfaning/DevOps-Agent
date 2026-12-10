using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MingXin.GitDesk.Desktop.Services;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>合并冲突里的一行：文件名、状态码说明，加上“查看 / 用我的 / 用对方的”三个命令。</summary>
public sealed partial class ConflictFileViewModel : ObservableObject
{
    private readonly Action<ConflictFileViewModel> _preview;
    private readonly Action<ConflictFileViewModel, bool> _resolve;

    public ConflictFileViewModel(
        LocalGitService.GitConflictedFile file,
        Action<ConflictFileViewModel> preview,
        Action<ConflictFileViewModel, bool> resolve)
    {
        Path = file.Path;
        Code = file.Code;
        _preview = preview;
        _resolve = resolve;
        PreviewCommand = new RelayCommand(() => _preview(this));
        UseOursCommand = new RelayCommand(() => _resolve(this, true));
        UseTheirsCommand = new RelayCommand(() => _resolve(this, false));
    }

    public string Path { get; }
    public string Code { get; }

    /// <summary>把 git 的两字母状态翻成一句人话，避免用户去查文档。</summary>
    public string CodeText => Code switch
    {
        "UU" => "双方都改",
        "AA" => "双方都新增",
        "DD" => "双方都删除",
        "DU" => "本地删 / 远端改",
        "UD" => "本地改 / 远端删",
        "AU" => "本地新增 / 远端改",
        "UA" => "本地改 / 远端新增",
        _ => Code,
    };

    public IRelayCommand PreviewCommand { get; }
    public IRelayCommand UseOursCommand { get; }
    public IRelayCommand UseTheirsCommand { get; }

    [ObservableProperty] private bool _isPreviewing;
}
