using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using MingXin.GitDesk.Desktop.Services;
using MingXin.GitDesk.Desktop.ViewModels;
using MingXin.GitDesk.Desktop.Views;

namespace MingXin.GitDesk.Desktop;

public partial class App : Application
{
    /// <summary>仅自检用：主窗口与 VM 就绪后回调一次；正常启动时为 null。</summary>
    public static Action<MainWindow, MainWindowViewModel>? WindowReady;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var options = DesktopOptions.FromEnvironment();
            var apiClient = new GitDeskApiClient(options);

            // 自检用独立清单文件，别写进真实用户的最近仓库列表。
            var recentFile = Environment.GetEnvironmentVariable("GITDESK_RECENT_FILE");
            var recentStore = string.IsNullOrWhiteSpace(recentFile) ? null : new RecentRepositoryStore(recentFile);
            var viewModel = new MainWindowViewModel(apiClient, options, recentStore);
            desktop.MainWindow = new MainWindow
            {
                DataContext = viewModel
            };

            desktop.Exit += (_, _) => apiClient.Dispose();
            WindowReady?.Invoke((MainWindow)desktop.MainWindow, viewModel);
            _ = viewModel.InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
