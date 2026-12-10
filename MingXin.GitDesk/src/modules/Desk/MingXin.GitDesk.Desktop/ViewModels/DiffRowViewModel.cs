using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MingXin.GitDesk.Desktop.Services;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// diff 浮层里的一行：透传 <see cref="GitDiffLine"/> 的显示字段，hunk 头额外带“折叠/展开”与“暂存此段”命令。
/// 每行自带命令，模板不必跨层取父级 DataContext；折叠状态由主视图统一保存后重建行集合。
/// </summary>
public sealed partial class DiffRowViewModel : ObservableObject
{
    public DiffRowViewModel(
        GitDiffLine line,
        int hunkIndex,
        Action<DiffRowViewModel> toggle,
        Action<DiffRowViewModel>? stageHunk = null,
        Action<DiffRowViewModel>? unstageHunk = null,
        Action<DiffRowViewModel>? select = null)
    {
        Line = line;
        HunkIndex = hunkIndex;
        ToggleCommand = new RelayCommand(() => toggle(this));
        StageHunkCommand = new RelayCommand(() => stageHunk?.Invoke(this));
        UnstageHunkCommand = new RelayCommand(() => unstageHunk?.Invoke(this));
        SelectCommand = new RelayCommand(() => select?.Invoke(this));
        CanStageHunk = line.IsHunk && stageHunk is not null;
        CanUnstageHunk = line.IsHunk && unstageHunk is not null;
        CanSelectLine = (line.IsAdded || line.IsRemoved) && (stageHunk is not null || unstageHunk is not null);
        CanLocate = line.IsAdded || line.IsRemoved || line.IsHunk;
    }

    public GitDiffLine Line { get; }

    /// <summary>这一行所属 hunk 的序号（从 0 起）；文件头这类 hunk 外的行是 -1。</summary>
    public int HunkIndex { get; }

    public GitDiffLineKind Kind => Line.Kind;

    public string Text => Line.Text;

    public int? OldNumber => Line.OldNumber;

    public int? NewNumber => Line.NewNumber;

    public string OldText => Line.OldText;

    public string NewText => Line.NewText;

    public bool IsAdded => Line.IsAdded;

    public bool IsRemoved => Line.IsRemoved;

    public bool IsHunk => Line.IsHunk;

    public bool IsMeta => Line.IsMeta;

    /// <summary>只有“带正文的 hunk 头”才有折叠按钮；文件头、上下文行都没有。</summary>
    public bool CanToggle { get; set; }

    /// <summary>当前是折叠态时按钮写“展开”。</summary>
    public bool IsCollapsed { get; set; }

    public string ToggleLabel => IsCollapsed ? "展开" : "折叠";

    /// <summary>折叠后挂在 hunk 头右侧的提示，例如“…已折叠 5 行”。</summary>
    public string HiddenText { get; set; } = string.Empty;

    public bool HasHiddenText => HiddenText.Length > 0;

    public RelayCommand ToggleCommand { get; }

    /// <summary>“暂存此段”：只对这一 hunk 调 git apply --cached。提交详情、已暂存、预览里不出现。</summary>
    public RelayCommand StageHunkCommand { get; }

    public bool CanStageHunk { get; }

    /// <summary>“取消此段”：只把这一 hunk 从索引里反向撤回。只在“已暂存差异”里出现。</summary>
    public RelayCommand UnstageHunkCommand { get; }

    public bool CanUnstageHunk { get; }

    /// <summary>勾选框的显示条件：这个 hunk 头能暂存或能取消暂存。</summary>
    public bool CanSelectHunk => CanStageHunk || CanUnstageHunk;

    /// <summary>新增/删除行也能单独勾选，按行落盘；上下文行、文件头不给勾选框。</summary>
    public bool CanSelectLine { get; }

    /// <summary>“按行跳转 / 点行定位”的落点：新增、删除、hunk 头都算；文件头与 - 标记不算。</summary>
    public bool CanLocate { get; }

    /// <summary>当前被定位的那一行（单选高亮）。</summary>
    [ObservableProperty]
    private bool _isCurrent;

    /// <summary>点这一行把它设为当前行；定位由主视图回填，行本身不持有仓库状态。</summary>
    public RelayCommand SelectCommand { get; }

    /// <summary>行级勾选：与 hunk 头的 <see cref="IsSelected"/> 分开存，互不覆盖。</summary>
    [ObservableProperty]
    private bool _isLineSelected;

    /// <summary>勾选后随“暂存选中 / 取消暂存选中”一起批量处理；只有可操作方向的 hunk 头才显示勾选框。</summary>
    [ObservableProperty]
    private bool _isSelected;
}
