using CommunityToolkit.Mvvm.Input;
using MingXin.GitDesk.Desktop.Services;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// 改动清单的一行：状态标签、路径、逐文件增删，以及单文件的暂存/取消暂存/撤销改动操作。
/// 每行自带命令，模板不必跨层取父级 DataContext；撤销只发起请求，确认框由主视图负责。
/// </summary>
public sealed class RepositoryFileViewModel
{
    public RepositoryFileViewModel(
        GitFileStatus file,
        Action<RepositoryFileViewModel> openDiff,
        Action<RepositoryFileViewModel> stage,
        Action<RepositoryFileViewModel> unstage,
        Action<RepositoryFileViewModel> discard,
        Action<RepositoryFileViewModel> restoreRename)
    {
        File = file;
        OpenDiffCommand = new RelayCommand(() => openDiff(this));
        StageCommand = new RelayCommand(() => stage(this));
        UnstageCommand = new RelayCommand(() => unstage(this));
        DiscardCommand = new RelayCommand(() => discard(this));
        RestoreRenameCommand = new RelayCommand(() => restoreRename(this));
    }

    public GitFileStatus File { get; }

    public string Code => File.Code;

    public string Label => File.Label;

    public string Path => File.Path;

    /// <summary>列表里显示的名称：重命名写成“新路径（原 旧路径）”。</summary>
    public string PathText => File.PathText;

    public string StatText => File.StatText;

    /// <summary>点文件名看这个文件的差异（只读）。</summary>
    public RelayCommand OpenDiffCommand { get; }

    public RelayCommand StageCommand { get; }

    public RelayCommand UnstageCommand { get; }

    /// <summary>只发起撤销请求：弹确认框由主视图处理，确认后才真正 restore。</summary>
    public RelayCommand DiscardCommand { get; }

    /// <summary>只发起“还原旧名”请求：重命名会动工作区文件名，同样先过确认框。</summary>
    public RelayCommand RestoreRenameCommand { get; }

    /// <summary>还有工作区改动可进索引（含未跟踪的新文件）。</summary>
    public bool CanStage => File.CanStage;

    /// <summary>索引里有改动可退回工作区。</summary>
    public bool CanUnstage => File.CanUnstage;

    /// <summary>已跟踪文件的工作区改动可丢弃；未跟踪文件不开放。</summary>
    public bool CanDiscard => File.CanDiscard;

    /// <summary>先给“暂存”；暂存后刷新，同一行会变成“取消暂存”。</summary>
    public bool ShowStage => File.CanStage;

    public bool ShowUnstage => !File.CanStage && File.CanUnstage;

    public bool ShowDiscard => File.CanDiscard;

    /// <summary>索引侧的重命名：给“还原旧名”，不给“撤销改动”（那会把改名拆成删除 + 未跟踪）。</summary>
    public bool ShowRestoreRename => File.CanRestoreRename;

    /// <summary>“还原旧名”的悬停说明：工作区侧改名不进索引，跟索引侧的说法不一样。</summary>
    public string RestoreRenameTip => !File.IsWorktreeRename
        ? "把文件名改回旧名，并撤掉索引里的改名"
        : File.RenameSimilarity > 0
            ? $"把文件名改回旧名（内容也改过，相似度 {File.RenameSimilarity}%；这次改名还没进索引）"
            : "把文件名改回旧名（这次改名还没进索引，索引不会动）";
}
