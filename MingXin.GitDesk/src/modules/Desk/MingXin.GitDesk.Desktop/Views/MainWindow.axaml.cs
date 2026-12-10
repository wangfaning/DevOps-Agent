using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Avalonia.Threading;
using MingXin.GitDesk.Desktop.ViewModels;

namespace MingXin.GitDesk.Desktop.Views;

public partial class MainWindow : Window
{
    private MainWindowViewModel? _viewModel;
    private Control? _focusBeforeDelete;
    private readonly ScrollViewer? _commitDetailScroll;
    private readonly Button? _deleteConfirmButton;
    private readonly Button? _cancelDeleteButton;
    private readonly Button? _newWorkspaceButton;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
        _deleteConfirmButton = this.FindControl<Button>("DeleteConfirmButton");
        _cancelDeleteButton = this.FindControl<Button>("CancelDeleteButton");
        _newWorkspaceButton = this.FindControl<Button>("NewWorkspaceButton");
        _commitDetailScroll = this.FindControl<ScrollViewer>("CommitDetailScroll");
        if (Application.Current is not null)
        {
            Application.Current.RequestedThemeVariant = ThemeVariant.Light;
        }

        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.DiffRowLocated -= OnDiffRowLocated;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.DiffRowLocated += OnDiffRowLocated;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.IsDeleteConfirmOpen) || _viewModel is null)
        {
            return;
        }

        if (_viewModel.IsDeleteConfirmOpen)
        {
            _focusBeforeDelete = FocusManager?.GetFocusedElement() as Control;
            Dispatcher.UIThread.Post(() => _deleteConfirmButton?.Focus(), DispatcherPriority.Input);
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (_viewModel?.IsLoginVisible == true)
            {
                return;
            }

            var previous = _focusBeforeDelete;
            if (previous is { IsVisible: true, IsEnabled: true })
            {
                previous.Focus();
                return;
            }

            _newWorkspaceButton?.Focus();
        }, DispatcherPriority.Input);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_viewModel?.IsDeleteConfirmOpen == true && e.Key == Key.Tab)
        {
            var focused = FocusManager?.GetFocusedElement() as Control;
            if (focused == _deleteConfirmButton)
            {
                _cancelDeleteButton?.Focus();
            }
            else
            {
                _deleteConfirmButton?.Focus();
            }

            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    private void OnWorkspaceSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.ApplyWorkspaceFilterCommand.Execute(null);
        e.Handled = true;
    }

    private void OnRepositoryPathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.OpenRepositoryCommand.Execute(null);
        e.Handled = true;
    }

    private DiffRowViewModel? _dragAnchor;

    /// <summary>行拖拽选行：按下只在“可勾选行”的空白处起手，落在按钮/勾选框上仍按原控件处理。</summary>
    private void OnDiffRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed ||
            control.DataContext is not DiffRowViewModel { CanSelectLine: true } row)
        {
            return;
        }

        if (FindInteractiveAncestor(e.Source as Visual, control) is not null)
        {
            return;
        }

        _dragAnchor = row;
        viewModel.BeginLineDrag();
        e.Pointer.Capture(control);
    }

    private void OnDiffRowPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragAnchor is null || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var target = FindDiffRowAt(e.GetPosition(this));
        if (target is null)
        {
            return;
        }

        viewModel.ApplyLineDragRange(_dragAnchor, target);
    }

    private void OnDiffRowPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        EndLineDrag();
        e.Pointer.Capture(null);
    }

    private void OnDiffRowPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndLineDrag();

    private void EndLineDrag()
    {
        if (_dragAnchor is null)
        {
            return;
        }

        if (DataContext is MainWindowViewModel viewModel)
        {
            viewModel.EndLineDrag();
        }

        _dragAnchor = null;
    }

    /// <summary>从按下的原始元素往上找到行容器之下的按钮/勾选框：这类按下不参与拖拽。</summary>
    private static Control? FindInteractiveAncestor(Visual? source, Control rowContainer)
    {
        var visual = source;
        while (visual is not null && !ReferenceEquals(visual, rowContainer))
        {
            if (visual is Button or CheckBox)
            {
                return (Control)visual;
            }

            visual = visual.GetVisualParent();
        }

        return null;
    }

    /// <summary>命中测试后再往上找带 <see cref="DiffRowViewModel"/> 的控件，得到指针当前所在的行。</summary>
    private DiffRowViewModel? FindDiffRowAt(Point position)
    {
        var visual = this.InputHitTest(position) as Visual;
        while (visual is not null)
        {
            if (visual is Control { DataContext: DiffRowViewModel row })
            {
                return row;
            }

            visual = visual.GetVisualParent();
        }

        return null;
    }

    private void OnBlameRowDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: BlameRowViewModel row })
        {
            row.OpenCommitCommand.Execute(null);
        }
    }

    private void OnDiffRowTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: DiffRowViewModel row })
        {
            row.SelectCommand.Execute(null);
        }
    }

    private void OnJumpLineKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        viewModel.JumpToLineCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>提交信息框：Enter 换行，Ctrl+Enter 提交，避免多行输入时误发提交。</summary>
    private void OnCommitMessageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        if ((e.KeyModifiers & KeyModifiers.Control) != KeyModifiers.Control)
        {
            return;
        }

        e.Handled = true;
        if (viewModel.CommitWithChecksCommand.CanExecute(null))
        {
            viewModel.CommitWithChecksCommand.Execute(null);
        }
    }

    private void OnDiffRowLocated(object? sender, DiffRowViewModel row)
    {
        Dispatcher.UIThread.Post(() => BringDiffRowIntoView(row), DispatcherPriority.Background);
    }

    /// <summary>把定位到的行滚进视口：ItemsControl 没有 ScrollIntoView，只能找到该行的容器再 BringIntoView。</summary>
    private void BringDiffRowIntoView(DiffRowViewModel row)
    {
        if (_commitDetailScroll is null)
        {
            return;
        }

        var presenter = _commitDetailScroll.GetVisualDescendants()
            .OfType<ContentPresenter>()
            .FirstOrDefault(presenter => ReferenceEquals(presenter.DataContext, row));
        presenter?.BringIntoView();
    }

    private void OnResourceRowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ResourceItemViewModel item } &&
            DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SelectResourceItem(item);
        }
    }

    private void OnThemeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || Application.Current is null)
        {
            return;
        }

        Application.Current.RequestedThemeVariant = combo.SelectedIndex switch
        {
            1 => ThemeVariant.Dark,
            2 => ThemeVariant.Default,
            _ => ThemeVariant.Light
        };
    }
}
