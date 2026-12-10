using CommunityToolkit.Mvvm.Input;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// 提交搜索历史里的一行：显示存下来的条件摘要，点一下就填回输入框。
/// 用独立行模型而不是裸字符串，XAML 里才能把命令绑在这一行上。
/// </summary>
public sealed class CommitSearchHistoryRowViewModel
{
    public CommitSearchHistoryRowViewModel(string text, Action<string> use)
    {
        Text = text ?? string.Empty;
        UseCommand = new RelayCommand(() => use(Text));
    }

    /// <summary>例如「作者=alice · pickaxe=render」。</summary>
    public string Text { get; }

    public RelayCommand UseCommand { get; }
}