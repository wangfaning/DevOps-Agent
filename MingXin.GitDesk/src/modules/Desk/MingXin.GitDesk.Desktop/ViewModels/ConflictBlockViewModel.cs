using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>冲突预览里的一处冲突块：给两边各一行摘要，加上“用这侧”的两个命令。</summary>
public sealed partial class ConflictBlockViewModel : ObservableObject
{
    private readonly string _ours;
    private readonly string _theirs;
    private readonly Action<ConflictBlockViewModel, bool> _choose;

    public ConflictBlockViewModel(
        int index,
        string ours,
        string theirs,
        Action<ConflictBlockViewModel, bool> choose)
    {
        Index = index;
        _ours = ours;
        _theirs = theirs;
        _choose = choose;
        OursText = Summarize(ours);
        TheirsText = Summarize(theirs);
        OursLineCount = CountLines(ours);
        TheirsLineCount = CountLines(theirs);
    }

    public int Index { get; }

    public string Title => $"第 {Index} 处";

    public string OursText { get; }

    public string TheirsText { get; }

    public string OursLine => "我的：" + OursText;

    public string TheirsLine => "对方的：" + TheirsText;

    public int OursLineCount { get; }

    public int TheirsLineCount { get; }

    public string HintText =>
        string.IsNullOrEmpty(_ours) && string.IsNullOrEmpty(_theirs)
            ? "两边都为空"
            : $"我的 {OursLineCount} 行 · 对方的 {TheirsLineCount} 行";

    [RelayCommand]
    private void ChooseOurs() => _choose(this, true);

    [RelayCommand]
    private void ChooseTheirs() => _choose(this, false);

    private static string Summarize(string text)
    {
        if (text.Length == 0)
        {
            return "(空)";
        }

        var firstLine = text.Split('\n')[0].TrimEnd('\r');
        if (firstLine.Length > 48)
        {
            firstLine = firstLine[..48] + "…";
        }

        return text.Contains('\n') ? firstLine + " …" : firstLine;
    }

    private static int CountLines(string text) =>
        text.Length == 0 ? 0 : text.TrimEnd('\n').Split('\n').Length;
}
