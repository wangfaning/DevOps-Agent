using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace MingXin.GitDesk.Desktop.ViewModels;

/// <summary>
/// stash 面板里的一行：序号 + 说明 + 四个动作。
/// 序号只在当次列表内有效（stash@{0} 会随 pop/drop 变化），所以动作只回传 int，由 VM 重新读列表。
/// </summary>
public sealed partial class StashRowViewModel : ObservableObject
{
    public StashRowViewModel(
        int index,
        string reference,
        string message,
        Action<int> preview,
        Action<int> apply,
        Action<int> pop,
        Action<int> drop)
    {
        Index = index;
        Reference = reference;
        Message = message;
        PreviewCommand = new RelayCommand(() => preview(Index));
        ApplyCommand = new RelayCommand(() => apply(Index));
        PopCommand = new RelayCommand(() => pop(Index));
        DropCommand = new RelayCommand(() => drop(Index));
    }

    public int Index { get; }

    public string Reference { get; }

    public string Message { get; }

    public IRelayCommand PreviewCommand { get; }
    public IRelayCommand ApplyCommand { get; }
    public IRelayCommand PopCommand { get; }
    public IRelayCommand DropCommand { get; }
}