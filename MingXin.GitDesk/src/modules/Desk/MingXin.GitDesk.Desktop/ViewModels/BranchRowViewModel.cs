using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// 分支面板里的一行：名字 + 是不是当前分支 + 三个动作。
/// 当前分支不给按钮（切到自己、合到自己、删掉自己都没意义），只显示"当前"。
/// </summary>
public sealed partial class BranchRowViewModel : ObservableObject
{
    public BranchRowViewModel(
        string name,
        bool isCurrent,
        Action<string> switchTo,
        Action<string> merge,
        Action<string> delete,
        Action<string> forceDelete)
    {
        Name = name;
        IsCurrent = isCurrent;
        CanAct = !isCurrent;
        SwitchCommand = new RelayCommand(() => switchTo(Name));
        MergeCommand = new RelayCommand(() => merge(Name));
        DeleteCommand = new RelayCommand(() => delete(Name));
        ForceDeleteCommand = new RelayCommand(() => forceDelete(Name));
    }

    public string Name { get; }

    public bool IsCurrent { get; }

    /// <summary>当前分支上这些动作全部隐藏，避免误操作。</summary>
    public bool CanAct { get; }

    public IRelayCommand SwitchCommand { get; }
    public IRelayCommand MergeCommand { get; }
    public IRelayCommand DeleteCommand { get; }
    public IRelayCommand ForceDeleteCommand { get; }
}