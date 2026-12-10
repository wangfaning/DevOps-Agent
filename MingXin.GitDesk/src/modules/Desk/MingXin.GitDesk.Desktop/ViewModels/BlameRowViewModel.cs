using CommunityToolkit.Mvvm.Input;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// blame 面板里的一行：行号 + 短哈希 + 作者/时间 + 这一行的原文。
/// 同一提交连续占多行时把作者和时间留空，只留短哈希，眼睛才扫得动；双击整行跳去那条提交。
/// </summary>
public sealed partial class BlameRowViewModel
{
    public BlameRowViewModel(
        int lineNumber,
        string shortHash,
        string author,
        string date,
        string summary,
        string content,
        bool sameAsPrevious,
        Action<string> openCommit)
    {
        LineNumber = lineNumber;
        ShortHash = shortHash;
        Author = sameAsPrevious ? string.Empty : author;
        Date = sameAsPrevious ? string.Empty : date;
        Summary = sameAsPrevious ? string.Empty : summary;
        Content = content;
        SameAsPrevious = sameAsPrevious;
        OpenCommitCommand = new RelayCommand(() => openCommit(shortHash));
    }

    public int LineNumber { get; }

    public string ShortHash { get; }

    public string Author { get; }

    public string Date { get; }

    public string Summary { get; }

    public string Content { get; }

    /// <summary>这一行和上一行是同一个提交：界面据此把作者/时间收起来，避免重复刷屏。</summary>
    public bool SameAsPrevious { get; }

    public string AuthorLine => Date.Length == 0 ? Author : $"{Author} · {Date}";

    public IRelayCommand OpenCommitCommand { get; }
}