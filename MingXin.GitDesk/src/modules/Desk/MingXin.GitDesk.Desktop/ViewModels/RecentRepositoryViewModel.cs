using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// 最近仓库一行：目录名、所在目录、最后打开时间、可用性，以及异步补全的分支与同步状态。
/// 点名字走正常打开流程；路径失效的行给"重新定位"，不替人删记录。
/// </summary>
public sealed partial class RecentRepositoryViewModel : ObservableObject
{
    public RecentRepositoryViewModel(
        string path,
        DateTimeOffset lastOpenedAt,
        Action<string> open,
        Action<string> remove,
        Action<string> relink)
    {
        Path = path;
        Name = LastSegment(path);
        ParentText = System.IO.Path.GetDirectoryName(path.TrimEnd('\\', '/')) ?? string.Empty;
        LastOpenedText = DescribeOpenedAt(lastOpenedAt);
        IsMissing = !Directory.Exists(path);
        AvailabilityText = IsMissing ? "不可用：这个路径找不到了" : string.Empty;
        StatusText = IsMissing ? string.Empty : "读状态中…";
        OpenCommand = new RelayCommand(() => open(Path));
        RemoveCommand = new RelayCommand(() => remove(Path));
        RelinkCommand = new RelayCommand(() => relink(Path));
    }

    public string Path { get; }

    /// <summary>目录名，作为主文案。</summary>
    public string Name { get; }

    /// <summary>上层目录，作为次级说明。</summary>
    public string ParentText { get; }

    /// <summary>最后打开时间；老文件没记时间的显示"打开时间未知"。</summary>
    public string LastOpenedText { get; }

    /// <summary>路径已经不在了：整行标不可用，只给"重新定位"和"移出"。</summary>
    public bool IsMissing { get; }

    public string AvailabilityText { get; }

    /// <summary>分支 / 领先落后 / 改动数，由 ViewModel 在线程池读完后回写。</summary>
    [ObservableProperty] private string _statusText;

    public IRelayCommand OpenCommand { get; }
    public IRelayCommand RemoveCommand { get; }
    public IRelayCommand RelinkCommand { get; }

    private static string DescribeOpenedAt(DateTimeOffset openedAt)
        => openedAt == DateTimeOffset.MinValue
            ? "打开时间未知"
            : $"最后打开 {openedAt.LocalDateTime:yyyy-MM-dd HH:mm}";

    private static string LastSegment(string path)
    {
        var text = (path ?? string.Empty).TrimEnd('\\', '/');
        var cut = text.LastIndexOfAny(['\\', '/']);
        return cut >= 0 && cut < text.Length - 1 ? text[(cut + 1)..] : text;
    }
}