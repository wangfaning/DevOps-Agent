using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MingXin.GitDesk.Desktop.Models;
using MingXin.GitDesk.Desktop.Services;
using MingXin.GitDesk.Desktop.ViewModels;

namespace MingXin.GitDesk.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--tenant-selftest"))
        {
            RunTenantSelfTest().GetAwaiter().GetResult();
            return;
        }

        if (args.Contains("--ui-selftest"))
        {
            RunUiSelfTest().GetAwaiter().GetResult();
            return;
        }

        if (args.Contains("--ui-resource-filter-selftest"))
        {
            RunResourceFilterSelfTest().GetAwaiter().GetResult();
            return;
        }

        if (args.Contains("--ui-resource-search-selftest"))
        {
            RunResourceSearchSelfTest().GetAwaiter().GetResult();
            return;
        }

        if (args.Contains("--ui-resource-paging-selftest"))
        {
            RunResourcePagingSelfTest().GetAwaiter().GetResult();
            return;
        }

        if (args.Contains("--ui-workspace-search-selftest"))
        {
            RunWorkspaceSearchSelfTest().GetAwaiter().GetResult();
            return;
        }

        if (args.Contains("--ui-sort-selftest"))
        {
            RunSortSelfTest().GetAwaiter().GetResult();
            return;
        }

        if (args.Contains("--local-repo-selftest"))
        {
            RunLocalRepositorySelfTest().GetAwaiter().GetResult();
            return;
        }

        if (args.Contains("--ui-repo-render-selftest"))
        {
            RunRepositoryRenderSelfTest();
            return;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// 无界面自检：用环境变量里的账号/租户走一遍真实 API 客户端，
    /// 验证登录、__tenant 头与租户列表隔离，供自动化回归使用。
    /// </summary>
    private static async Task RunTenantSelfTest()
    {
        var options = DesktopOptions.FromEnvironment();
        using var client = new GitDeskApiClient(options);

        await client.LoginAsync(
            options.UserName ?? "admin",
            options.Password ?? string.Empty,
            options.TenantId,
            default);

        var page = await client.GetWorkspacesAsync(null, "name", 0, 200, default);
        var names = string.Join(",", page.Items.Select(x => x.Name));
        Console.WriteLine($"SELFTEST tenant={client.TenantId ?? "(host)"} total={page.TotalCount} names=[{names}]");
    }

    /// <summary>
    /// 无界面自检 ViewModel 层：登录 → 建工作区与 3 条资源（2 条带 core）→ 选中工作区 →
    /// 按标签筛选 → 无结果空态 → 清除筛选，覆盖“资源标签筛选”整条界面逻辑。
    /// </summary>
    private static async Task RunResourceFilterSelfTest()
    {
        var options = DesktopOptions.FromEnvironment();
        using var client = new GitDeskApiClient(options);
        var password = Environment.GetEnvironmentVariable("GITDESK_PASSWORD") ?? "1q2w3E*";
        var vm = new MainWindowViewModel(client, options);

        vm.LoginUserName = "admin";
        vm.LoginPassword = password;
        vm.LoginTenantId = string.Empty;
        vm.LoginCommand.Execute(null);
        await Task.Delay(500);
        await WaitUntilAsync(() => !vm.IsLoggingIn);

        var workspaceName = $"UI-FILTER-{Guid.NewGuid():N}".Substring(0, 20);
        var workspace = await client.CreateWorkspaceAsync(
            new CreateWorkspaceDto { Name = workspaceName, Description = "标签筛选自检" },
            default);

        WorkspaceResourceDto? gitCore = null;
        WorkspaceResourceDto? dbCore = null;
        WorkspaceResourceDto? sshNoTag = null;

        try
        {
            gitCore = await client.CreateResourceAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = 1,
                Name = "筛选-仓库-01",
                Endpoint = "https://github.com/example/filter-1",
                Tags = new List<string> { "git", "core" }
            }, default);

            dbCore = await client.CreateResourceAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = 2,
                Name = "筛选-数据库-02",
                Endpoint = "127.0.0.1:1433/Filter",
                Tags = new List<string> { "db", "core" }
            }, default);

            sshNoTag = await client.CreateResourceAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = 3,
                Name = "筛选-主机-03",
                Endpoint = "build-03.example.com:22",
                Tags = new List<string> { "ssh" }
            }, default);

            vm.RefreshCommand.Execute(null);
            await Task.Delay(500);
            await WaitUntilAsync(() => !vm.IsBusy);

            vm.SelectedWorkspace = vm.Workspaces.First(x => x.Id == workspace.Id);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy && (vm.HasResources || vm.ShowNoResources));

            Console.WriteLine(
                $"CHECK all total={vm.DetailCountText} git={vm.GitResources.Count} db={vm.DatabaseResources.Count} ssh={vm.SshResources.Count} empty={vm.ShowNoResources}");

            vm.ResourceTagFilter = "core";
            vm.ApplyResourceTagFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK core total={vm.DetailCountText} git={vm.GitResources.Count} db={vm.DatabaseResources.Count} ssh={vm.SshResources.Count} empty={vm.ShowNoResources}");

            vm.ResourceTagFilter = "nope";
            vm.ApplyResourceTagFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK nope empty={vm.ShowNoResources} title={vm.ResourceEmptyTitle} filter=[{vm.ResourceTagFilter}]");

            vm.ClearResourceTagFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK cleared total={vm.DetailCountText} git={vm.GitResources.Count} empty={vm.ShowNoResources} filter=[{vm.ResourceTagFilter}]");
        }
        finally
        {
            foreach (var resource in new[] { gitCore, dbCore, sshNoTag })
            {
                if (resource is not null)
                {
                    await client.DeleteResourceAsync(workspace.Id, resource.Id, default);
                }
            }

            await client.DeleteWorkspaceAsync(workspace.Id, default);
        }
    }

    /// <summary>
    /// 无界面自检 ViewModel 层：登录 → 建工作区与 3 条资源 → 按地址搜 → 按名称大小写不敏感搜 →
    /// 无结果空态 → 清除，覆盖资源关键字搜索整条界面逻辑。
    /// </summary>
    private static async Task RunResourceSearchSelfTest()
    {
        var options = DesktopOptions.FromEnvironment();
        using var client = new GitDeskApiClient(options);
        var password = Environment.GetEnvironmentVariable("GITDESK_PASSWORD") ?? "1q2w3E*";
        var vm = new MainWindowViewModel(client, options);

        vm.LoginUserName = "admin";
        vm.LoginPassword = password;
        vm.LoginTenantId = string.Empty;
        vm.LoginCommand.Execute(null);
        await Task.Delay(500);
        await WaitUntilAsync(() => !vm.IsLoggingIn);

        var workspaceName = $"UI-SEARCH-{Guid.NewGuid():N}".Substring(0, 20);
        var workspace = await client.CreateWorkspaceAsync(
            new CreateWorkspaceDto { Name = workspaceName, Description = "关键字搜索自检" },
            default);

        var created = new List<WorkspaceResourceDto>();

        try
        {
            created.Add(await client.CreateResourceAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = 1,
                Name = "搜索-主仓库",
                Endpoint = "https://github.com/example/search",
                Tags = new List<string> { "git", "core" }
            }, default));

            created.Add(await client.CreateResourceAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = 2,
                Name = "搜索-开发库",
                Endpoint = "127.0.0.1:1433/Search",
                Tags = new List<string> { "db", "core" }
            }, default));

            created.Add(await client.CreateResourceAsync(workspace.Id, new CreateWorkspaceResourceDto
            {
                Type = 3,
                Name = "搜索-构建机",
                Endpoint = "build-09.example.com:22",
                Tags = new List<string> { "ssh" }
            }, default));

            vm.RefreshCommand.Execute(null);
            await Task.Delay(500);
            await WaitUntilAsync(() => !vm.IsBusy);

            vm.SelectedWorkspace = vm.Workspaces.First(x => x.Id == workspace.Id);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy && vm.ResourceTotalCount > 0);

            Console.WriteLine(
                $"CHECK all total={vm.ResourceTotalCount} git={vm.GitResources.Count} db={vm.DatabaseResources.Count} ssh={vm.SshResources.Count}");

            vm.ResourceKeyword = "build";
            vm.ApplyResourceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK endpoint total={vm.ResourceTotalCount} ssh={vm.SshResources.Count} text={vm.DetailCountText}");

            vm.ResourceKeyword = "GITHUB";
            vm.ApplyResourceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK upper total={vm.ResourceTotalCount} git={vm.GitResources.Count} text={vm.DetailCountText}");

            vm.ResourceKeyword = "nope";
            vm.ApplyResourceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK none total={vm.ResourceTotalCount} empty={vm.ShowNoResources} title={vm.ResourceEmptyTitle}");

            vm.ClearResourceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK cleared total={vm.ResourceTotalCount} ssh={vm.SshResources.Count} keyword=[{vm.ResourceKeyword}]");
        }
        finally
        {
            foreach (var resource in created)
            {
                await client.DeleteResourceAsync(workspace.Id, resource.Id, default);
            }

            await client.DeleteWorkspaceAsync(workspace.Id, default);
        }
    }

    /// <summary>
    /// 无界面自检 ViewModel 层：登录 → 建工作区与 25 条资源 → 选中 →
    /// 第 1 页 20 条 → 下一页 5 条且下一页禁用 → 上一页回到 20 条，覆盖资源列表分页。
    /// </summary>
    private static async Task RunResourcePagingSelfTest()
    {
        var options = DesktopOptions.FromEnvironment();
        using var client = new GitDeskApiClient(options);
        var password = Environment.GetEnvironmentVariable("GITDESK_PASSWORD") ?? "1q2w3E*";
        var vm = new MainWindowViewModel(client, options);

        vm.LoginUserName = "admin";
        vm.LoginPassword = password;
        vm.LoginTenantId = string.Empty;
        vm.LoginCommand.Execute(null);
        await Task.Delay(500);
        await WaitUntilAsync(() => !vm.IsLoggingIn);

        var workspaceName = $"UI-PAGE-{Guid.NewGuid():N}".Substring(0, 18);
        var workspace = await client.CreateWorkspaceAsync(
            new CreateWorkspaceDto { Name = workspaceName, Description = "资源分页自检" },
            default);

        var created = new List<WorkspaceResourceDto>();

        try
        {
            for (var index = 1; index <= 25; index++)
            {
                created.Add(await client.CreateResourceAsync(workspace.Id, new CreateWorkspaceResourceDto
                {
                    Type = 1,
                    Name = $"分页-{index:00}",
                    Endpoint = $"https://github.com/example/page-{index}",
                    Tags = new List<string> { "paging" }
                }, default));
            }

            vm.RefreshCommand.Execute(null);
            await Task.Delay(500);
            await WaitUntilAsync(() => !vm.IsBusy);

            vm.SelectedWorkspace = vm.Workspaces.First(x => x.Id == workspace.Id);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy && vm.ResourceTotalCount > 0);

            Console.WriteLine(
                $"CHECK page1 total={vm.ResourceTotalCount} n={vm.GitResources.Count} text={vm.ResourcePageText} prev={vm.CanPrevResourcePage} next={vm.CanNextResourcePage}");

            vm.NextResourcePageCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK page2 total={vm.ResourceTotalCount} n={vm.GitResources.Count} text={vm.ResourcePageText} prev={vm.CanPrevResourcePage} next={vm.CanNextResourcePage}");

            vm.PreviousResourcePageCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy);

            Console.WriteLine(
                $"CHECK back total={vm.ResourceTotalCount} n={vm.GitResources.Count} text={vm.ResourcePageText} prev={vm.CanPrevResourcePage}");
        }
        finally
        {
            foreach (var resource in created)
            {
                await client.DeleteResourceAsync(workspace.Id, resource.Id, default);
            }

            await client.DeleteWorkspaceAsync(workspace.Id, default);
        }
    }

    /// <summary>
    /// 无界面自检 ViewModel 层：登录 → 建 31 个工作区（首个描述含“支付”）→
    /// 第 1 页 30 条 / 第 2 页 1 条 → 描述关键字命中 1 → 名称前缀大写命中 31 →
    /// 无结果空态 → 清除回全量，覆盖工作区列表的服务端搜索与分页。
    /// </summary>
    private static async Task RunWorkspaceSearchSelfTest()
    {
        var options = DesktopOptions.FromEnvironment();
        using var client = new GitDeskApiClient(options);
        var password = Environment.GetEnvironmentVariable("GITDESK_PASSWORD") ?? "1q2w3E*";
        var vm = new MainWindowViewModel(client, options);

        vm.LoginUserName = "admin";
        vm.LoginPassword = password;
        vm.LoginTenantId = string.Empty;
        vm.LoginCommand.Execute(null);
        await Task.Delay(500);
        await WaitUntilAsync(() => !vm.IsLoggingIn);

        var token = Guid.NewGuid().ToString("N")[..10];
        var created = new List<WorkspaceDto>();

        try
        {
            for (var index = 1; index <= 31; index++)
            {
                created.Add(await client.CreateWorkspaceAsync(
                    new CreateWorkspaceDto
                    {
                        Name = $"UIW-{token}-{index:00}",
                        Description = index == 1 ? "支付网关" : $"自检工作区 {index:00}"
                    },
                    default));
            }

            vm.RefreshCommand.Execute(null);
            await Task.Delay(500);
            await WaitUntilAsync(() => !vm.IsBusy);

            Console.WriteLine(
                $"CHECK page1 total={vm.WorkspaceTotalCount} n={vm.Workspaces.Count} text={vm.WorkspacePageText} prev={vm.CanPrevWorkspacePage} next={vm.CanNextWorkspacePage}");

            vm.NextWorkspacePageCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);

            Console.WriteLine(
                $"CHECK page2 total={vm.WorkspaceTotalCount} n={vm.Workspaces.Count} text={vm.WorkspacePageText} prev={vm.CanPrevWorkspacePage} next={vm.CanNextWorkspacePage}");

            vm.SearchText = "支付";
            vm.ApplyWorkspaceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);

            Console.WriteLine(
                $"CHECK desc total={vm.WorkspaceTotalCount} n={vm.Workspaces.Count} name={vm.Workspaces.FirstOrDefault()?.Name} status={vm.StatusMessage}");

            // 名称前缀用大写，验证关键字大小写不敏感；31 条超出页大小，命中数应来自服务端 totalCount。
            vm.SearchText = $"uiw-{token}";
            vm.ApplyWorkspaceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);

            Console.WriteLine(
                $"CHECK prefix total={vm.WorkspaceTotalCount} n={vm.Workspaces.Count} prev={vm.CanPrevWorkspacePage} text={vm.WorkspacePageText}");

            vm.SearchText = "no-such-workspace";
            vm.ApplyWorkspaceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);

            Console.WriteLine(
                $"CHECK none total={vm.WorkspaceTotalCount} empty={vm.IsNoSearchResult} summary={vm.WorkspaceSummaryText}");

            vm.ClearWorkspaceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);

            Console.WriteLine(
                $"CHECK cleared total={vm.WorkspaceTotalCount} keyword=[{vm.SearchText}] prev={vm.CanPrevWorkspacePage}");
        }
        finally
        {
            foreach (var workspace in created)
            {
                await client.DeleteWorkspaceAsync(workspace.Id, default);
            }
        }
    }

    private static async Task RunUiSelfTest()
    {
        var options = DesktopOptions.FromEnvironment();
        using var client = new GitDeskApiClient(options);
        var vm = new MainWindowViewModel(client, options);
        var password = Environment.GetEnvironmentVariable("GITDESK_PASSWORD") ?? "1q2w3E*";

        vm.LoginUserName = "admin";
        vm.LoginPassword = password;
        vm.LoginTenantId = string.Empty;
        vm.LoginCommand.Execute(null);
        await Task.Delay(500);
        await WaitUntilAsync(() => !vm.IsLoggingIn);

        Console.WriteLine(
            $"CHECK host badge={vm.TenantBadge} empty={vm.IsEmpty} hint={vm.EmptyStateHint}");

        vm.SwitchTenantCommand.Execute(null);
        Console.WriteLine(
            $"CHECK switch visible={vm.IsLoginVisible} action={vm.LoginActionText} prefilled=[{vm.LoginTenantId}]");

        var target = Environment.GetEnvironmentVariable("GITDESK_SWITCH_TENANT") ?? string.Empty;
        vm.LoginTenantId = target;
        vm.LoginPassword = password;
        vm.LoginCommand.Execute(null);
        await Task.Delay(500);
        await WaitUntilAsync(() => !vm.IsLoggingIn);

        Console.WriteLine(
            $"CHECK target tenant=[{target}] badge={vm.TenantBadge} empty={vm.IsEmpty} hint={vm.EmptyStateHint}");

        vm.SwitchTenantCommand.Execute(null);
        Console.WriteLine(
            $"CHECK switch2 action={vm.LoginActionText} prefilled=[{vm.LoginTenantId}]");

        vm.LoginTenantId = string.Empty;
        vm.LoginPassword = password;
        vm.LoginCommand.Execute(null);
        await Task.Delay(500);
        await WaitUntilAsync(() => !vm.IsLoggingIn);

        Console.WriteLine(
            $"CHECK back badge={vm.TenantBadge} empty={vm.IsEmpty} action={vm.LoginActionText}");
    }

    /// <summary>
    /// 无界面自检 ViewModel 层：登录 → 建 4 个工作区 → 名称升/降序、创建时间升/降序 →
    /// 选中最先创建的工作区并建 3 个资源 → 资源名称升/降序、创建时间升/降序。
    /// 断言比较首条名称，全部通过时输出 RESULT OK。
    /// </summary>
    private static async Task RunSortSelfTest()
    {
        var options = DesktopOptions.FromEnvironment();
        using var client = new GitDeskApiClient(options);
        var password = Environment.GetEnvironmentVariable("GITDESK_PASSWORD") ?? "1q2w3E*";
        var vm = new MainWindowViewModel(client, options);

        vm.LoginUserName = "admin";
        vm.LoginPassword = password;
        vm.LoginTenantId = string.Empty;
        vm.LoginCommand.Execute(null);
        await Task.Delay(500);
        await WaitUntilAsync(() => !vm.IsLoggingIn);

        var token = Guid.NewGuid().ToString("N")[..8];
        var created = new List<WorkspaceDto>();
        var createdResources = new List<WorkspaceResourceDto>();
        var failures = new List<string>();

        void Check(string label, string? actual, string expected)
        {
            var text = actual ?? "—";
            var ok = text == expected;
            if (!ok)
            {
                failures.Add($"{label}: expected {expected} actual {text}");
            }

            Console.WriteLine($"CHECK {label} first={text} expected={expected} ok={ok}");
        }

        try
        {
            for (var index = 1; index <= 4; index++)
            {
                created.Add(await client.CreateWorkspaceAsync(new CreateWorkspaceDto
                {
                    Name = $"SORT-{token}-{index:00}",
                    Description = "排序自检"
                }, default));
                await Task.Delay(150);
            }

            // 关键字用小写、库内名称大写，顺带覆盖“排序 + 关键字”叠加。
            vm.SearchText = $"sort-{token}";
            vm.ApplyWorkspaceFilterCommand.Execute(null);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);

            Check("ws-name-asc", vm.Workspaces.FirstOrDefault()?.Name, $"SORT-{token}-01");

            vm.WorkspaceSortDescending = true;
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);
            Check("ws-name-desc", vm.Workspaces.FirstOrDefault()?.Name, $"SORT-{token}-04");
            Console.WriteLine($"CHECK ws-sort-dir text={vm.WorkspaceSortDirectionText}");

            vm.WorkspaceSortIndex = 1; // 创建时间
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);
            Check("ws-created-desc", vm.Workspaces.FirstOrDefault()?.Name, $"SORT-{token}-04");

            vm.WorkspaceSortDescending = false;
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);
            Check("ws-created-asc", vm.Workspaces.FirstOrDefault()?.Name, $"SORT-{token}-01");

            vm.WorkspaceSortIndex = 0; // 回名称
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsBusy);
            Check("ws-back-name-asc", vm.Workspaces.FirstOrDefault()?.Name, $"SORT-{token}-01");
            Console.WriteLine(
                $"CHECK ws-paging total={vm.WorkspaceTotalCount} n={vm.Workspaces.Count} text={vm.WorkspacePageText}");

            var workspace = created[0];
            for (var index = 1; index <= 3; index++)
            {
                createdResources.Add(await client.CreateResourceAsync(workspace.Id, new CreateWorkspaceResourceDto
                {
                    Type = 1,
                    Name = $"R-{token}-{index:00}",
                    Endpoint = $"https://github.com/example/sort-{index}"
                }, default));
                await Task.Delay(150);
            }

            // 工作区排序测试时已自动选中首个（同一 Id 的对象），直接再赋同引用不会触发详情重载；
            // 先清空选中再选，确保拿到新建资源后的详情。
            vm.SelectedWorkspace = null;
            await Task.Delay(150);
            vm.SelectedWorkspace = vm.Workspaces.First(x => x.Id == workspace.Id);
            await Task.Delay(300);
            await WaitUntilAsync(() => !vm.IsDetailBusy && vm.ResourceTotalCount > 0);
            Console.WriteLine(
                $"CHECK res-paging-in total={vm.ResourceTotalCount} n={vm.GitResources.Count}");

            Check("res-name-asc", vm.GitResources.FirstOrDefault()?.Name, $"R-{token}-01");

            vm.ResourceSortDescending = true;
            await Task.Delay(400);
            await WaitUntilAsync(() => !vm.IsDetailBusy);
            Check("res-name-desc", vm.GitResources.FirstOrDefault()?.Name, $"R-{token}-03");
            Console.WriteLine($"CHECK res-sort-dir text={vm.ResourceSortDirectionText}");

            vm.ResourceSortIndex = 1; // 创建时间
            await Task.Delay(400);
            await WaitUntilAsync(() => !vm.IsDetailBusy);
            Check("res-created-desc", vm.GitResources.FirstOrDefault()?.Name, $"R-{token}-03");

            vm.ResourceSortDescending = false;
            await Task.Delay(400);
            await WaitUntilAsync(() => !vm.IsDetailBusy);
            Check("res-created-asc", vm.GitResources.FirstOrDefault()?.Name, $"R-{token}-01");

            vm.ResourceSortIndex = 0;
            await Task.Delay(400);
            await WaitUntilAsync(() => !vm.IsDetailBusy);
            Check("res-back-name-asc", vm.GitResources.FirstOrDefault()?.Name, $"R-{token}-01");
            Console.WriteLine(
                $"CHECK res-paging total={vm.ResourceTotalCount} n={vm.GitResources.Count} text={vm.ResourcePageText}");
        }
        finally
        {
            foreach (var resource in createdResources)
            {
                await client.DeleteResourceAsync(created[0].Id, resource.Id, default);
            }

            foreach (var workspace in created)
            {
                await client.DeleteWorkspaceAsync(workspace.Id, default);
            }
        }

        Console.WriteLine($"RESULT {(failures.Count == 0 ? "OK" : "FAIL")} failures={failures.Count}");
        foreach (var failure in failures)
        {
            Console.WriteLine($"FAILED {failure}");
        }
    }

    /// <summary>
    /// 无界面自检：在临时目录造一个真实 git 仓库（两次提交 + 一个未跟踪文件），
    /// 验证分支、工作区状态、提交条数与“改文件后刷新”，再验证非仓库目录与不存在路径的两条失败路径。
    /// </summary>
    private static async Task RunLocalRepositorySelfTest()
    {
        var options = DesktopOptions.FromEnvironment();
        using var client = new GitDeskApiClient(options);
        var recentFile = Path.Combine(Path.GetTempPath(), $"gitdesk-recent-{Guid.NewGuid():N}.json");
        var queryHistoryFile = Path.Combine(Path.GetTempPath(), $"gitdesk-query-history-{Guid.NewGuid():N}.json");
        var vm = new MainWindowViewModel(client, options, new RecentRepositoryStore(recentFile), new CommitSearchHistoryStore(queryHistoryFile));
        var failures = new List<string>();
        var root = Path.Combine(Path.GetTempPath(), $"gitdesk-repo-{Guid.NewGuid():N}");

        void Check(string label, string? actual, string expected)
        {
            var text = actual ?? "—";
            var ok = text == expected;
            if (!ok)
            {
                failures.Add($"{label}: expected {expected} actual {text}");
            }

            Console.WriteLine($"CHECK {label} actual={text} expected={expected} ok={ok}");
        }

        try
        {
            Directory.CreateDirectory(root);
            RunGit(root, "init", "-b", "work");
            RunGit(root, "config", "user.name", "GitDesk SelfTest");
            RunGit(root, "config", "user.email", "selftest@gitdesk.local");

            File.WriteAllText(Path.Combine(root, "a.txt"), "one" + Environment.NewLine + "alpha" + Environment.NewLine + "beta");
            RunGit(root, "add", "a.txt");
            RunGit(root, "commit", "-m", "first commit");

            File.WriteAllText(Path.Combine(root, "b.txt"), "two");
            RunGit(root, "add", "b.txt");
            RunGit(root, "commit", "-m", "second commit");

            File.WriteAllText(Path.Combine(root, "a.txt"), "one" + Environment.NewLine + "gamma" + Environment.NewLine + "beta");
            RunGit(root, "add", "a.txt");
            RunGit(root, "commit", "-m", "third commit");

            File.WriteAllText(Path.Combine(root, "untracked.txt"), "x");

            vm.RepositoryPath = root;
            vm.OpenRepositoryCommand.Execute(null);

            Check("branch", vm.RepositoryBranchText, "work");
            Check("state", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");
            Check("commits", vm.RepositoryCommits.Count.ToString(), "3");
            Check("summary-head", vm.RepositorySummaryText.StartsWith("HEAD ", StringComparison.Ordinal) ? "ok" : vm.RepositorySummaryText, "ok");
            Console.WriteLine(
                $"CHECK first-commit subject={vm.RepositoryCommits[0].Subject} author={vm.RepositoryCommits[0].AuthorAndDate}");
            Console.WriteLine($"CHECK summary text={vm.RepositorySummaryText}");

            File.WriteAllText(Path.Combine(root, "a.txt"), "one" + Environment.NewLine + "gamma" + Environment.NewLine + "delta");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("state-after-edit", vm.RepositoryStateText, "1 处改动 · 1 个未跟踪");

            // 改动文件明细：一条已修改、一条未跟踪。
            Check("files-count", vm.RepositoryFiles.Count.ToString(), "2");
            Check("files-changed", FirstLabel(vm.RepositoryFiles, "a.txt"), "已修改");
            Check("files-untracked", FirstLabel(vm.RepositoryFiles, "untracked.txt"), "未跟踪");
            Check("files-summary", vm.RepositoryFilesText, "改动文件 2 个 · 点文件名看差异");

            // 点文件名看工作区差异（只读）：已修改文件走 git diff，未跟踪文件给内容预览。
            var diffRowA = vm.RepositoryFiles.First(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
            diffRowA.OpenDiffCommand.Execute(null);
            Check("workdiff-open", vm.IsCommitDetailOpen ? "true" : "false", "true");
            Check("workdiff-title", vm.CommitDetailTitle, "a.txt");
            Check("workdiff-meta-worktree", vm.CommitDetailMeta.Contains("工作区未暂存改动", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("workdiff-removed-line", vm.CommitDetailLines.Any(l => l.Text == "-beta") ? "true" : "false", "true");
            Check("workdiff-added-line", vm.CommitDetailLines.Any(l => l.Text == "+delta") ? "true" : "false", "true");
            Check("workdiff-summary", vm.CommitDetailDiffSummary, "1 个文件 · +1 −1");
            Check("workdiff-hunk-toggle", vm.CommitDetailLines.Any(l => l.CanToggle) ? "true" : "false", "true");
            vm.CloseCommitDetailCommand.Execute(null);
            Check("workdiff-closed", vm.IsCommitDetailOpen ? "true" : "false", "false");

            var diffRowU = vm.RepositoryFiles.First(f => f.Path.EndsWith("untracked.txt", StringComparison.OrdinalIgnoreCase));
            diffRowU.OpenDiffCommand.Execute(null);
            Check("workdiff-untracked-preview", vm.CommitDetailMeta.Contains("预览", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("workdiff-untracked-lines", vm.CommitDetailLines.Count(l => l.IsAdded).ToString(), "1");
            Check("workdiff-untracked-summary", vm.CommitDetailDiffSummary.Contains("预览", StringComparison.Ordinal) ? "ok" : vm.CommitDetailDiffSummary, "ok");
            vm.CloseCommitDetailCommand.Execute(null);

            // 单文件暂存/取消暂存：只动索引，刷新后 code、按钮与计数同步。
            var aRow = vm.RepositoryFiles.First(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
            Check("index-before-stage", aRow.CanStage ? "true" : "false", "true");
            aRow.StageCommand.Execute(null);
            var stagedA = vm.RepositoryFiles.First(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
            Check("index-staged-code", stagedA.Code, "M ");
            Check("index-staged-action", stagedA.ShowUnstage ? "true" : "false", "true");
            Check("index-staged-status", vm.StatusMessage.Contains("已暂存", StringComparison.Ordinal) ? "true" : "false", "true");

            // 只暂存过的文件再看差异：读的是索引 vs HEAD。
            stagedA.OpenDiffCommand.Execute(null);
            Check("workdiff-meta-staged", vm.CommitDetailMeta.Contains("已暂存改动", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("workdiff-staged-added", vm.CommitDetailLines.Any(l => l.Text == "+delta") ? "true" : "false", "true");
            vm.CloseCommitDetailCommand.Execute(null);
            stagedA.UnstageCommand.Execute(null);
            var restoredA = vm.RepositoryFiles.First(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
            Check("index-restored-code", restoredA.Code, " M");
            Check("index-restored-stage", restoredA.ShowStage ? "true" : "false", "true");

            var uRow = vm.RepositoryFiles.First(f => f.Path.EndsWith("untracked.txt", StringComparison.OrdinalIgnoreCase));
            uRow.StageCommand.Execute(null);
            var stagedU = vm.RepositoryFiles.First(f => f.Path.EndsWith("untracked.txt", StringComparison.OrdinalIgnoreCase));
            Check("untracked-staged-label", stagedU.Label, "新增");
            Check("untracked-staged-state", vm.RepositoryStateText, "2 处改动 · 0 个未跟踪");
            stagedU.UnstageCommand.Execute(null);
            var restoredU = vm.RepositoryFiles.First(f => f.Path.EndsWith("untracked.txt", StringComparison.OrdinalIgnoreCase));
            Check("untracked-restored-label", restoredU.Label, "未跟踪");
            Check("untracked-restored-state", vm.RepositoryStateText, "1 处改动 · 1 个未跟踪");

            // 提交：无暂存、空信息、正常提交三条路径。
            vm.CommitMessage = "no staged";
            vm.CommitStagedCommand.Execute(null);
            Check("commit-no-staged", vm.RepositoryCommits.Count.ToString(), "3");
            Check("commit-no-staged-hint", vm.StatusMessage.Contains("没有已暂存", StringComparison.Ordinal) ? "true" : "false", "true");

            vm.CommitMessage = "   ";
            vm.CommitStagedCommand.Execute(null);
            Check("commit-empty-message", vm.RepositoryCommits.Count.ToString(), "3");
            Check("commit-empty-hint", vm.StatusMessage.Contains("填写提交信息", StringComparison.Ordinal) ? "true" : "false", "true");

            var stageForCommit = vm.RepositoryFiles.First(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
            stageForCommit.StageCommand.Execute(null);
            vm.CommitMessage = "selftest commit";
            vm.CommitStagedCommand.Execute(null);
            Check("commit-count", vm.RepositoryCommits.Count.ToString(), "4");
            Check("commit-subject", vm.RepositoryCommits[0].Subject, "selftest commit");
            Check("commit-message-cleared", vm.CommitMessage, "");
            Check("commit-staged-count", vm.RepositoryStagedCount.ToString(), "0");
            Check("commit-staged-text", vm.RepositoryStagedText, "没有已暂存的文件");
            Check("commit-status", vm.StatusMessage.Contains("已提交", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("commit-state", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");

            // 撤销工作区改动：先弹确认框，取消保留改动，确认后内容回到 HEAD。
            var dirtyText = "one" + Environment.NewLine + "gamma" + Environment.NewLine + "zeta";
            File.WriteAllText(Path.Combine(root, "a.txt"), dirtyText);
            vm.OpenRepositoryCommand.Execute(null);
            Check("discard-before-state", vm.RepositoryStateText, "1 处改动 · 1 个未跟踪");
            var discardRow = vm.RepositoryFiles.First(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
            Check("discard-row-visible", discardRow.ShowDiscard ? "true" : "false", "true");
            Check("discard-untracked-hidden", vm.RepositoryFiles.First(f => f.Path.Contains("untracked")).ShowDiscard ? "false" : "true", "true");
            discardRow.DiscardCommand.Execute(null);
            Check("discard-confirm-open", vm.IsDiscardConfirmOpen ? "true" : "false", "true");
            Check("discard-confirm-target", vm.DiscardTargetPath, "a.txt");
            Check("discard-confirm-warning", vm.DiscardConfirmText.Contains("无法恢复", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("discard-not-executed", vm.RepositoryStateText, "1 处改动 · 1 个未跟踪");
            Check("discard-file-kept", File.ReadAllText(Path.Combine(root, "a.txt")).Contains("zeta", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.CancelDiscardCommand.Execute(null);
            Check("discard-cancel-closed", vm.IsDiscardConfirmOpen ? "false" : "true", "true");
            Check("discard-cancel-state", vm.RepositoryStateText, "1 处改动 · 1 个未跟踪");
            vm.RepositoryFiles.First(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase)).DiscardCommand.Execute(null);
            vm.ConfirmDiscardCommand.Execute(null);
            Check("discard-confirm-closed", vm.IsDiscardConfirmOpen ? "false" : "true", "true");
            Check("discard-state", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");
            Check("discard-status", vm.StatusMessage.Contains("已撤销", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("discard-file-restored",
                File.ReadAllText(Path.Combine(root, "a.txt")).Contains("delta", StringComparison.Ordinal)
                && !File.ReadAllText(Path.Combine(root, "a.txt")).Contains("zeta", StringComparison.Ordinal) ? "true" : "false",
                "true");

            // 全部暂存 / 取消全部暂存：只动索引，可整体撤回。
            File.WriteAllText(Path.Combine(root, "a.txt"), dirtyText);
            vm.OpenRepositoryCommand.Execute(null);
            Check("batch-before-state", vm.RepositoryStateText, "1 处改动 · 1 个未跟踪");
            vm.StageAllChangesCommand.Execute(null);
            Check("batch-stage-count", vm.RepositoryStagedCount.ToString(), "2");
            Check("batch-stage-state", vm.RepositoryStateText, "2 处改动 · 0 个未跟踪");
            Check("batch-stage-status", vm.StatusMessage.Contains("全部暂存完成", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("batch-stage-label-a", vm.RepositoryFiles.First(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase)).Label, "已修改");
            Check("batch-stage-label-untracked", vm.RepositoryFiles.First(f => f.Path.Contains("untracked")).Label, "新增");
            Check("batch-stage-all-unstage", vm.RepositoryFiles.All(f => f.ShowUnstage) ? "true" : "false", "true");
            vm.UnstageAllChangesCommand.Execute(null);
            Check("batch-unstage-count", vm.RepositoryStagedCount.ToString(), "0");
            Check("batch-unstage-state", vm.RepositoryStateText, "1 处改动 · 1 个未跟踪");
            Check("batch-unstage-status", vm.StatusMessage.Contains("全部取消暂存完成", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("batch-unstage-label-untracked", vm.RepositoryFiles.First(f => f.Path.Contains("untracked")).Label, "未跟踪");
            Check("batch-unstage-all-stage", vm.RepositoryFiles.All(f => f.ShowStage) ? "true" : "false", "true");
            File.WriteAllText(Path.Combine(root, "a.txt"),
                "one" + Environment.NewLine + "gamma" + Environment.NewLine + "delta");
            vm.OpenRepositoryCommand.Execute(null);
            Check("batch-cleanup-state", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");

            // 全部撤销：确认框逐条列出受影响文件，未跟踪文件不列；取消保留，确认后回到索引内容。
            File.WriteAllText(Path.Combine(root, "a.txt"), dirtyText);
            vm.OpenRepositoryCommand.Execute(null);
            Check("discard-all-visible", vm.HasDiscardableFiles ? "true" : "false", "true");
            vm.RequestDiscardAllCommand.Execute(null);
            Check("discard-all-open", vm.IsDiscardAllConfirmOpen ? "true" : "false", "true");
            Check("discard-all-count-text", vm.DiscardAllConfirmText.Contains("1 个文件", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("discard-all-lists-a", vm.DiscardAllFilesText.Contains("a.txt", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("discard-all-excludes-untracked",
                vm.DiscardAllFilesText.Contains("untracked", StringComparison.Ordinal) ? "false" : "true",
                "true");
            Check("discard-all-not-executed", vm.RepositoryStateText, "1 处改动 · 1 个未跟踪");
            vm.CancelDiscardAllCommand.Execute(null);
            Check("discard-all-cancel-closed", vm.IsDiscardAllConfirmOpen ? "false" : "true", "true");
            Check("discard-all-cancel-kept",
                File.ReadAllText(Path.Combine(root, "a.txt")).Contains("zeta", StringComparison.Ordinal) ? "true" : "false",
                "true");
            vm.RequestDiscardAllCommand.Execute(null);
            vm.ConfirmDiscardAllCommand.Execute(null);
            Check("discard-all-closed", vm.IsDiscardAllConfirmOpen ? "false" : "true", "true");
            Check("discard-all-state", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");
            Check("discard-all-status", vm.StatusMessage.Contains("已撤销 1 个文件", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("discard-all-file-restored",
                File.ReadAllText(Path.Combine(root, "a.txt")).Contains("delta", StringComparison.Ordinal)
                && !File.ReadAllText(Path.Combine(root, "a.txt")).Contains("zeta", StringComparison.Ordinal) ? "true" : "false",
                "true");
            Check("discard-all-untracked-kept", File.Exists(Path.Combine(root, "untracked.txt")) ? "true" : "false", "true");
            Check("discard-all-button-hidden", vm.HasDiscardableFiles ? "false" : "true", "true");

            // 点最近一条提交看差异：文件清单 1 条、diff 里应有新增的 b.txt。
            vm.RepositoryCommits[0].OpenDetailCommand.Execute(null);
            Check("commit-detail-open", vm.IsCommitDetailOpen ? "true" : "false", "true");
            Check("commit-detail-files", vm.CommitDetailFiles.Count.ToString(), "1");
            Check("commit-detail-file", vm.CommitDetailFiles.Count > 0 ? vm.CommitDetailFiles[0].Path : "—", "a.txt");
            Check("commit-detail-file-stat", vm.CommitDetailFiles.Count > 0 ? vm.CommitDetailFiles[0].StatText : "—", "+1 −1");
            Check("commit-detail-has-diff", vm.HasCommitDetailDiff ? "true" : "false", "true");
            Check("diff-lines", vm.CommitDetailLines.Count > 0 ? "true" : "false", "true");
            Check("diff-line-added", vm.CommitDetailLines.Any(l => l.IsAdded) ? "true" : "false", "true");
            Check("diff-line-removed", vm.CommitDetailLines.Any(l => l.IsRemoved) ? "true" : "false", "true");
            Check("diff-line-hunk", vm.CommitDetailLines.Any(l => l.IsHunk) ? "true" : "false", "true");
            Check("diff-line-context", vm.CommitDetailLines.Any(l => l.Kind == GitDiffLineKind.Context) ? "true" : "false", "true");
            Check("diff-stat-files", vm.CommitDetailStats.Count.ToString(), "1");

            // 行号栏：旧/新两列要按 hunk 头推出来，缺的那侧给空串（界面按右对齐的空格子）。
            var firstContext = vm.CommitDetailLines.FirstOrDefault(l => l.Kind == GitDiffLineKind.Context && l.Text.Length > 0);
            Check("diff-gutter-context-numbers", firstContext is null ? "—" : $"{firstContext.OldNumber}/{firstContext.NewNumber}", "1/1");
            var lastContext = vm.CommitDetailLines.LastOrDefault(l => l.Kind == GitDiffLineKind.Context && l.Text.Length > 0);
            Check("diff-gutter-last-context", lastContext is null ? "—" : $"{lastContext.OldNumber}/{lastContext.NewNumber}", "2/2");
            var removedLine = vm.CommitDetailLines.FirstOrDefault(l => l.IsRemoved);
            Check("diff-gutter-removed-old", removedLine is null ? "—" : $"{removedLine.OldNumber}/{removedLine.NewNumber?.ToString() ?? "null"}", "3/null");
            Check("diff-gutter-removed-text", removedLine is null ? "—" : $"{removedLine.OldText}|{removedLine.NewText}", "3|");
            var addedLine = vm.CommitDetailLines.FirstOrDefault(l => l.IsAdded);
            Check("diff-gutter-added-new", addedLine is null ? "—" : $"{addedLine.OldNumber?.ToString() ?? "null"}/{addedLine.NewNumber}", "null/3");
            Check("diff-gutter-added-text", addedLine is null ? "—" : addedLine.Text, "+delta");
            Check("diff-gutter-added-text-columns", addedLine is null ? "—" : $"|{addedLine.NewText}", "|3");
            var metaLine = vm.CommitDetailLines.FirstOrDefault(l => l.IsMeta);
            Check("diff-gutter-meta-blank", metaLine is null ? "—" : (metaLine.OldText.Length == 0 && metaLine.NewText.Length == 0 ? "ok" : "num"), "ok");
            Check("diff-stat-rows", vm.CommitDetailStats.Count > 0 && vm.CommitDetailStats[0].Added > 0 && vm.CommitDetailStats[0].Removed > 0 ? "true" : "false", "true");
            Console.WriteLine($"CHECK diff-summary={vm.CommitDetailDiffSummary}");
            Check("diff-summary-format", vm.CommitDetailDiffSummary.StartsWith("1 个文件 · +", StringComparison.Ordinal) ? "ok" : vm.CommitDetailDiffSummary, "ok");

            var allLineCount = vm.CommitDetailLines.Count;
            vm.ShowOnlyDiffChanges = true;
            Check("diff-only-hidden-context", vm.CommitDetailLines.Any(l => l.Kind == GitDiffLineKind.Context) ? "true" : "false", "false");
            Check("diff-only-kept-added", vm.CommitDetailLines.Any(l => l.IsAdded) ? "true" : "false", "true");
            Check("diff-only-fewer-lines", vm.CommitDetailLines.Count < allLineCount ? "true" : "false", "true");
            Check("diff-only-summary", vm.CommitDetailDiffSummary.Contains("只看改动", StringComparison.Ordinal) ? "true" : "false", "true");
            var onlyAdded = vm.CommitDetailLines.FirstOrDefault(l => l.IsAdded);
            Check("diff-only-keeps-numbers", onlyAdded is null ? "—" : $"{onlyAdded.OldNumber?.ToString() ?? "null"}/{onlyAdded.NewNumber}", "null/3");
            vm.ShowOnlyDiffChanges = false;
            Check("diff-restored-lines", vm.CommitDetailLines.Count.ToString(), allLineCount.ToString());

            // hunk 折叠：表头带折叠命令，折叠后正文消失、表头标出隐藏行数，再点一次还原。
            var hunkRow = vm.CommitDetailLines.FirstOrDefault(l => l.IsHunk);
            Check("diff-hunk-toggle-visible", hunkRow is null ? "—" : (hunkRow.CanToggle ? "true" : "false"), "true");
            Check("diff-meta-no-toggle", vm.CommitDetailLines.Where(l => l.IsMeta).Any(l => l.CanToggle) ? "true" : "false", "false");
            var bodyRows = vm.CommitDetailLines.Count(l => !l.IsHunk && l.HunkIndex == hunkRow!.HunkIndex);
            hunkRow!.ToggleCommand.Execute(null);
            var collapsedRow = vm.CommitDetailLines.FirstOrDefault(l => l.IsHunk);
            Check("diff-collapse-hides-body", (vm.CommitDetailLines.Count(l => l.HunkIndex == hunkRow.HunkIndex) - 1).ToString(), "0");
            Check("diff-collapse-hidden-text", collapsedRow?.HiddenText ?? "—", $"…已折叠 {bodyRows} 行");
            Check("diff-collapse-label", collapsedRow?.ToggleLabel ?? "—", "展开");
            Check("diff-collapse-summary", vm.CommitDetailDiffSummary.Contains("折叠 1 段", StringComparison.Ordinal) ? "ok" : vm.CommitDetailDiffSummary, "ok");
            Check("diff-collapse-count", vm.CommitDetailLines.Count.ToString(), (allLineCount - bodyRows).ToString());

            // 折叠状态下打开“只看改动”仍然保持折叠，且行号不变。
            vm.ShowOnlyDiffChanges = true;
            Check("diff-collapse-with-only", vm.CommitDetailLines.Any(l => !l.IsHunk && l.HunkIndex == hunkRow.HunkIndex) ? "true" : "false", "false");
            vm.ShowOnlyDiffChanges = false;

            collapsedRow = vm.CommitDetailLines.FirstOrDefault(l => l.IsHunk);
            collapsedRow!.ToggleCommand.Execute(null);
            Check("diff-collapse-expand", vm.CommitDetailLines.Count.ToString(), allLineCount.ToString());
            Check("diff-collapse-cleared", vm.CommitDetailDiffSummary.Contains("折叠", StringComparison.Ordinal) ? "true" : "false", "false");

            // 关闭浮层要把折叠状态清掉，重新打开应全部展开。
            vm.CommitDetailLines.First(l => l.IsHunk).ToggleCommand.Execute(null);
            vm.CloseCommitDetailCommand.Execute(null);
            vm.RepositoryCommits[0].OpenDetailCommand.Execute(null);
            Check("diff-collapse-reset-on-open", vm.CommitDetailLines.Count.ToString(), allLineCount.ToString());

            // 多 hunk：首尾各改一行会得到两个 hunk，折叠第一个不能把第二个也折掉。
            vm.CloseCommitDetailCommand.Execute(null);
            var bigPath = Path.Combine(root, "big.txt");
            File.WriteAllText(bigPath, string.Join(Environment.NewLine, Enumerable.Range(1, 25).Select(i => $"line {i:00}")) + Environment.NewLine);
            RunGit(root, "add", "big.txt");
            RunGit(root, "commit", "-m", "big one");
            var bigLines = File.ReadAllLines(bigPath);
            bigLines[0] = "line 01 changed";
            bigLines[^1] = "line 25 changed";
            File.WriteAllText(bigPath, string.Join(Environment.NewLine, bigLines) + Environment.NewLine);
            RunGit(root, "add", "big.txt");
            RunGit(root, "commit", "-m", "big two");
            vm.OpenRepositoryCommand.Execute(null);
            vm.RepositoryCommits[0].OpenDetailCommand.Execute(null);
            Check("diff-multi-hunk-count", vm.CommitDetailLines.Count(l => l.IsHunk).ToString(), "2");
            var multiFullCount = vm.CommitDetailLines.Count;
            vm.CommitDetailLines.First(l => l.IsHunk).ToggleCommand.Execute(null);
            Check("diff-multi-hunks-kept", vm.CommitDetailLines.Count(l => l.IsHunk).ToString(), "2");
            Check("diff-multi-first-hidden", vm.CommitDetailLines.Any(l => l.HunkIndex == 0 && !l.IsHunk) ? "true" : "false", "false");
            Check("diff-multi-second-intact", vm.CommitDetailLines.Any(l => l.HunkIndex == 1 && !l.IsHunk) ? "true" : "false", "true");
            Check("diff-multi-summary", vm.CommitDetailDiffSummary.Contains("折叠 1 段", StringComparison.Ordinal) ? "ok" : vm.CommitDetailDiffSummary, "ok");

            // 全部折叠 / 全部展开：一次折起两段，再一次性还原。
            vm.CollapseAllHunksCommand.Execute(null);
            Check("diff-collapse-all-count", vm.CommitDetailLines.Count(l => l.IsCollapsed).ToString(), "2");
            Check("diff-collapse-all-hides-bodies", vm.CommitDetailLines.Any(l => !l.IsHunk && l.HunkIndex >= 0) ? "true" : "false", "false");
            Check("diff-collapse-all-summary", vm.CommitDetailDiffSummary.Contains("折叠 2 段", StringComparison.Ordinal) ? "ok" : vm.CommitDetailDiffSummary, "ok");
            vm.CollapseAllHunksCommand.Execute(null);
            Check("diff-collapse-all-idempotent", vm.CommitDetailLines.Count(l => l.IsCollapsed).ToString(), "2");
            vm.ExpandAllHunksCommand.Execute(null);
            Check("diff-expand-all-restores", vm.CommitDetailLines.Count.ToString(), multiFullCount.ToString());
            Check("diff-expand-all-clears-summary", vm.CommitDetailDiffSummary.Contains("折叠", StringComparison.Ordinal) ? "bad" : "ok", "ok");
            vm.ExpandAllHunksCommand.Execute(null);
            Check("diff-expand-all-idempotent", vm.CommitDetailLines.Count.ToString(), multiFullCount.ToString());
            vm.CloseCommitDetailCommand.Execute(null);

            // 逐段暂存（写操作）：首尾各改一行，只把第一段放进索引，第二段仍留在工作区。
            var bigAgain = File.ReadAllLines(bigPath);
            bigAgain[0] = "line 01 again";
            bigAgain[^1] = "line 25 again";
            File.WriteAllText(bigPath, string.Join(Environment.NewLine, bigAgain) + Environment.NewLine);
            vm.RefreshRepositoryCommand.Execute(null);
            var bigRow = vm.RepositoryFiles.First(f => f.Path.EndsWith("big.txt", StringComparison.OrdinalIgnoreCase));
            bigRow.OpenDiffCommand.Execute(null);
            Check("hunk-stage-entry-count", vm.CommitDetailLines.Count(l => l.CanStageHunk).ToString(), "2");
            vm.CommitDetailLines.First(l => l.CanStageHunk).StageHunkCommand.Execute(null);
            Check("hunk-stage-remaining-hunks", vm.CommitDetailLines.Count(l => l.IsHunk).ToString(), "1");
            Check("hunk-stage-worktree-keeps-second", vm.CommitDetailLines.Any(l => l.Text == "+line 25 again") ? "true" : "false", "true");
            Check("hunk-stage-worktree-hides-first", vm.CommitDetailLines.Any(l => l.Text == "+line 01 again") ? "true" : "false", "false");
            var stagedPatch = RunGitOutput(root, "diff", "--cached", "--unified=0", "--", "big.txt");
            Check("hunk-stage-index-has-first", stagedPatch.Contains("+line 01 again", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("hunk-stage-index-lacks-second", stagedPatch.Contains("+line 25 again", StringComparison.Ordinal) ? "true" : "false", "false");
            Check("hunk-stage-status", vm.StatusMessage.Contains("已暂存", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("hunk-stage-staged-text", vm.RepositoryStagedText.Contains("1 个文件", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.CloseCommitDetailCommand.Execute(null);
            RunGit(root, "restore", "--staged", "--", "big.txt");
            RunGit(root, "restore", "--", "big.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("hunk-stage-cleanup", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");

            // 多段勾选暂存：三处改动勾第一、第三段，一次只把这两段放进索引。
            var bigThird = File.ReadAllLines(bigPath);
            bigThird[0] = "line 01 multi";
            bigThird[12] = "line 13 multi";
            bigThird[^1] = "line 25 multi";
            File.WriteAllText(bigPath, string.Join(Environment.NewLine, bigThird) + Environment.NewLine);
            vm.RefreshRepositoryCommand.Execute(null);
            var bigRow2 = vm.RepositoryFiles.First(f => f.Path.EndsWith("big.txt", StringComparison.OrdinalIgnoreCase));
            bigRow2.OpenDiffCommand.Execute(null);
            Check("hunk-multi-count", vm.CommitDetailLines.Count(l => l.CanStageHunk).ToString(), "3");
            Check("hunk-multi-disabled", vm.CanApplySelectedHunks ? "true" : "false", "false");
            var stageableRows = vm.CommitDetailLines.Where(l => l.CanStageHunk).OrderBy(l => l.HunkIndex).ToList();
            stageableRows[0].IsSelected = true;
            Check("hunk-multi-count-one", vm.SelectedHunkCount.ToString(), "1");
            stageableRows[2].IsSelected = true;
            Check("hunk-multi-count-two", vm.SelectedHunkCount.ToString(), "2");
            Check("hunk-multi-label", vm.ApplySelectedLabel, "暂存选中 2 段");
            vm.ApplySelectedHunksCommand.Execute(null);
            Check("hunk-multi-remaining", vm.CommitDetailLines.Count(l => l.IsHunk).ToString(), "1");
            Check("hunk-multi-keeps-middle", vm.CommitDetailLines.Any(l => l.Text == "+line 13 multi") ? "true" : "false", "true");
            var multiPatch = RunGitOutput(root, "diff", "--cached", "--unified=0", "--", "big.txt");
            Check("hunk-multi-index-first", multiPatch.Contains("+line 01 multi", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("hunk-multi-index-third", multiPatch.Contains("+line 25 multi", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("hunk-multi-index-lacks-middle", multiPatch.Contains("+line 13 multi", StringComparison.Ordinal) ? "true" : "false", "false");
            vm.CloseCommitDetailCommand.Execute(null);
            RunGit(root, "restore", "--staged", "--", "big.txt");
            RunGit(root, "restore", "--", "big.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("hunk-multi-cleanup", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");

            // 已暂存差异里逐段撤回：全选后一次撤回三段，再单独撤回第一段。
            File.WriteAllText(bigPath, string.Join(Environment.NewLine, bigThird) + Environment.NewLine);
            RunGit(root, "add", "--", "big.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            var stagedBig = vm.RepositoryFiles.First(f => f.Path.EndsWith("big.txt", StringComparison.OrdinalIgnoreCase));
            stagedBig.OpenDiffCommand.Execute(null);
            Check("unstage-hunk-count", vm.CommitDetailLines.Count(l => l.CanUnstageHunk).ToString(), "3");
            Check("unstage-hunk-mode", vm.HasUnstageableDiff && !vm.HasStageableDiff ? "true" : "false", "true");
            Check("unstage-hunk-label-idle", vm.ApplySelectedLabel, "取消暂存选中");
            vm.ToggleSelectAllHunksCommand.Execute(null);
            Check("unstage-select-all-count", vm.SelectedHunkCount.ToString(), "3");
            Check("unstage-select-all-label", vm.ApplySelectedLabel, "取消暂存选中 3 段");
            Check("unstage-select-all-toggle", vm.SelectAllLabel, "清空选择");
            vm.ToggleSelectAllHunksCommand.Execute(null);
            Check("unstage-clear-count", vm.SelectedHunkCount.ToString(), "0");
            Check("unstage-clear-toggle", vm.SelectAllLabel, "全选");
            vm.ToggleSelectAllHunksCommand.Execute(null);
            vm.ApplySelectedHunksCommand.Execute(null);
            Check("unstage-multi-index-empty", RunGitOutput(root, "diff", "--cached", "--name-only", "--", "big.txt").Trim(), "");
            Check("unstage-multi-worktree-kept",
                RunGitOutput(root, "diff", "--unified=0", "--", "big.txt").Contains("+line 13 multi", StringComparison.Ordinal) ? "true" : "false",
                "true");
            Check("unstage-multi-reopen-working", vm.HasStageableDiff ? "true" : "false", "true");
            Check("unstage-multi-label-back", vm.ApplySelectedLabel, "暂存选中");
            Check("unstage-multi-status", vm.StatusMessage.Contains("已从索引撤回", StringComparison.Ordinal) ? "true" : "false", "true");

            RunGit(root, "add", "--", "big.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            var stagedBigAgain = vm.RepositoryFiles.First(f => f.Path.EndsWith("big.txt", StringComparison.OrdinalIgnoreCase));
            stagedBigAgain.OpenDiffCommand.Execute(null);
            vm.CommitDetailLines.Where(l => l.CanUnstageHunk).OrderBy(l => l.HunkIndex).First().IsSelected = true;
            vm.ApplySelectedHunksCommand.Execute(null);
            var remainStaged = RunGitOutput(root, "diff", "--cached", "--unified=0", "--", "big.txt");
            Check("unstage-one-keeps-middle", remainStaged.Contains("+line 13 multi", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("unstage-one-keeps-third", remainStaged.Contains("+line 25 multi", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("unstage-one-drops-first", remainStaged.Contains("+line 01 multi", StringComparison.Ordinal) ? "true" : "false", "false");
            vm.CloseCommitDetailCommand.Execute(null);
            RunGit(root, "restore", "--staged", "--", "big.txt");
            RunGit(root, "restore", "--", "big.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("unstage-hunk-cleanup", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");

            // 行级选择：在两行之间插入两行新内容，只勾其中一行，落盘的就只有这一行。
            var lineSource = File.ReadAllLines(bigPath).ToList();
            lineSource.Insert(10, "inserted A");
            lineSource.Insert(11, "inserted B");
            File.WriteAllText(bigPath, string.Join(Environment.NewLine, lineSource) + Environment.NewLine);
            vm.RefreshRepositoryCommand.Execute(null);
            var lineRow = vm.RepositoryFiles.First(f => f.Path.EndsWith("big.txt", StringComparison.OrdinalIgnoreCase));
            lineRow.OpenDiffCommand.Execute(null);
            var addedRows = vm.CommitDetailLines.Where(l => l.CanSelectLine && l.IsAdded).ToList();
            Check("line-select-count", addedRows.Count.ToString(), "2");
            Check("line-select-idle", vm.CanApplySelectedHunks ? "true" : "false", "false");
            addedRows[0].IsLineSelected = true;
            Check("line-select-one", vm.ApplySelectedLabel, "暂存选中 1 行");
            addedRows[1].IsLineSelected = true;
            Check("line-select-two", vm.ApplySelectedLabel, "暂存选中 2 行");
            vm.ApplySelectedHunksCommand.Execute(null);
            var linePatch = RunGitOutput(root, "diff", "--cached", "--unified=0", "--", "big.txt");
            Check("line-select-index-first", linePatch.Contains("+inserted A", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("line-select-index-second", linePatch.Contains("+inserted B", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("line-select-worktree-kept",
                RunGitOutput(root, "diff", "--", "big.txt").Trim(),
                "");
            Check("line-select-status", vm.StatusMessage.Contains("2 行改动", StringComparison.Ordinal) ? "true" : "false", "true");

            // 撤回一行：已暂存两行，只撤回第一行，索引里留下第二行。
            vm.CloseCommitDetailCommand.Execute(null);
            var stagedLineRow = vm.RepositoryFiles.First(f => f.Path.EndsWith("big.txt", StringComparison.OrdinalIgnoreCase));
            Check("line-unstage-row-staged-only", stagedLineRow.CanStage ? "true" : "false", "false");
            stagedLineRow.OpenDiffCommand.Execute(null);
            var stagedChanged = vm.CommitDetailLines.Where(l => l.CanSelectLine).ToList();
            Check("line-unstage-count", stagedChanged.Count.ToString(), "2");
            stagedChanged.Where(l => l.IsAdded).OrderBy(l => l.NewNumber).First().IsLineSelected = true;
            Check("line-unstage-label", vm.ApplySelectedLabel, "取消暂存选中 1 行");
            vm.ApplySelectedHunksCommand.Execute(null);
            var afterLineUnstage = RunGitOutput(root, "diff", "--cached", "--unified=0", "--", "big.txt");
            Check("line-unstage-drops-first-added",
                afterLineUnstage.Contains("+inserted A", StringComparison.Ordinal) ? "true" : "false",
                "false");
            Check("line-unstage-keeps-second-added",
                afterLineUnstage.Contains("+inserted B", StringComparison.Ordinal) ? "true" : "false",
                "true");
            Check("line-unstage-status", vm.StatusMessage.Contains("已从索引撤回", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.CloseCommitDetailCommand.Execute(null);
            RunGit(root, "restore", "--staged", "--", "big.txt");
            RunGit(root, "restore", "--", "big.txt");
            vm.RefreshRepositoryCommand.Execute(null);            Check("line-select-cleanup", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");

            // 未跟踪文件加入索引：暂存后变成“已新增”，可退回未跟踪。
            var untrackedRow = vm.RepositoryFiles.First(f => f.Path == "untracked.txt");
            Check("untracked-can-stage", untrackedRow.CanStage ? "true" : "false", "true");
            Check("untracked-can-discard", untrackedRow.CanDiscard ? "true" : "false", "false");
            untrackedRow.StageCommand.Execute(null);
            var stagedUntracked = vm.RepositoryFiles.First(f => f.Path == "untracked.txt");
            Check("untracked-staged-code", stagedUntracked.Code, "A ");
            Check("untracked-staged-can-unstage", stagedUntracked.CanUnstage ? "true" : "false", "true");
            stagedUntracked.OpenDiffCommand.Execute(null);
            Check("untracked-staged-meta", vm.CommitDetailMeta, "已暂存改动（索引 vs HEAD）");
            vm.CloseCommitDetailCommand.Execute(null);
            stagedUntracked.UnstageCommand.Execute(null);
            Check("untracked-back-code", vm.RepositoryFiles.First(f => f.Path == "untracked.txt").Code, "??");

            // 重命名：git mv 之后是一行 R，路径显示新旧，能撤回、能看 diff、不给逐段入口。
            RunGit(root, "mv", "big.txt", "big-renamed.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            var renamedRow = vm.RepositoryFiles.First(f => f.Path == "big-renamed.txt");
            Check("rename-original", renamedRow.File.OriginalPath, "big.txt");
            Check("rename-path-text", renamedRow.PathText, "big-renamed.txt（原 big.txt）");
            Check("rename-can-unstage", renamedRow.CanUnstage ? "true" : "false", "true");
            Check("rename-can-stage", renamedRow.CanStage ? "true" : "false", "false");
            Check("rename-can-discard", renamedRow.CanDiscard ? "true" : "false", "false");
            renamedRow.OpenDiffCommand.Execute(null);
            Check("rename-diff-title", vm.CommitDetailTitle, "big-renamed.txt（原 big.txt）");
            Check("rename-diff-meta", vm.CommitDetailMeta.Contains("重命名", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rename-no-hunk-entry", vm.HasUnstageableDiff ? "true" : "false", "false");
            Check("rename-diff-shows-rename",
                vm.CommitDetailDiffText.Contains("rename to big-renamed.txt", StringComparison.Ordinal) ? "true" : "false",
                "true");
            vm.CloseCommitDetailCommand.Execute(null);
            renamedRow.UnstageCommand.Execute(null);
            Check("rename-unstage-paired",
                vm.RepositoryFiles.Any(f => f.Path == "big-renamed.txt" && f.File.IsWorktreeRename && f.File.OriginalPath == "big.txt")
                    ? "true" : "false", "true");
            Check("rename-unstage-pair-single",
                vm.RepositoryFiles.Count(f => f.Path.Contains("big", StringComparison.Ordinal)).ToString(), "1");
            RunGit(root, "add", "--", "big.txt", "big-renamed.txt");
            RunGit(root, "restore", "--staged", "--", "big.txt", "big-renamed.txt");
            RunGit(root, "restore", "--", "big.txt");
            File.Delete(Path.Combine(root, "big-renamed.txt"));
            vm.RefreshRepositoryCommand.Execute(null);
            Check("rename-cleanup", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");
            // 还原旧名：索引侧重命名（R）走整文件还原——文件搬回旧名，索引里两条路径一起退回 HEAD。
            RunGit(root, "mv", "big.txt", "big-renamed.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            var restoreRow = vm.RepositoryFiles.First(f => f.Path == "big-renamed.txt");
            Check("rename-restore-visible", restoreRow.ShowRestoreRename ? "true" : "false", "true");
            Check("rename-restore-can", restoreRow.File.CanRestoreRename ? "true" : "false", "true");
            Check("rename-restore-plain-hidden", vm.RepositoryFiles.First(f => f.Path == "untracked.txt").ShowRestoreRename ? "true" : "false", "false");
            restoreRow.RestoreRenameCommand.Execute(null);
            Check("rename-restore-open", vm.IsDiscardConfirmOpen ? "true" : "false", "true");
            Check("rename-restore-title", vm.DiscardConfirmTitle, "还原旧名？");
            Check("rename-restore-action", vm.DiscardConfirmActionLabel, "还原旧名");
            vm.ConfirmDiscardCommand.Execute(null);
            Check("rename-restore-old-back", File.Exists(Path.Combine(root, "big.txt")) ? "true" : "false", "true");
            Check("rename-restore-new-gone", File.Exists(Path.Combine(root, "big-renamed.txt")) ? "true" : "false", "false");
            Check("rename-restore-row-gone", vm.RepositoryFiles.Any(f => f.Path == "big-renamed.txt") ? "true" : "false", "false");
            Check("rename-restore-clean", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");
            Check("rename-restore-status", vm.StatusMessage.Contains("改回 big.txt", StringComparison.Ordinal) ? "true" : "false", "true");

            // 提交间比较：勾两条（顺序无关）→ 只读浮层给“旧 → 新”的差异。
            Check("compare-commits-count", vm.RepositoryCommits.Count >= 4 ? "true" : "false", "true");
            var newerCommit = vm.RepositoryCommits.First(c => c.Subject == "third commit");
            var olderCommit = vm.RepositoryCommits.First(c => c.Subject == "second commit");
            newerCommit.IsSelected = true;
            Check("compare-count-one", vm.SelectedCommitCount.ToString(), "1");
            Check("compare-label-one", vm.CompareCommitsLabel, "还需勾 1 条");
            Check("compare-disabled-one", vm.CanCompareCommits ? "true" : "false", "false");
            olderCommit.IsSelected = true;
            Check("compare-count-two", vm.SelectedCommitCount.ToString(), "2");
            Check("compare-label-two", vm.CompareCommitsLabel, "对比选中 2 条");
            Check("compare-enabled-two", vm.CanCompareCommits ? "true" : "false", "true");

            // 第三条会把最早勾的那条自动取消，最多两条。
            var thirdRow = vm.RepositoryCommits.First(c => c.Subject == "big one");
            thirdRow.IsSelected = true;
            Check("compare-max-two", vm.SelectedCommitCount.ToString(), "2");
            Check("compare-drop-first-selected", newerCommit.IsSelected ? "true" : "false", "false");

            // 清空后按“先新后旧”再勾一次：方向仍应归一到“旧 → 新”。
            thirdRow.IsSelected = false;
            olderCommit.IsSelected = false;
            newerCommit.IsSelected = true;
            olderCommit.IsSelected = true;
            Check("compare-back-to-two", vm.SelectedCommitCount.ToString(), "2");

            vm.CompareCommitsCommand.Execute(null);
            Check("compare-open", vm.IsCommitDetailOpen ? "true" : "false", "true");
            Check("compare-title", vm.CommitDetailTitle, $"对比 {olderCommit.ShortHash} → {newerCommit.ShortHash}");
            Check("compare-meta", vm.CommitDetailMeta, "两次提交之间的差异（旧 → 新）");
            Check("compare-files", vm.CommitDetailFiles.Any(f => f.Path == "a.txt") ? "true" : "false", "true");
            Check("compare-diff", vm.CommitDetailDiffText.Contains("+gamma", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("compare-status", vm.StatusMessage.Contains("已对比", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.CloseCommitDetailCommand.Execute(null);
            newerCommit.IsSelected = false;
            olderCommit.IsSelected = false;
            Check("compare-cleared", vm.CanCompareCommits ? "true" : "false", "false");

            // 从共同祖先起（三点）：分叉后两条线各改了什么要分得清，不能把对方的改动也算进来。
            var service = new LocalGitService();
            RunGit(root, "checkout", "-b", "side", "HEAD~1");
            File.WriteAllText(Path.Combine(root, "side.txt"), "side only" + Environment.NewLine);
            RunGit(root, "add", "side.txt");
            RunGit(root, "commit", "-m", "side commit");
            var sideHash = RunGitOutput(root, "rev-parse", "HEAD").Trim();
            RunGit(root, "checkout", "work");
            var headHash = RunGitOutput(root, "rev-parse", "HEAD").Trim();
            var baselineHash = RunGitOutput(root, "merge-base", sideHash, headHash).Trim();
            var expectedNames = RunGitOutput(root, "diff", "--name-only", "HEAD~1", "HEAD")
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .Count();

            var twoDot = service.ReadComparison(root, sideHash, headHash);
            var threeDot = service.ReadComparison(root, sideHash, headHash, fromMergeBase: true);
            Check("mergebase-two-meta", twoDot.AuthorAndDate, "两次提交之间的差异（旧 → 新）");
            Check("mergebase-three-meta", threeDot.AuthorAndDate, "从共同祖先起的差异（merge-base → 新）");
            Check("mergebase-two-has-side", twoDot.Files.Any(f => f.Path == "side.txt") ? "true" : "false", "true");
            Check("mergebase-three-no-side", threeDot.Files.Any(f => f.Path == "side.txt") ? "true" : "false", "false");
            Check("mergebase-three-count", threeDot.Files.Count.ToString(), expectedNames.ToString());
            Check("mergebase-three-same-as-two-dot-on-branch",
                threeDot.DiffText == RunGitOutput(root, "diff", "--no-color", "--unified=3", $"{baselineHash}..{headHash}").TrimEnd('\r', '\n') ? "true" : "false",
                "true");
            Check("mergebase-three-range", threeDot.ShortHash, $"{baselineHash}..{headHash}");
            Check("mergebase-two-range", twoDot.ShortHash, $"{sideHash}..{headHash}");
            Check("mergebase-differs", twoDot.ShortHash == threeDot.ShortHash ? "same" : "different", "different");
            vm.CompareFromMergeBase = true;
            Check("mergebase-hint-on", vm.CompareModeHint, "从共同祖先起（merge-base → 新）");
            vm.CompareFromMergeBase = false;
            Check("mergebase-hint-off", vm.CompareModeHint, "两次快照直接比（A..B）");
            RunGit(root, "branch", "-D", "side");

            // 切分支：只列本地分支；脏工作区拒绝切换并把下拉退回原分支。
            RunGit(root, "branch", "alt", "HEAD~1");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("branch-choices", vm.HasBranchChoices ? "true" : "false", "true");
            Check("branch-list", string.Join(",", vm.RepositoryBranches.OrderBy(b => b, StringComparer.Ordinal)),
                string.Join(",", new[] { "alt", "work" }.OrderBy(b => b, StringComparer.Ordinal)));
            Check("branch-selected", vm.SelectedBranch, "work");
            File.AppendAllText(Path.Combine(root, "a.txt"), "dirty" + Environment.NewLine);
            vm.RefreshRepositoryCommand.Execute(null);
            vm.SelectedBranch = "alt";
            Check("branch-dirty-refused", vm.StatusMessage.StartsWith("切换分支失败", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("branch-dirty-reverted", vm.SelectedBranch, "work");
            Check("branch-dirty-still", vm.RepositoryBranchText, "work");
            RunGit(root, "checkout", "--", "a.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            vm.SelectedBranch = "alt";
            Check("branch-switched", vm.RepositoryBranchText, "alt");
            Check("branch-status", vm.StatusMessage, "已切到分支 alt");
            vm.SelectedBranch = "work";
            Check("branch-switched-back", vm.RepositoryBranchText, "work");
            RunGit(root, "branch", "-D", "alt");

            // 分支面板：新建→切回→合并（无事可做）→删除，全程不新增提交，避免影响后面的推拉断言。
            vm.ToggleBranchPanelCommand.Execute(null);
            Check("branch-panel-open", vm.IsBranchPanelOpen ? "true" : "false", "true");
            Check("branch-panel-rows", string.Join(",", vm.BranchRows.Select(r => r.Name).OrderBy(n => n, StringComparer.Ordinal)), "work");
            Check("branch-panel-current-locked", vm.BranchRows.First(r => r.Name == "work").CanAct ? "true" : "false", "false");
            vm.NewBranchName = "panel-branch";
            vm.CreateBranchCommand.Execute(null);
            Check("branch-panel-created", vm.RepositoryBranchText, "panel-branch");
            Check("branch-panel-created-hint", vm.BranchPanelHint, "已新建并切到分支 panel-branch");
            vm.NewBranchName = "panel-branch";
            vm.CreateBranchCommand.Execute(null);
            Check("branch-panel-duplicate", vm.BranchPanelHint, "已经有分支 panel-branch 了。");
            vm.NewBranchName = "bad name";
            vm.CreateBranchCommand.Execute(null);
            Check("branch-panel-badname", vm.BranchPanelHint.StartsWith("git 不接受这个名字", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.NewBranchName = string.Empty;
            vm.BranchRows.First(r => r.Name == "work").SwitchCommand.Execute(null);
            Check("branch-panel-switched", vm.RepositoryBranchText, "work");
            vm.BranchRows.First(r => r.Name == "panel-branch").MergeCommand.Execute(null);
            Check("branch-panel-merge-preview-open", vm.IsMergeConfirmOpen ? "true" : "false", "true");
            Check("branch-panel-merge-preview-text", vm.MergePreviewText, "已经是最新的：这个分支没有要合进来的提交");
            vm.ConfirmMergeCommand.Execute(null);
            Check("branch-panel-merge-noop", vm.BranchPanelHint.StartsWith("已把 panel-branch 合进 work。", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("branch-panel-merge-cleanup-hint", vm.BranchPanelHint.Contains("可以在下面删掉 panel-branch", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("branch-panel-merge-closed", vm.IsMergeConfirmOpen ? "true" : "false", "false");
            vm.BranchRows.First(r => r.Name == "panel-branch").DeleteCommand.Execute(null);
            Check("branch-panel-deleted", vm.BranchRows.Any(r => r.Name == "panel-branch") ? "true" : "false", "false");
            Check("branch-panel-delete-hint", vm.BranchPanelHint, "已删除分支 panel-branch");
            vm.CloseBranchPanelCommand.Execute(null);
            Check("branch-panel-closed", vm.IsBranchPanelOpen ? "true" : "false", "false");

            // 分支增强（独立临时仓库）：起点、脏工作区三选一、合并策略与预演。
            var branchRoot2 = Path.Combine(Path.GetTempPath(), $"gitdesk-branch2-{Guid.NewGuid():N}");
            Directory.CreateDirectory(branchRoot2);
            RunGit(branchRoot2, "init", "-b", "main");
            File.WriteAllText(Path.Combine(branchRoot2, "a.txt"), "one" + Environment.NewLine);
            RunGit(branchRoot2, "add", "a.txt");
            RunGit(branchRoot2, "commit", "-m", "one");
            File.AppendAllText(Path.Combine(branchRoot2, "a.txt"), "two" + Environment.NewLine);
            RunGit(branchRoot2, "commit", "-am", "two");

            var fromPoint = service.CreateBranch(branchRoot2, "from-point", "HEAD~1", false, LocalGitService.DirtyWorktreeAction.Refuse, false);
            Check("branch-from-point-created", service.ReadBranches(branchRoot2).Contains("from-point", StringComparer.Ordinal) ? "true" : "false", "true");
            Check("branch-from-point-not-switched", fromPoint.Switched ? "true" : "false", "false");
            Check("branch-from-point-message", fromPoint.Message, "已新建分支 from-point（从 HEAD~1 起），没有切过去");

            File.AppendAllText(Path.Combine(branchRoot2, "a.txt"), "dirty" + Environment.NewLine);
            Check("branch-dirty-refuse", CatchMessage(() => service.CreateBranch(branchRoot2, "d-refuse", null, true, LocalGitService.DirtyWorktreeAction.Refuse, false)),
                "工作区还有未提交的改动：可以选“带上改动”或“先暂存再切”，也可以先提交。");
            var carried = service.CreateBranch(branchRoot2, "d-carry", null, true, LocalGitService.DirtyWorktreeAction.Carry, false);
            Check("branch-carry-switched", carried.Switched ? "true" : "false", "true");
            Check("branch-carry-kept-changes", RunGitOutput(branchRoot2, "status", "--porcelain=v1", "--untracked-files=no").Contains("a.txt", StringComparison.Ordinal) ? "true" : "false", "true");
            RunGit(branchRoot2, "checkout", "--", "a.txt");
            RunGit(branchRoot2, "switch", "main");

            File.AppendAllText(Path.Combine(branchRoot2, "a.txt"), "dirty-stash" + Environment.NewLine);
            var stashed = service.CreateBranch(branchRoot2, "d-stash", null, true, LocalGitService.DirtyWorktreeAction.Stash, false);
            Check("branch-stash-used", stashed.Stashed ? "true" : "false", "true");
            Check("branch-stash-restored", File.ReadAllText(Path.Combine(branchRoot2, "a.txt")).Contains("dirty-stash", StringComparison.Ordinal) ? "true" : "false", "true");
            RunGit(branchRoot2, "checkout", "--", "a.txt");
            RunGit(branchRoot2, "switch", "main");

            // 预演：ahead 比 main 多一个提交，应当"可以快进：1 个提交"。
            RunGit(branchRoot2, "switch", "-c", "ahead");
            File.AppendAllText(Path.Combine(branchRoot2, "b.txt"), "ahead" + Environment.NewLine);
            RunGit(branchRoot2, "add", "b.txt");
            RunGit(branchRoot2, "commit", "-m", "ahead-1");
            RunGit(branchRoot2, "switch", "main");
            var preview = service.PreviewMerge(branchRoot2, "ahead");
            Check("preview-can-ff", preview.CanFastForward ? "true" : "false", "true");
            Check("preview-count", preview.CommitCount.ToString(), "1");
            Check("preview-files", string.Join(",", preview.Files), "b.txt");
            Check("preview-message", preview.Message, "可以快进：1 个提交、1 个文件，没有冲突");

            var ff = service.MergeBranch(branchRoot2, "ahead", LocalGitService.GitMergeStrategy.FfOnly, null);
            Check("merge-ff-only-ok", ff.Ok ? "true" : "false", "true");
            Check("merge-ff-only-no-merge-commit", RunGitOutput(branchRoot2, "log", "-1", "--pretty=%s").Trim(), "ahead-1");

            // no-ff：强制生成合并提交，并采用可编辑的合并信息。
            RunGit(branchRoot2, "switch", "-c", "nff");
            File.AppendAllText(Path.Combine(branchRoot2, "c.txt"), "nff" + Environment.NewLine);
            RunGit(branchRoot2, "add", "c.txt");
            RunGit(branchRoot2, "commit", "-m", "nff-1");
            RunGit(branchRoot2, "switch", "main");
            service.MergeBranch(branchRoot2, "nff", LocalGitService.GitMergeStrategy.NoFf, "把 nff 合进来");
            Check("merge-noff-message", RunGitOutput(branchRoot2, "log", "-1", "--pretty=%s").Trim(), "把 nff 合进来");
            Check("merge-noff-parents", RunGitOutput(branchRoot2, "log", "-1", "--pretty=%p").Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Length.ToString(), "2");

            // squash：两个提交压成一个，提交信息用填的。
            RunGit(branchRoot2, "switch", "-c", "sq");
            File.AppendAllText(Path.Combine(branchRoot2, "d.txt"), "sq1" + Environment.NewLine);
            RunGit(branchRoot2, "add", "d.txt");
            RunGit(branchRoot2, "commit", "-m", "sq-1");
            File.AppendAllText(Path.Combine(branchRoot2, "d.txt"), "sq2" + Environment.NewLine);
            RunGit(branchRoot2, "commit", "-am", "sq-2");
            RunGit(branchRoot2, "switch", "main");
            var beforeSquash = RunGitOutput(branchRoot2, "rev-list", "--count", "HEAD").Trim();
            service.MergeBranch(branchRoot2, "sq", LocalGitService.GitMergeStrategy.Squash, "压扁 sq");
            Check("merge-squash-subject", RunGitOutput(branchRoot2, "log", "-1", "--pretty=%s").Trim(), "压扁 sq");
            Check("merge-squash-single-commit", RunGitOutput(branchRoot2, "rev-list", "--count", "HEAD").Trim(),
                (int.Parse(beforeSquash) + 1).ToString());

            // 预演冲突 + ff-only 拦住：两边改同一行。
            RunGit(branchRoot2, "switch", "-c", "conf");
            File.WriteAllText(Path.Combine(branchRoot2, "a.txt"), "from conf" + Environment.NewLine);
            RunGit(branchRoot2, "commit", "-am", "conf-side");
            RunGit(branchRoot2, "switch", "main");
            File.WriteAllText(Path.Combine(branchRoot2, "a.txt"), "from main" + Environment.NewLine);
            RunGit(branchRoot2, "commit", "-am", "main-side");
            var conflictPreview = service.PreviewMerge(branchRoot2, "conf");
            Check("preview-conflicts", string.Join(",", conflictPreview.Conflicts), "a.txt");
            Check("preview-conflict-message", conflictPreview.Message.Contains("会冲突", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("merge-ff-only-refused", CatchMessage(() => service.MergeBranch(branchRoot2, "conf", LocalGitService.GitMergeStrategy.FfOnly, null)).Contains("fast-forward", StringComparison.OrdinalIgnoreCase) ? "true" : "false", "true");
            Check("merge-ff-only-untouched", RunGitOutput(branchRoot2, "log", "-1", "--pretty=%s").Trim(), "main-side");

            // 名字实时校验 + 从远程分支起（带 --track）。
            Check("branch-name-empty-ok", service.CheckBranchName(branchRoot2, "  "), string.Empty);
            Check("branch-name-ok", service.CheckBranchName(branchRoot2, "feature/x"), string.Empty);
            Check("branch-name-bad", service.CheckBranchName(branchRoot2, "bad name"), "git 不接受这个名字：bad name");
            Check("branch-name-duplicate", service.CheckBranchName(branchRoot2, "main"), "已经有分支 main 了。");

            // 切分支后要看子模块状态：有子模块报行数，没有就是空。
            var subSrc = Path.Combine(Path.GetTempPath(), $"gitdesk-subsrc-{Guid.NewGuid():N}");
            Directory.CreateDirectory(subSrc);
            RunGit(subSrc, "init", "-b", "main");
            File.WriteAllText(Path.Combine(subSrc, "s.txt"), "sub" + Environment.NewLine);
            RunGit(subSrc, "add", "s.txt");
            RunGit(subSrc, "commit", "-m", "sub");
            var subRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-sub-{Guid.NewGuid():N}");
            Directory.CreateDirectory(subRoot);
            RunGit(subRoot, "init", "-b", "main");
            File.WriteAllText(Path.Combine(subRoot, "m.txt"), "main" + Environment.NewLine);
            RunGit(subRoot, "add", "m.txt");
            RunGit(subRoot, "commit", "-m", "main");
            RunGit(subRoot, "-c", "protocol.file.allow=always", "submodule", "add", subSrc, "sub");
            RunGit(subRoot, "commit", "-m", "add-sub");
            Check("submodule-status-count", service.ReadSubmoduleStatus(subRoot).Count.ToString(), "1");
            Check("submodule-status-empty", service.ReadSubmoduleStatus(branchRoot2).Count.ToString(), "0");
            DeleteDirectoryBestEffort(subRoot);
            DeleteDirectoryBestEffort(subSrc);

            var remoteRoot2 = Path.Combine(Path.GetTempPath(), $"gitdesk-branch2-remote-{Guid.NewGuid():N}");
            Directory.CreateDirectory(remoteRoot2);
            RunGit(remoteRoot2, "init", "--bare", "-b", "main");
            RunGit(branchRoot2, "remote", "add", "origin", remoteRoot2);
            RunGit(branchRoot2, "push", "-u", "origin", "main");
            Check("remote-refs-listed", string.Join(",", service.ReadRemoteBranchRefs(branchRoot2)).Contains("origin/main", StringComparison.Ordinal) ? "true" : "false", "true");
            var fromRemote = service.CreateBranch(branchRoot2, "from-remote", "origin/main", true, LocalGitService.DirtyWorktreeAction.Refuse, true);
            Check("branch-from-remote-switched", fromRemote.Switched ? "true" : "false", "true");
            Check("branch-from-remote-upstream", RunGitOutput(branchRoot2, "rev-parse", "--abbrev-ref", "from-remote@{upstream}").Trim(), "origin/main");
            RunGit(branchRoot2, "switch", "main");
            DeleteDirectoryBestEffort(remoteRoot2);
            // WORK-02：stash 存 / 列 / 看 / 应用 / 弹出 / 删除，冲突保留。
            var stashRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-stash-{Guid.NewGuid():N}");
            Directory.CreateDirectory(stashRoot);
            RunGit(stashRoot, "init", "-b", "main");
            File.WriteAllText(Path.Combine(stashRoot, "s.txt"), "one" + Environment.NewLine);
            RunGit(stashRoot, "add", "s.txt");
            RunGit(stashRoot, "commit", "-m", "one");
            Check("stash-list-empty", service.ReadStashes(stashRoot).Count.ToString(), "0");
            Check("stash-clean-refused", CatchMessage(() => service.SaveStash(stashRoot, "空", false)), "工作区是干净的，没有可暂存的改动。");

            File.WriteAllText(Path.Combine(stashRoot, "s.txt"), "from stash" + Environment.NewLine);
            var savedStash = service.SaveStash(stashRoot, "第一次", false);
            Check("stash-saved-ref", savedStash.Ref, "stash@{0}");
            Check("stash-saved-message", savedStash.Message.Contains("第一次", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("stash-saved-clean", RunGitOutput(stashRoot, "status", "--porcelain=v1").Trim(), string.Empty);
            Check("stash-diff-text", service.ReadStashDiff(stashRoot, 0).Contains("+from stash", StringComparison.Ordinal) ? "true" : "false", "true");

            var applied = service.ApplyStash(stashRoot, 0, false);
            Check("stash-apply-ok", applied.Ok ? "true" : "false", "true");
            Check("stash-apply-keeps-stash", service.ReadStashes(stashRoot).Count.ToString(), "1");
            Check("stash-apply-restored", File.ReadAllText(Path.Combine(stashRoot, "s.txt")).Contains("from stash", StringComparison.Ordinal) ? "true" : "false", "true");
            RunGit(stashRoot, "checkout", "--", "s.txt");

            var popped = service.ApplyStash(stashRoot, 0, true);
            Check("stash-pop-message", popped.Message, "已弹出 stash@{0}（stash 已删除）");
            Check("stash-pop-removed", service.ReadStashes(stashRoot).Count.ToString(), "0");
            RunGit(stashRoot, "checkout", "--", "s.txt");

            // 未跟踪文件也能一起存进去，弹出来还在。
            File.WriteAllText(Path.Combine(stashRoot, "u.txt"), "untracked" + Environment.NewLine);
            var untrackedStash = service.SaveStash(stashRoot, "带未跟踪", true);
            Check("stash-untracked-count", untrackedStash.UntrackedCount.ToString(), "1");
            Check("stash-untracked-gone", File.Exists(Path.Combine(stashRoot, "u.txt")) ? "true" : "false", "false");
            Check("stash-untracked-diff", service.ReadStashDiff(stashRoot, 0).Contains("+untracked", StringComparison.Ordinal) ? "true" : "false", "true");
            service.ApplyStash(stashRoot, 0, true);
            Check("stash-untracked-back", File.Exists(Path.Combine(stashRoot, "u.txt")) ? "true" : "false", "true");
            File.Delete(Path.Combine(stashRoot, "u.txt"));

            // 应用冲突：stash 必须留着，交给人处理完再决定 drop。
            File.WriteAllText(Path.Combine(stashRoot, "s.txt"), "conflict stash" + Environment.NewLine);
            service.SaveStash(stashRoot, "冲突前", false);
            File.WriteAllText(Path.Combine(stashRoot, "s.txt"), "from head" + Environment.NewLine);
            RunGit(stashRoot, "commit", "-am", "head-side");
            var conflictedStash = service.ApplyStash(stashRoot, 0, false);
            Check("stash-apply-conflict", conflictedStash.Conflicted ? "true" : "false", "true");
            Check("stash-conflict-keeps", service.ReadStashes(stashRoot).Count.ToString(), "1");
            Check("stash-conflict-message", conflictedStash.Message.Contains("stash 没删", StringComparison.Ordinal) ? "true" : "false", "true");
            RunGit(stashRoot, "reset", "--hard", "HEAD");
            service.DropStash(stashRoot, 0);
            Check("stash-dropped", service.ReadStashes(stashRoot).Count.ToString(), "0");
            DeleteDirectoryBestEffort(stashRoot);

            DeleteDirectoryBestEffort(branchRoot2);

            // 分支写操作（独立临时仓库，不碰上面的提交计数）：合并冲突停现场、普通删被拒、强删放行、删当前被拒。
            var branchRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-branch-{Guid.NewGuid():N}");
            Directory.CreateDirectory(branchRoot);
            RunGit(branchRoot, "init", "-b", "main");
            File.WriteAllText(Path.Combine(branchRoot, "n.txt"), "base" + Environment.NewLine);
            RunGit(branchRoot, "add", "n.txt");
            RunGit(branchRoot, "commit", "-m", "base");
            service.CreateBranch(branchRoot, "side", true);
            File.WriteAllText(Path.Combine(branchRoot, "n.txt"), "side" + Environment.NewLine);
            RunGit(branchRoot, "commit", "-am", "side-change");
            RunGit(branchRoot, "switch", "main");
            File.WriteAllText(Path.Combine(branchRoot, "n.txt"), "main" + Environment.NewLine);
            RunGit(branchRoot, "commit", "-am", "main-change");
            var mergeConflict = service.MergeBranch(branchRoot, "side");
            Check("branch-merge-conflict", mergeConflict.Conflicted ? "true" : "false", "true");
            Check("branch-merge-conflict-files", string.Join(",", mergeConflict.ConflictedFiles), "n.txt");
            Check("branch-merge-conflict-message", mergeConflict.Message, "合并没有一次做完：1 个文件冲突，已停在合并里，去冲突面板处理。");
            service.AbortMerge(branchRoot);
            Check("branch-merge-aborted", service.ReadBranches(branchRoot).Contains("side", StringComparer.Ordinal) ? "true" : "false", "true");
            var unmergedRefused = string.Empty;
            try
            {
                service.DeleteBranch(branchRoot, "side");
            }
            catch (InvalidOperationException ex)
            {
                unmergedRefused = ex.Message;
            }

            Check("branch-delete-unmerged-refused", unmergedRefused, "分支 side 上还有没合进当前分支的提交，直接删会把它们弄丢；确认不要了再用强制删除。");
            service.DeleteBranch(branchRoot, "side", true);
            Check("branch-delete-forced", service.ReadBranches(branchRoot).Contains("side", StringComparer.Ordinal) ? "true" : "false", "false");
            var currentRefused = string.Empty;
            try
            {
                service.DeleteBranch(branchRoot, "main", true);
            }
            catch (InvalidOperationException ex)
            {
                currentRefused = ex.Message;
            }

            Check("branch-delete-current-refused", currentRefused, "当前就在 main 上，先切到别的分支再删。");
            DeleteDirectoryBestEffort(branchRoot);

            // 远端：只读探测。用本地 bare 仓库冒充 origin，验通/验失败分类；地址带 token 的那条验脱敏。
            var remoteRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-remote-{Guid.NewGuid():N}");
            Directory.CreateDirectory(remoteRoot);
            RunGit(remoteRoot, "init", "--bare", "-b", "work");
            RunGit(root, "remote", "add", "origin", remoteRoot);
            RunGit(root, "push", "origin", "work");
            RunGit(root, "remote", "add", "backup", "https://user:secret-token@example.invalid/x.git");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("remote-count", vm.RepositoryRemotes.Count.ToString(), "2");
            Check("remote-names", string.Join(",", vm.RepositoryRemotes.Select(r => r.Name)), "backup,origin");
            Check("remote-has", vm.HasRemotes ? "true" : "false", "true");
            Check("remote-text", vm.RepositoryRemotesText.StartsWith("远端 2 个", StringComparison.Ordinal) ? "true" : "false", "true");
            var originRow = vm.RepositoryRemotes.First(r => r.Name == "origin");
            var backupRow = vm.RepositoryRemotes.First(r => r.Name == "backup");
            Check("remote-url", originRow.UrlText, remoteRoot);
            Check("remote-redacted", backupRow.UrlText.Contains("secret-token", StringComparison.Ordinal) ? "leaked" : "redacted", "redacted");
            Check("remote-redacted-shape", backupRow.UrlText, "https://***@example.invalid/x.git");
            var okProbe = vm.ProbeRemoteNow(originRow);
            Check("remote-probe-ok", okProbe.Ok ? "true" : "false", "true");
            Check("remote-probe-message", okProbe.Message, "连接正常，可见 1 个分支");
            Check("remote-probe-text", originRow.ProbeText, okProbe.Message);
            Check("remote-probe-status", vm.StatusMessage, "远端 origin：连接正常，可见 1 个分支");
            RunGit(root, "update-ref", "-d", "refs/remotes/origin/work");
            var fetchFirst = vm.FetchRemoteNow(originRow);
            Check("remote-fetch-first", fetchFirst.Ok ? "true" : "false", "true");
            Check("remote-fetch-first-count", fetchFirst.UpdatedRefs.ToString(), "1");
            Check("remote-fetch-first-text", originRow.FetchText, "已抓取，更新 1 个远端分支（本地分支与工作区未动）");
            Check("remote-fetch-status", vm.StatusMessage, "远端 origin：已抓取，更新 1 个远端分支（本地分支与工作区未动）");
            Check("remote-fetch-tracked",
                RunGitOutput(root, "rev-parse", "--verify", "refs/remotes/origin/work").Trim().Length > 0 ? "true" : "false", "true");
            Check("remote-fetch-clean-tree", RunGitOutput(root, "status", "--porcelain", "--untracked-files=no").Trim(), string.Empty);
            Check("remote-fetch-branch-kept", vm.RepositoryBranchText, "work");
            var fetchAgain = vm.FetchRemoteNow(originRow);
            Check("remote-fetch-again-count", fetchAgain.UpdatedRefs.ToString(), "0");
            Check("remote-fetch-again-text", fetchAgain.Message, "已抓取，远端没有新内容（本地分支与工作区未动）");
            Check("remote-fetch-again-status", vm.StatusMessage, "远端 origin：已抓取，远端没有新内容（本地分支与工作区未动）");
            RunGit(root, "remote", "add", "broken", Path.Combine(remoteRoot, "missing"));
            vm.RefreshRepositoryCommand.Execute(null);
            var brokenRow = vm.RepositoryRemotes.First(r => r.Name == "broken");
            var brokenProbe = vm.ProbeRemoteNow(brokenRow);
            Check("remote-probe-fail", brokenProbe.Ok ? "true" : "false", "false");
            Check("remote-probe-fail-class",
                brokenProbe.Message.StartsWith("仓库不存在或当前账号无权限", StringComparison.Ordinal) ? "true" : "false", "true");
            var brokenFetch = vm.FetchRemoteNow(brokenRow);
            Check("remote-fetch-fail", brokenFetch.Ok ? "true" : "false", "false");
            Check("remote-fetch-fail-class",
                brokenFetch.Message.StartsWith("抓取失败：远端仓库不存在", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("remote-fetch-fail-kind",
                brokenFetch.Diagnosis?.Kind.ToString() ?? "null", "RepositoryMissing");
            Check("remote-fetch-fail-no-retry",
                (brokenFetch.Diagnosis?.CanRetry ?? true) ? "true" : "false", "false");
            Check("remote-fetch-fail-status",
                vm.StatusMessage.StartsWith("远端 broken 抓取失败：", StringComparison.Ordinal) ? "true" : "false", "true");
            // 推送：没有上游先拒绝；设上游后推一个提交；再制造分叉验非快进与“落后”拦截。
            Check("push-no-upstream", vm.PushStatusText, "当前分支没有上游分支");
            Check("push-no-upstream-disabled", vm.CanPush ? "true" : "false", "false");
            Check("push-no-upstream-hint",
                vm.PushHintText.StartsWith("先建立跟踪", StringComparison.Ordinal) ? "true" : "false", "true");
            RunGit(root, "branch", "--set-upstream-to=origin/work", "work");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("push-upstream-text", vm.PushStatusText, "origin/work · 领先 0 · 落后 0");
            Check("push-idle-hint", vm.PushHintText, "没有待推送的提交");
            File.AppendAllText(Path.Combine(root, "b.txt"), "push one" + Environment.NewLine);
            RunGit(root, "add", "b.txt");
            RunGit(root, "commit", "-m", "push one");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("push-ahead-text", vm.PushStatusText, "origin/work · 领先 1 · 落后 0");
            Check("push-enabled", vm.CanPush ? "true" : "false", "true");
            Check("push-hint", vm.PushHintText, "将推送 1 个提交 · 不 force");
            vm.RequestPushCommand.Execute(null);
            Check("push-confirm-open", vm.IsPushConfirmOpen ? "true" : "false", "true");
            Check("push-confirm-title", vm.PushConfirmTitle, "推送到 origin/work？");
            Check("push-confirm-hint",
                vm.PushConfirmHint.StartsWith("将把 1 个提交推上去", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.CancelPushCommand.Execute(null);
            Check("push-confirm-cancel", vm.IsPushConfirmOpen ? "true" : "false", "false");
            var pushed = vm.PushNow();
            Check("push-ok", pushed.Ok ? "true" : "false", "true");
            Check("push-count", pushed.PushedCommits.ToString(), "1");
            Check("push-status", vm.StatusMessage, "已推送 1 个提交到 origin/work");
            Check("push-ahead-zero", vm.PushStatusText, "origin/work · 领先 0 · 落后 0");
            Check("push-disabled-after", vm.CanPush ? "true" : "false", "false");
            Check("push-remote-has", RunGitOutput(remoteRoot, "log", "-1", "--format=%s", "work").Trim(), "push one");

            File.AppendAllText(Path.Combine(root, "b.txt"), "push two" + Environment.NewLine);
            RunGit(root, "add", "b.txt");
            RunGit(root, "commit", "-m", "push two");
            var other = Path.Combine(Path.GetTempPath(), $"gitdesk-push-other-{Guid.NewGuid():N}");
            RunGit(Path.GetTempPath(), "clone", remoteRoot, other);
            RunGit(other, "config", "user.name", "GitDesk Other");
            RunGit(other, "config", "user.email", "other@local.test");
            File.AppendAllText(Path.Combine(other, "b.txt"), "remote two" + Environment.NewLine);
            RunGit(other, "add", "b.txt");
            RunGit(other, "commit", "-m", "remote two");
            RunGit(other, "push", "origin", "work");
            vm.RefreshRepositoryCommand.Execute(null);
            var rejected = vm.PushNow();
            Check("push-rejected", rejected.Ok ? "true" : "false", "false");
            Check("push-rejected-class",
                rejected.Message.StartsWith("推送失败：远端有更新的提交（非快进被拒）", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.FetchRemoteNow(vm.RepositoryRemotes.First(r => r.Name == "origin"));
            vm.RefreshRepositoryCommand.Execute(null);
            Check("push-behind-text", vm.PushStatusText, "origin/work · 领先 1 · 落后 1");
            Check("push-behind-disabled", vm.CanPush ? "true" : "false", "false");
            Check("push-behind-hint", vm.PushHintText, "分叉：领先 1 · 落后 1，普通推送会被拒；改写过度时可用“安全强制推送”");
            Check("push-behind-no-force", vm.CanForcePush ? "true" : "false", "true");
            var guarded = vm.PushNow();
            Check("push-behind-guarded", guarded.Ok ? "true" : "false", "false");
            Check("push-behind-message", guarded.Message, "推送失败：远端有 1 个本地没有的提交，先抓取并合并，再推送。");

            // 拉取：脏工作区拒绝；分叉冲突自动回退；快进与合并提交两条成功路径。
            File.AppendAllText(Path.Combine(root, "a.txt"), "dirty for pull" + Environment.NewLine);
            vm.RefreshRepositoryCommand.Execute(null);
            Check("pull-enabled-on-behind", vm.CanPull ? "true" : "false", "true");
            var pullDirty = vm.PullNow();
            Check("pull-dirty-refused", pullDirty.Ok ? "true" : "false", "false");
            Check("pull-dirty-message", pullDirty.Message, "拉取失败：工作区还有未提交的改动，先提交或撤销再拉取。");
            RunGit(root, "checkout", "--", "a.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            vm.RequestPullCommand.Execute(null);
            Check("pull-confirm-open", vm.IsPullConfirmOpen ? "true" : "false", "true");
            Check("pull-confirm-title", vm.PullConfirmTitle, "从 origin/work 拉取？");
            Check("pull-confirm-hint",
                vm.PullConfirmHint.StartsWith("远端有 1 个本地没有的提交", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.CancelPullCommand.Execute(null);
            Check("pull-confirm-cancel", vm.IsPullConfirmOpen ? "true" : "false", "false");
            var conflict = vm.PullNow();
            Check("pull-conflict", conflict.Ok ? "true" : "false", "false");
            Check("pull-conflict-message", conflict.Message,
                "拉取产生冲突：1 个文件（b.txt），已回退合并（仓库回到拉取前）；冲突需在命令行解决。");
            Check("pull-conflict-aborted", RunGitOutput(root, "rev-parse", "-q", "--verify", "MERGE_HEAD").Trim(), string.Empty);
            Check("pull-conflict-clean", RunGitOutput(root, "status", "--porcelain", "--untracked-files=no").Trim(), string.Empty);

            // 快进：本地回到上游，远端再加一个提交。
            RunGit(root, "reset", "--hard", "origin/work");
            RunGit(other, "pull", "--ff-only", "origin", "work");
            File.WriteAllText(Path.Combine(other, "c.txt"), "ff" + Environment.NewLine);
            RunGit(other, "add", "c.txt");
            RunGit(other, "commit", "-m", "remote ff");
            RunGit(other, "push", "origin", "work");
            vm.FetchRemoteNow(vm.RepositoryRemotes.First(r => r.Name == "origin"));
            vm.RefreshRepositoryCommand.Execute(null);
            Check("pull-ff-behind", vm.PushStatusText, "origin/work · 领先 0 · 落后 1");
            Check("pull-ff-enabled", vm.CanPull ? "true" : "false", "true");
            var fastForward = vm.PullNow();
            Check("pull-ff-ok", fastForward.Ok ? "true" : "false", "true");
            Check("pull-ff-count", fastForward.PulledCommits.ToString(), "1");
            Check("pull-ff-message", fastForward.Message, "已拉取 1 个提交（快进）");
            Check("pull-ff-file", File.Exists(Path.Combine(root, "c.txt")) ? "true" : "false", "true");
            Check("pull-ff-ahead-zero", vm.PushStatusText, "origin/work · 领先 0 · 落后 0");

            // 真分叉：两边各改不同文件，拉取生成合并提交。
            File.AppendAllText(Path.Combine(root, "c.txt"), "local merge" + Environment.NewLine);
            RunGit(root, "add", "c.txt");
            RunGit(root, "commit", "-m", "local merge");
            RunGit(other, "pull", "--ff-only", "origin", "work");
            File.WriteAllText(Path.Combine(other, "d.txt"), "remote merge" + Environment.NewLine);
            RunGit(other, "add", "d.txt");
            RunGit(other, "commit", "-m", "remote merge");
            RunGit(other, "push", "origin", "work");
            vm.FetchRemoteNow(vm.RepositoryRemotes.First(r => r.Name == "origin"));
            vm.RefreshRepositoryCommand.Execute(null);
            Check("pull-merge-behind", vm.PushStatusText, "origin/work · 领先 1 · 落后 1");
            var merged = vm.PullNow();
            Check("pull-merge-ok", merged.Ok ? "true" : "false", "true");
            Check("pull-merge-message", merged.Message, "已拉取 1 个提交（已生成合并提交）");
            Check("pull-merge-parents",
                RunGitOutput(root, "rev-list", "--parents", "-1", "HEAD").Trim().Split(' ').Length.ToString(), "3");
            Check("pull-merge-ahead", vm.PushStatusText, "origin/work · 领先 2 · 落后 0");
            DeleteDirectoryBestEffort(other);

            // 第二十九刀：多行提交信息与 --amend（改写最后一条提交，已推送的一律拒绝）。
            var amendSubjectBefore = RunGitOutput(root, "log", "-1", "--format=%s").Trim();
            var amendCountBefore = RunGitOutput(root, "rev-list", "--count", "HEAD").Trim();
            var amendMultiline = service.CommitStaged(root, "amend subject\n\nbody one\nbody two", true);
            Check("amend-multiline-hash", amendMultiline.Length > 0 ? "true" : "false", "true");
            Check("amend-multiline-subject", RunGitOutput(root, "log", "-1", "--format=%s").Trim(), "amend subject");
            Check("amend-multiline-body", RunGitOutput(root, "log", "-1", "--format=%b").Trim(), "body one\nbody two");
            Check("amend-multiline-count", RunGitOutput(root, "rev-list", "--count", "HEAD").Trim(), amendCountBefore);

            try
            {
                service.CommitStaged(root, string.Empty, true);
                Check("amend-nothing-refused", "no-throw", "没有已暂存的文件，先点“暂存”再提交。");
            }
            catch (Exception ex)
            {
                Check("amend-nothing-refused", ex.Message, "没有已暂存的文件，先点“暂存”再提交。");
            }

            // 空信息 = --no-edit：只把暂存内容并进去，标题与提交数量都不变。
            File.AppendAllText(Path.Combine(root, "b.txt"), "amend keep" + Environment.NewLine);
            RunGit(root, "add", "b.txt");
            var keptHash = service.CommitStaged(root, string.Empty, true);
            Check("amend-keep-subject", RunGitOutput(root, "log", "-1", "--format=%s").Trim(), "amend subject");
            Check("amend-keep-count", RunGitOutput(root, "rev-list", "--count", "HEAD").Trim(), amendCountBefore);
            Check("amend-keep-hash", keptHash, RunGitOutput(root, "rev-parse", "--short", "HEAD").Trim());
            Check("amend-keep-clean", RunGitOutput(root, "status", "--porcelain", "--untracked-files=no").Trim(), string.Empty);
            Check("amend-keep-content", RunGitOutput(root, "show", "HEAD:b.txt").Contains("amend keep", StringComparison.Ordinal) ? "true" : "false", "true");

            // 有信息 = 替换标题与正文，提交数量仍不变。
            File.AppendAllText(Path.Combine(root, "a.txt"), "amend replace" + Environment.NewLine);
            RunGit(root, "add", "a.txt");
            service.CommitStaged(root, "amend replaced\n\nnew body", true);
            Check("amend-replace-subject", RunGitOutput(root, "log", "-1", "--format=%s").Trim(), "amend replaced");
            Check("amend-replace-body", RunGitOutput(root, "log", "-1", "--format=%b").Trim(), "new body");
            Check("amend-replace-count", RunGitOutput(root, "rev-list", "--count", "HEAD").Trim(), amendCountBefore);

            try
            {
                service.CommitStaged(root, new string('x', 201), true);
                Check("amend-subject-too-long", "no-throw", "提交标题最多 200 个字符");
            }
            catch (Exception ex)
            {
                Check("amend-subject-too-long",
                    ex.Message.StartsWith("提交标题最多 200 个字符", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            try
            {
                service.CommitStaged(root, "\nbody only", true);
                Check("amend-empty-subject", "no-throw", "第一行是提交标题，不能为空。");
            }
            catch (Exception ex)
            {
                Check("amend-empty-subject", ex.Message, "第一行是提交标题，不能为空。");
            }

            try
            {
                service.CommitStaged(root, string.Join('\n', Enumerable.Repeat("line", 41)), true);
                Check("amend-too-many-lines", "no-throw", "提交信息最多 40 行");
            }
            catch (Exception ex)
            {
                Check("amend-too-many-lines",
                    ex.Message.StartsWith("提交信息最多 40 行", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            // VM：按钮文案随输入变化，确认框走 Request/Cancel/Confirm，状态栏给“并入/改写”两种口径。
            vm.RefreshRepositoryCommand.Execute(null);
            vm.CommitMessage = "vm amend\n\nline two";
            Check("amend-stat-visible", vm.HasCommitMessageStat ? "true" : "false", "true");
            Check("amend-stat-text",
                vm.CommitMessageStatText.Contains("正文 1 行", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("amend-label-typed", vm.AmendLabel, "改写最后一条提交");
            vm.CommitMessage = string.Empty;
            Check("amend-label-empty", vm.AmendLabel, "并入最后一次提交");
            Check("amend-stat-hidden", vm.HasCommitMessageStat ? "true" : "false", "false");

            File.AppendAllText(Path.Combine(root, "b.txt"), "vm amend" + Environment.NewLine);
            RunGit(root, "add", "b.txt");
            vm.RefreshRepositoryCommand.Execute(null);
            vm.RequestAmendCommand.Execute(null);
            Check("amend-confirm-open", vm.IsAmendConfirmOpen ? "true" : "false", "true");
            Check("amend-confirm-title", vm.AmendConfirmTitle, "并入最后一次提交？");
            Check("amend-confirm-hint",
                vm.AmendConfirmHint.Contains("保留原提交信息不变", StringComparison.Ordinal) ? "true" : "false", "true");
            vm.CancelAmendCommand.Execute(null);
            Check("amend-confirm-cancel", vm.IsAmendConfirmOpen ? "true" : "false", "false");
            vm.RequestAmendCommand.Execute(null);
            vm.ConfirmAmendCommand.Execute(null);
            Check("amend-vm-keep-subject", RunGitOutput(root, "log", "-1", "--format=%s").Trim(), "amend replaced");
            Check("amend-vm-keep-count", RunGitOutput(root, "rev-list", "--count", "HEAD").Trim(), amendCountBefore);
            Check("amend-vm-status",
                vm.StatusMessage.EndsWith("（原信息不变）", StringComparison.Ordinal) ? "true" : vm.StatusMessage, "true");

            // 已推送的最后一条：直接拒绝，不弹确认框。
            RunGit(root, "push", "origin", "work");
            vm.RefreshRepositoryCommand.Execute(null);
            var amendBlock = service.ReadAmendBlock(root);
            Check("amend-blocked-has-upstream",
                amendBlock.Contains("已经在 origin/work 上", StringComparison.Ordinal) ? "true" : amendBlock, "true");
            try
            {
                service.CommitStaged(root, "sneaky", true);
                Check("amend-blocked-refused", "no-throw", "true");
            }
            catch (Exception ex)
            {
                Check("amend-blocked-refused",
                    ex.Message.Contains("不改写已推送的历史", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            vm.CommitMessage = "should not pass";
            vm.RequestAmendCommand.Execute(null);
            Check("amend-blocked-no-dialog", vm.IsAmendConfirmOpen ? "true" : "false", "false");
            Check("amend-blocked-status",
                vm.StatusMessage.StartsWith("不能改写：", StringComparison.Ordinal) ? "true" : vm.StatusMessage, "true");
            vm.CommitMessage = string.Empty;

            // 空仓库：没有 HEAD，就没有可改写的对象。
            var emptyRepo = Path.Combine(Path.GetTempPath(), $"gitdesk-amend-empty-{Guid.NewGuid():N}");
            Directory.CreateDirectory(emptyRepo);
            RunGit(emptyRepo, "init", "-b", "work");
            try
            {
                service.CommitStaged(emptyRepo, "no head", true);
                Check("amend-no-head", "no-throw", "仓库还没有提交，没有可以改写的对象。");
            }
            catch (Exception ex)
            {
                Check("amend-no-head", ex.Message, "仓库还没有提交，没有可以改写的对象。");
            }

            DeleteDirectoryBestEffort(emptyRepo);

            // 第三十刀：冲突解决入口——保留合并现场、三方预览、整份用一侧解决、完成合并、放弃合并。
            var conflictOther = Path.Combine(Path.GetTempPath(), $"gitdesk-conflict-other-{Guid.NewGuid():N}");
            RunGit(Path.GetTempPath(), "clone", remoteRoot, conflictOther);
            RunGit(conflictOther, "config", "user.name", "GitDesk ConflictOther");
            RunGit(conflictOther, "config", "user.email", "conflict@local.test");
            File.WriteAllText(Path.Combine(root, "b.txt"), "local line" + Environment.NewLine);
            RunGit(root, "add", "b.txt");
            RunGit(root, "commit", "-m", "local conflict");
            File.WriteAllText(Path.Combine(conflictOther, "b.txt"), "remote line" + Environment.NewLine);
            RunGit(conflictOther, "add", "b.txt");
            RunGit(conflictOther, "commit", "-m", "remote conflict");
            RunGit(conflictOther, "push", "origin", "work");
            vm.RefreshRepositoryCommand.Execute(null);
            vm.FetchRemoteNow(vm.RepositoryRemotes.First(r => r.Name == "origin"));
            vm.RefreshRepositoryCommand.Execute(null);
            Check("merge-clean-state", vm.HasMergeConflict ? "true" : "false", "false");
            Check("merge-keep-option", vm.KeepPullConflict ? "true" : "false", "false");
            vm.KeepPullConflict = true;
            var keptPull = vm.PullNow();
            Check("merge-kept-flag", keptPull.ConflictKept ? "true" : "false", "true");
            Check("merge-kept-ok", keptPull.Ok ? "true" : "false", "false");
            Check("merge-kept-message",
                keptPull.Message.Contains("已保留合并现场", StringComparison.Ordinal) ? "true" : keptPull.Message, "true");
            Check("merge-marker", RunGitOutput(root, "rev-parse", "-q", "--verify", "MERGE_HEAD").Trim().Length > 0 ? "true" : "false", "true");
            Check("merge-panel-visible", vm.HasMergeConflict ? "true" : "false", "true");
            Check("merge-conflict-count", vm.MergeConflicts.Count.ToString(), "1");
            Check("merge-conflict-path", vm.MergeConflicts[0].Path, "b.txt");
            Check("merge-conflict-code", vm.MergeConflicts[0].CodeText, "双方都改");
            Check("merge-panel-text",
                vm.MergeConflictText.Contains("1 个冲突文件", StringComparison.Ordinal) ? "true" : vm.MergeConflictText, "true");
            Check("merge-complete-disabled", vm.CanCompleteMerge ? "true" : "false", "false");
            var conflictedRow = vm.RepositoryFiles.FirstOrDefault(file => file.Path == "b.txt");
            Check("merge-file-no-stage",
                conflictedRow is not null && !conflictedRow.ShowStage && !conflictedRow.ShowDiscard ? "true" : "false", "true");
            vm.StageAllChangesCommand.Execute(null);
            Check("merge-stage-all-refused", vm.StatusMessage, "还有 1 个冲突文件没解决，先在冲突面板里逐个处理。");

            try
            {
                service.CompleteMerge(root);
                Check("merge-complete-refused", "no-throw", "还有 1 个冲突文件没解决：b.txt。");
            }
            catch (Exception ex)
            {
                Check("merge-complete-refused", ex.Message, "还有 1 个冲突文件没解决：b.txt。");
            }

            vm.MergeConflicts[0].PreviewCommand.Execute(null);
            Check("merge-preview-open", vm.IsConflictPreviewOpen ? "true" : "false", "true");
            Check("merge-preview-title", vm.ConflictPreviewTitle, "冲突 b.txt");
            Check("merge-preview-ours",
                vm.ConflictOursText.Contains("local line", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("merge-preview-theirs",
                vm.ConflictTheirsText.Contains("remote line", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("merge-preview-base", vm.HasConflictBase ? "true" : "false", "true");
            vm.CloseConflictPreviewCommand.Execute(null);
            Check("merge-preview-closed", vm.IsConflictPreviewOpen ? "true" : "false", "false");

            vm.MergeConflicts[0].UseOursCommand.Execute(null);
            Check("merge-resolve-ours-list", vm.MergeConflicts.Count.ToString(), "0");
            Check("merge-resolve-ours-marker", RunGitOutput(root, "diff", "--name-only", "--diff-filter=U").Trim(), string.Empty);
            Check("merge-resolve-ours-content", File.ReadAllText(Path.Combine(root, "b.txt")).Trim(), "local line");
            Check("merge-resolve-ours-still-merging", vm.HasMergeConflict ? "true" : "false", "true");
            Check("merge-resolve-ours-can-complete", vm.CanCompleteMerge ? "true" : "false", "true");
            Check("merge-resolve-ours-status",
                vm.StatusMessage, "已用本地内容解决 b.txt");

            vm.CompleteMergeNowCommand.Execute(null);
            Check("merge-completed-panel", vm.HasMergeConflict ? "true" : "false", "false");
            Check("merge-completed-parents",
                RunGitOutput(root, "rev-list", "--parents", "-1", "HEAD").Trim().Split(' ').Length.ToString(), "3");
            Check("merge-completed-content", File.ReadAllText(Path.Combine(root, "b.txt")).Trim(), "local line");
            Check("merge-completed-status",
                vm.StatusMessage.StartsWith("已完成合并 ", StringComparison.Ordinal) ? "true" : vm.StatusMessage, "true");

            // 第二轮：解决时用对方的内容，然后放弃合并，仓库必须回到拉取前。
            RunGit(root, "push", "origin", "work");
            RunGit(conflictOther, "pull", "--ff-only", "origin", "work");
            File.WriteAllText(Path.Combine(root, "a.txt"), "local abort" + Environment.NewLine);
            RunGit(root, "add", "a.txt");
            RunGit(root, "commit", "-m", "local abort");
            File.WriteAllText(Path.Combine(conflictOther, "a.txt"), "remote abort" + Environment.NewLine);
            RunGit(conflictOther, "add", "a.txt");
            RunGit(conflictOther, "commit", "-m", "remote abort");
            RunGit(conflictOther, "push", "origin", "work");
            vm.RefreshRepositoryCommand.Execute(null);
            vm.FetchRemoteNow(vm.RepositoryRemotes.First(r => r.Name == "origin"));
            vm.RefreshRepositoryCommand.Execute(null);
            vm.PullNow();
            Check("merge-second-conflict", vm.HasMergeConflict ? "true" : "false", "true");
            vm.MergeConflicts[0].PreviewCommand.Execute(null);
            Check("merge-edit-prefill",
                vm.ConflictEditText.Contains("<<<<<<<", StringComparison.Ordinal)
                && vm.ConflictEditText.Contains("local abort", StringComparison.Ordinal)
                && vm.ConflictEditText.Contains("remote abort", StringComparison.Ordinal) ? "true" : vm.ConflictEditText, "true");
            Check("merge-edit-stat",
                vm.ConflictEditStatText.Contains("还残留 1 处冲突标记，保存会被拦下", StringComparison.Ordinal) ? "true" : vm.ConflictEditStatText, "true");
            Check("merge-edit-target", vm.ConflictEditTargetPath, "a.txt");
            Check("merge-blocks-count", vm.ConflictBlocks.Count.ToString(), "1");
            Check("merge-blocks-hint",
                vm.ConflictBlockHint.Contains("1 处", StringComparison.Ordinal) ? "true" : vm.ConflictBlockHint, "true");
            Check("merge-blocks-ours-preview", vm.ConflictBlocks[0].OursText, "local abort");
            Check("merge-blocks-theirs-preview", vm.ConflictBlocks[0].TheirsText, "remote abort");

            vm.FillConflictOursCommand.Execute(null);
            Check("merge-edit-fill-ours", vm.ConflictEditText.Trim(), "local abort");
            Check("merge-blocks-cleared", vm.ConflictBlocks.Count.ToString(), "0");
            Check("merge-blocks-cleared-hint", vm.ConflictBlockHint, "正文里已经没有冲突标记了");

            vm.ConflictEditText = "head" + Environment.NewLine
                + "<<<<<<< HEAD" + Environment.NewLine + "L1" + Environment.NewLine
                + "=======" + Environment.NewLine + "R1" + Environment.NewLine + ">>>>>>> origin/work" + Environment.NewLine
                + "mid" + Environment.NewLine
                + "<<<<<<< HEAD" + Environment.NewLine + "L2" + Environment.NewLine
                + "=======" + Environment.NewLine + "R2" + Environment.NewLine + ">>>>>>> origin/work" + Environment.NewLine
                + "tail" + Environment.NewLine;
            Check("merge-all-blocks-count", vm.ConflictBlocks.Count.ToString(), "2");
            Check("merge-all-blocks-hint",
                vm.ConflictBlockHint.Contains("2 处", StringComparison.Ordinal) ? "true" : vm.ConflictBlockHint, "true");
            vm.ConflictBlocksAllTheirsCommand.Execute(null);
            Check("merge-all-theirs-text",
                vm.ConflictEditText.Replace("\r\n", "\n").TrimEnd('\n'), "head\nR1\nmid\nR2\ntail");
            Check("merge-all-theirs-blocks", vm.ConflictBlocks.Count.ToString(), "0");
            Check("merge-all-theirs-status",
                vm.StatusMessage, "已把 2 处冲突块全部选为“对方的”（块外内容原样保留）");
            vm.ConflictBlocksAllOursCommand.Execute(null);
            Check("merge-all-no-blocks", vm.StatusMessage, "正文里没有冲突块可以选边");

            vm.MergeConflicts[0].PreviewCommand.Execute(null);
            Check("merge-blocks-reopened", vm.ConflictBlocks.Count.ToString(), "1");
            vm.ConflictBlocksAllOursCommand.Execute(null);
            Check("merge-all-ours-text", vm.ConflictEditText.Replace("\r\n", "\n").TrimEnd('\n'), "local abort");
            Check("merge-all-ours-status",
                vm.StatusMessage, "已把 1 处冲突块全部选为“我的”（块外内容原样保留）");
            vm.MergeConflicts[0].PreviewCommand.Execute(null);
            Check("merge-blocks-reopened-again", vm.ConflictBlocks.Count.ToString(), "1");
            vm.ConflictBlocks[0].ChooseTheirsCommand.Execute(null);
            Check("merge-block-chose-theirs", vm.ConflictEditText.Trim(), "remote abort");
            Check("merge-block-chose-theirs-blocks", vm.ConflictBlocks.Count.ToString(), "0");
            Check("merge-block-chose-theirs-status", vm.StatusMessage, "第 1 处已选“对方的”");
            Check("merge-block-no-marker-stat",
                vm.ConflictEditStatText.Contains("残留冲突标记", StringComparison.Ordinal) ? "true" : "false", "false");

            // 保存前硬拦：正文里还有标记就不写盘，避免把标记 add 进索引当成“已解决”。
            vm.MergeConflicts[0].PreviewCommand.Execute(null);
            Check("merge-guard-blocks", vm.ConflictBlocks.Count.ToString(), "1");
            Check("merge-guard-stat",
                vm.ConflictEditStatText.Contains("还残留 1 处冲突标记，保存会被拦下", StringComparison.Ordinal) ? "true" : vm.ConflictEditStatText, "true");
            vm.SaveConflictEditCommand.Execute(null);
            Check("merge-guard-blocked-flag", vm.HasConflictSaveBlocked ? "true" : "false", "true");
            Check("merge-guard-blocked-text",
                vm.ConflictSaveBlockedText, "还有 1 处冲突块没选边（正文里残留冲突标记），先选完或手动删掉标记再保存");
            Check("merge-guard-status", vm.StatusMessage, vm.ConflictSaveBlockedText);
            Check("merge-guard-file-untouched",
                File.ReadAllText(Path.Combine(root, "a.txt")).Contains("<<<<<<<", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("merge-guard-still-conflicted", vm.MergeConflicts.Count.ToString(), "1");
            Check("merge-guard-preview-open", vm.IsConflictPreviewOpen ? "true" : "false", "true");
            Check("merge-guard-still-unmerged",
                RunGitOutput(root, "diff", "--name-only", "--diff-filter=U").Trim(), "a.txt");
            vm.ConflictBlocks[0].ChooseTheirsCommand.Execute(null);
            Check("merge-guard-cleared", vm.HasConflictSaveBlocked ? "true" : "false", "false");
            Check("merge-guard-cleared-text", vm.ConflictSaveBlockedText, string.Empty);

            // 标记被改坏（认不出完整块）也要拦，不能当普通文本写进索引。
            vm.ConflictEditText = "half" + Environment.NewLine
                + "<<<<<<< HEAD" + Environment.NewLine + "L" + Environment.NewLine;
            Check("merge-guard-loose-blocks", vm.ConflictBlocks.Count.ToString(), "0");
            Check("merge-guard-loose-stat",
                vm.ConflictEditStatText.Contains("认不出完整块", StringComparison.Ordinal) ? "true" : vm.ConflictEditStatText, "true");
            vm.SaveConflictEditCommand.Execute(null);
            Check("merge-guard-loose-text",
                vm.ConflictSaveBlockedText, "正文里残留冲突标记但认不出完整块，先手动删掉标记再保存");
            Check("merge-guard-loose-untouched",
                File.ReadAllText(Path.Combine(root, "a.txt")).Contains("<<<<<<<", StringComparison.Ordinal) ? "true" : "false", "true");

            vm.ConflictEditText = "merged: local + remote" + Environment.NewLine;
            Check("merge-edit-marker-note",
                vm.ConflictEditStatText.Contains("残留冲突标记", StringComparison.Ordinal) ? "true" : "false", "false");
            vm.SaveConflictEditCommand.Execute(null);
            Check("merge-edit-saved-content", File.ReadAllText(Path.Combine(root, "a.txt")).Trim(), "merged: local + remote");
            Check("merge-edit-saved-list", vm.MergeConflicts.Count.ToString(), "0");
            Check("merge-edit-saved-preview", vm.IsConflictPreviewOpen ? "true" : "false", "false");
            Check("merge-edit-saved-marker", RunGitOutput(root, "diff", "--name-only", "--diff-filter=U").Trim(), string.Empty);
            Check("merge-edit-saved-can-complete", vm.CanCompleteMerge ? "true" : "false", "true");
            Check("merge-edit-saved-status",
                vm.StatusMessage, "已用编辑后的内容解决 a.txt（1 行）");

            try
            {
                service.ResolveConflictWithContent(root, "../evil.txt", "x");
                Check("merge-edit-traversal", "no-throw", "拒绝执行不安全的路径");
            }
            catch (Exception ex)
            {
                Check("merge-edit-traversal",
                    ex.Message.StartsWith("拒绝执行不安全的路径", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            try
            {
                service.ResolveConflictWithContent(root, "b.txt", "x");
                Check("merge-edit-not-conflicted", "no-throw", "b.txt 已经不在冲突清单里，先刷新仓库。");
            }
            catch (Exception ex)
            {
                Check("merge-edit-not-conflicted", ex.Message, "b.txt 已经不在冲突清单里，先刷新仓库。");
            }

            var simpleBlocks = LocalGitService.ParseConflictBlocks(
                "a" + Environment.NewLine
                + "<<<<<<< HEAD" + Environment.NewLine
                + "mine" + Environment.NewLine
                + "=======" + Environment.NewLine
                + "theirs" + Environment.NewLine
                + ">>>>>>> origin/work" + Environment.NewLine
                + "c" + Environment.NewLine);
            Check("merge-parse-simple-count", simpleBlocks.Count.ToString(), "1");
            Check("merge-parse-simple-ours", simpleBlocks[0].Ours, "mine");
            Check("merge-parse-simple-theirs", simpleBlocks[0].Theirs, "theirs");

            var diff3Blocks = LocalGitService.ParseConflictBlocks(
                "<<<<<<< HEAD" + Environment.NewLine
                + "mine" + Environment.NewLine
                + "||||||| base" + Environment.NewLine
                + "old" + Environment.NewLine
                + "=======" + Environment.NewLine
                + "theirs" + Environment.NewLine
                + ">>>>>>> origin/work" + Environment.NewLine);
            Check("merge-parse-diff3-count", diff3Blocks.Count.ToString(), "1");
            Check("merge-parse-diff3-ours", diff3Blocks[0].Ours, "mine");
            Check("merge-parse-diff3-theirs", diff3Blocks[0].Theirs, "theirs");
            Check("merge-parse-two-blocks",
                LocalGitService.ParseConflictBlocks(
                    "<<<<<<< a" + Environment.NewLine + "l" + Environment.NewLine + "=======" + Environment.NewLine
                    + "r" + Environment.NewLine + ">>>>>>> b" + Environment.NewLine
                    + "mid" + Environment.NewLine
                    + "<<<<<<< a" + Environment.NewLine + "l2" + Environment.NewLine + "=======" + Environment.NewLine
                    + "r2" + Environment.NewLine + ">>>>>>> b" + Environment.NewLine).Count.ToString(), "2");
            Check("merge-parse-incomplete",
                LocalGitService.ParseConflictBlocks(
                    "<<<<<<< a" + Environment.NewLine + "l" + Environment.NewLine + "=======" + Environment.NewLine
                    + "r" + Environment.NewLine).Count.ToString(), "0");

            try
            {
                service.ReadConflictMerged(root, "b.txt");
                Check("merge-merged-not-conflicted", "no-throw", "b.txt 不在冲突清单里，先刷新仓库。");
            }
            catch (Exception ex)
            {
                Check("merge-merged-not-conflicted", ex.Message, "b.txt 不在冲突清单里，先刷新仓库。");
            }

            vm.RequestAbortMergeCommand.Execute(null);
            Check("merge-abort-confirm", vm.IsAbortMergeConfirmOpen ? "true" : "false", "true");
            vm.CancelAbortMergeCommand.Execute(null);
            Check("merge-abort-cancel", vm.IsAbortMergeConfirmOpen ? "true" : "false", "false");
            vm.RequestAbortMergeCommand.Execute(null);
            vm.ConfirmAbortMergeCommand.Execute(null);
            Check("merge-abort-panel", vm.HasMergeConflict ? "true" : "false", "false");
            Check("merge-abort-marker", RunGitOutput(root, "rev-parse", "-q", "--verify", "MERGE_HEAD").Trim(), string.Empty);
            Check("merge-abort-restored", File.ReadAllText(Path.Combine(root, "a.txt")).Trim(), "local abort");
            Check("merge-abort-status", vm.StatusMessage, "已放弃合并，仓库回到拉取前");
            Check("merge-no-merge-state",
                service.ReadMergeState(root).InProgress ? "true" : "false", "false");

            // 第三轮：用「用对方的」整份解决，再放弃合并，两侧内容都要能回退。
            File.AppendAllText(Path.Combine(root, "a.txt"), "local three" + Environment.NewLine);
            RunGit(root, "add", "a.txt");
            RunGit(root, "commit", "-m", "local three");
            File.AppendAllText(Path.Combine(conflictOther, "a.txt"), "remote three" + Environment.NewLine);
            RunGit(conflictOther, "add", "a.txt");
            RunGit(conflictOther, "commit", "-m", "remote three");
            RunGit(conflictOther, "push", "origin", "work");
            vm.RefreshRepositoryCommand.Execute(null);
            vm.FetchRemoteNow(vm.RepositoryRemotes.First(r => r.Name == "origin"));
            vm.RefreshRepositoryCommand.Execute(null);
            vm.PullNow();
            Check("merge-third-conflict", vm.HasMergeConflict ? "true" : "false", "true");
            vm.MergeConflicts[0].UseTheirsCommand.Execute(null);
            var theirsContent = File.ReadAllText(Path.Combine(root, "a.txt"));
            Check("merge-resolve-theirs-content",
                theirsContent.Contains("remote abort", StringComparison.Ordinal)
                && theirsContent.Contains("remote three", StringComparison.Ordinal) ? "true" : theirsContent, "true");
            Check("merge-resolve-theirs-status", vm.StatusMessage, "已用远端内容解决 a.txt");
            vm.RequestAbortMergeCommand.Execute(null);
            vm.ConfirmAbortMergeCommand.Execute(null);
            Check("merge-third-abort-restored",
                File.ReadAllText(Path.Combine(root, "a.txt")).Contains("local three", StringComparison.Ordinal) ? "true" : "false", "true");

            // ---- 安全强制推送：只走 --force-with-lease ----
            RunGit(root, "fetch", "origin");
            RunGit(root, "reset", "--hard", "origin/work");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("force-push-baseline", vm.PushStatusText, "origin/work · 领先 0 · 落后 0");
            Check("force-push-idle", vm.CanForcePush ? "true" : "false", "false");
            File.WriteAllText(Path.Combine(root, "b.txt"), "rewritten locally" + Environment.NewLine);
            RunGit(root, "add", "b.txt");
            RunGit(root, "commit", "--amend", "-m", "rewritten local");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("force-push-diverged", vm.PushStatusText, "origin/work · 领先 1 · 落后 1");
            Check("force-push-enabled", vm.CanForcePush ? "true" : "false", "true");
            Check("force-push-plain-blocked", vm.CanPush ? "true" : "false", "false");
            Check("force-push-hint",
                vm.PushHintText.Contains("分叉", StringComparison.Ordinal) ? "true" : vm.PushHintText, "true");
            Check("force-push-label", vm.ForcePushLabel, "安全强制推送");
            vm.RequestForcePushCommand.Execute(null);
            Check("force-push-confirm-open", vm.IsForcePushConfirmOpen ? "true" : "false", "true");
            Check("force-push-confirm-title", vm.ForcePushConfirmTitle, "安全强制覆盖 origin/work？");
            Check("force-push-confirm-hint",
                vm.ForcePushConfirmHint.Contains("--force-with-lease", StringComparison.Ordinal) ? "true" : vm.ForcePushConfirmHint, "true");
            vm.CancelForcePushCommand.Execute(null);
            Check("force-push-confirm-cancel", vm.IsForcePushConfirmOpen ? "true" : "false", "false");

            var forced = vm.ForcePushNow();
            Check("force-push-ok", forced.Ok ? "true" : "false", "true");
            Check("force-push-message",
                forced.Message, "已安全强制推送 1 个提交到 origin/work（--force-with-lease，覆盖了 1 个远端提交）");
            Check("force-push-remote-head",
                RunGitOutput(remoteRoot, "rev-parse", "work").Trim(), RunGitOutput(root, "rev-parse", "HEAD").Trim());
            Check("force-push-clean-status", vm.PushStatusText, "origin/work · 领先 0 · 落后 0");
            Check("force-push-idle-again", vm.CanForcePush ? "true" : "false", "false");

            // 没有上游的分支：一律拒绝，不给“强制”留口子。
            RunGit(root, "switch", "-c", "noupstream");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("force-push-no-upstream", vm.CanForcePush ? "true" : "false", "false");
            try
            {
                service.ForcePush(root);
                Check("force-push-no-upstream-throws", "no-throw", "没有上游分支");
            }
            catch (Exception ex)
            {
                Check("force-push-no-upstream-throws",
                    ex.Message.Contains("没有上游分支", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            RunGit(root, "switch", "work");
            vm.RefreshRepositoryCommand.Execute(null);

            // 别人在我们上次抓取后又推了提交：lease 必须拦下，远端一个字节都不动。
            var staleOther = Path.Combine(Path.GetTempPath(), $"gitdesk-stale-{Guid.NewGuid():N}");
            RunGit(Path.GetTempPath(), "clone", remoteRoot, staleOther);
            RunGit(staleOther, "config", "user.name", "GitDesk SelfTest");
            RunGit(staleOther, "config", "user.email", "selftest@example.com");
            File.WriteAllText(Path.Combine(staleOther, "b.txt"), "someone else" + Environment.NewLine);
            RunGit(staleOther, "add", "b.txt");
            RunGit(staleOther, "commit", "-m", "someone else");
            RunGit(staleOther, "push", "origin", "work");
            File.WriteAllText(Path.Combine(root, "b.txt"), "local after stale" + Environment.NewLine);
            RunGit(root, "add", "b.txt");
            RunGit(root, "commit", "-m", "local after stale");
            vm.RefreshRepositoryCommand.Execute(null);
            var remoteBeforeStale = RunGitOutput(remoteRoot, "rev-parse", "work").Trim();
            var staleResult = vm.ForcePushNow();
            Check("force-push-stale-rejected", staleResult.Ok ? "true" : "false", "false");
            Check("force-push-stale-message",
                staleResult.Message.Contains("lease 校验不通过", StringComparison.Ordinal) ? "true" : staleResult.Message, "true");
            Check("force-push-stale-remote-untouched",
                RunGitOutput(remoteRoot, "rev-parse", "work").Trim(), remoteBeforeStale);
            DeleteDirectoryBestEffort(staleOther);

            // ---- 改写中间提交的信息（reword）----
            RunGit(root, "fetch", "origin");
            RunGit(root, "reset", "--hard", "origin/work");
            RunGit(root, "config", "user.name", "GitDesk SelfTest");
            RunGit(root, "config", "user.email", "selftest@example.com");
            for (var step = 1; step <= 3; step++)
            {
                File.WriteAllText(Path.Combine(root, "r.txt"), $"reword {step}" + Environment.NewLine);
                RunGit(root, "add", "r.txt");
                RunGit(root, "commit", "-m", $"reword step {step}");
            }

            vm.RefreshRepositoryCommand.Execute(null);
            var rewordHeadBefore = RunGitOutput(root, "rev-parse", "HEAD").Trim();
            var rewordCountBefore = RunGitOutput(root, "rev-list", "--count", "HEAD").Trim();
            var rewordMiddle = RunGitOutput(root, "rev-parse", "HEAD~1").Trim();
            var rewordAuthorBefore = RunGitOutput(root, "log", "-1", "--format=%an|%ae|%aI", rewordMiddle).Trim();
            Check("reword-list-top", vm.RepositoryCommits[0].Subject, "reword step 3");

            try
            {
                service.RewordCommit(root, "origin/work", "nope");
                Check("reword-pushed-refused", "no-throw", "已经在 origin/work 上了");
            }
            catch (Exception ex)
            {
                Check("reword-pushed-refused",
                    ex.Message.Contains("已经在 origin/work 上了", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            File.WriteAllText(Path.Combine(root, "r.txt"), "dirty" + Environment.NewLine);
            try
            {
                service.RewordCommit(root, rewordMiddle, "nope");
                Check("reword-dirty-refused", "no-throw", "工作区还有未提交的改动");
            }
            catch (Exception ex)
            {
                Check("reword-dirty-refused",
                    ex.Message.Contains("工作区还有未提交的改动", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            RunGit(root, "restore", "r.txt");
            try
            {
                service.RewordCommit(root, rewordMiddle, "   " + Environment.NewLine + "body");
                Check("reword-empty-title-refused", "no-throw", "第一行是提交标题，不能为空。");
            }
            catch (Exception ex)
            {
                Check("reword-empty-title-refused",
                    ex.Message.Contains("不能为空", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            Check("reword-head-untouched-after-refusals", RunGitOutput(root, "rev-parse", "HEAD").Trim(), rewordHeadBefore);

            var middleRow = vm.RepositoryCommits[1];
            Check("reword-row-enabled", middleRow.CanReword ? "true" : "false", "true");
                                                        Check("reword-row-pushed-hidden", vm.RepositoryCommits[3].CanReword ? "true" : "false", "false");
                                                        Check("reword-row-pushed-hidden-label",
                                                            vm.RepositoryCommits[3].Subject == RunGitOutput(root, "log", "-1", "--format=%s", "origin/work").Trim() ? "true" : "false",
                                                            "true");
            middleRow.RewordCommand.Execute(null);
            Check("reword-open", vm.IsRewordOpen ? "true" : "false", "true");
            Check("reword-target", vm.RewordTargetText, $"{middleRow.ShortHash} reword step 2");
            Check("reword-prefill", vm.RewordMessage, "reword step 2");
            Check("reword-stat", vm.RewordStatText, "1 行 · 13 字");
            Check("reword-hint",
                vm.RewordHint.Contains("第 2 条", StringComparison.Ordinal)
                && vm.RewordHint.Contains("1 条会被重放", StringComparison.Ordinal) ? "true" : vm.RewordHint, "true");
            Check("reword-can-confirm", vm.CanConfirmReword ? "true" : "false", "true");

            vm.RewordMessage = "   ";
            Check("reword-blank-disabled", vm.CanConfirmReword ? "true" : "false", "false");
            vm.RewordMessage = "reword step 2 v2";
            Check("reword-stat-v2", vm.RewordStatText, "1 行 · 16 字");
            vm.ConfirmRewordCommand.Execute(null);
            Check("reword-closed", vm.IsRewordOpen ? "true" : "false", "false");
            Check("reword-subject", RunGitOutput(root, "log", "-1", "--format=%s", "HEAD~1").Trim(), "reword step 2 v2");
            Check("reword-count", RunGitOutput(root, "rev-list", "--count", "HEAD").Trim(), rewordCountBefore);
            Check("reword-tree-unchanged", RunGitOutput(root, "diff", rewordHeadBefore, "HEAD", "--stat").Trim(), string.Empty);
            Check("reword-author-kept", RunGitOutput(root, "log", "-1", "--format=%an|%ae|%aI", "HEAD~1").Trim(), rewordAuthorBefore);
            Check("reword-head-changed",
                string.Equals(RunGitOutput(root, "rev-parse", "HEAD").Trim(), rewordHeadBefore, StringComparison.Ordinal) ? "true" : "false", "false");
            Check("reword-list-refreshed", vm.RepositoryCommits[1].Subject, "reword step 2 v2");
            Check("reword-status",
                vm.StatusMessage.StartsWith("已改写提交", StringComparison.Ordinal) ? "true" : vm.StatusMessage, "true");
            Check("reword-still-unpushed", vm.PushStatusText, "origin/work · 领先 3 · 落后 0");

            vm.KeepPullConflict = false;
            DeleteDirectoryBestEffort(conflictOther);

            RunGit(root, "remote", "remove", "origin");
            RunGit(root, "remote", "remove", "backup");
            RunGit(root, "remote", "remove", "broken");
            vm.RefreshRepositoryCommand.Execute(null);
            Check("remote-none", vm.HasRemotes ? "true" : "false", "false");
            Check("remote-none-text",
                vm.RepositoryRemotesText.StartsWith("本地配置里还没有远端", StringComparison.Ordinal) ? "true" : "false", "true");
            DeleteDirectoryBestEffort(remoteRoot);

            // ---- 工作区侧改名的启发式配对（git 只报“ D 旧 + ?? 新”）----
            RunGit(root, "reset", "--hard", "HEAD");
            File.WriteAllText(Path.Combine(root, "wt-old.txt"), "worktree rename body" + Environment.NewLine);
            RunGit(root, "add", "wt-old.txt");
            RunGit(root, "commit", "-m", "worktree rename base");
            vm.RefreshRepositoryCommand.Execute(null);
            var wtRowBaseline = vm.RepositoryFiles.Count;
            Check("wtrename-clean", vm.RepositoryFiles.Count.ToString(), wtRowBaseline.ToString());

            File.Move(Path.Combine(root, "wt-old.txt"), Path.Combine(root, "wt-new.txt"));
            vm.RefreshRepositoryCommand.Execute(null);
            var wtRow = vm.RepositoryFiles.FirstOrDefault(file => file.File.IsWorktreeRename);
            Check("wtrename-paired", wtRow is null ? "null" : "true", "true");
            Check("wtrename-single-row", vm.RepositoryFiles.Count.ToString(), (wtRowBaseline + 1).ToString());
            Check("wtrename-path", wtRow!.PathText, "wt-new.txt（原 wt-old.txt）");
            Check("wtrename-label", wtRow.Label, "重命名");
            Check("wtrename-code", wtRow.Code, " D");
            Check("wtrename-can-stage", wtRow.CanStage ? "true" : "false", "true");
            Check("wtrename-no-discard", wtRow.ShowDiscard ? "true" : "false", "false");
            Check("wtrename-restore-visible", wtRow.ShowRestoreRename ? "true" : "false", "true");
            Check("wtrename-untracked-count", vm.RepositoryStateText.StartsWith("1 处改动", StringComparison.Ordinal) ? "true" : vm.RepositoryStateText, "true");

            // 清场：把第一次改名撤掉，回干净状态（reset 恢复被删的旧文件，未跟踪的新文件手动删）。
            RunGit(root, "reset", "--hard", "HEAD");
            File.Delete(Path.Combine(root, "wt-new.txt"));

            // 内容不一样就不许配对：宁可显示成“删除 + 未跟踪”，也不猜。
            File.Delete(Path.Combine(root, "wt-old.txt"));
            File.WriteAllText(Path.Combine(root, "wt-other.txt"), "totally different" + Environment.NewLine);
            vm.RefreshRepositoryCommand.Execute(null);
            Check("wtrename-mismatch-not-paired",
                vm.RepositoryFiles.Any(file => file.File.IsWorktreeRename) ? "true" : "false", "false");
            Check("wtrename-mismatch-rows", vm.RepositoryFiles.Count.ToString(), (wtRowBaseline + 2).ToString());
            RunGit(root, "checkout", "--", "wt-old.txt");
            File.Delete(Path.Combine(root, "wt-other.txt"));

            // 还原旧名：只把文件搬回旧路径，索引全程没动。
            File.Move(Path.Combine(root, "wt-old.txt"), Path.Combine(root, "wt-new.txt"));
            vm.RefreshRepositoryCommand.Execute(null);
            var wtRestoreRow = vm.RepositoryFiles.First(file => file.File.IsWorktreeRename);
            wtRestoreRow.RestoreRenameCommand.Execute(null);
            Check("wtrename-confirm-open", vm.IsDiscardConfirmOpen ? "true" : "false", "true");
            Check("wtrename-confirm-title", vm.DiscardConfirmTitle, "还原旧名？");
            Check("wtrename-confirm-text",
                vm.DiscardConfirmText.Contains("这次改名还没进索引", StringComparison.Ordinal) ? "true" : vm.DiscardConfirmText, "true");
            vm.ConfirmDiscardCommand.Execute(null);
            Check("wtrename-confirm-closed", vm.IsDiscardConfirmOpen ? "true" : "false", "false");
            Check("wtrename-file-back", File.Exists(Path.Combine(root, "wt-old.txt")) ? "true" : "false", "true");
            Check("wtrename-file-moved", File.Exists(Path.Combine(root, "wt-new.txt")) ? "true" : "false", "false");
            Check("wtrename-rows-cleared", vm.RepositoryFiles.Count.ToString(), wtRowBaseline.ToString());
            Check("wtrename-status",
                vm.StatusMessage.StartsWith("已把", StringComparison.Ordinal) && vm.StatusMessage.Contains("索引没动", StringComparison.Ordinal)
                    ? "true" : vm.StatusMessage, "true");
            Check("wtrename-porcelain-clean",
                RunGitOutput(root, "status", "--porcelain=v1", "--", "wt-old.txt", "wt-new.txt").Trim(), string.Empty);

            // 配对后的行可以直接“暂存”：add 新旧两条路径，git 自己认出是一次改名。
            File.Move(Path.Combine(root, "wt-old.txt"), Path.Combine(root, "wt-new.txt"));
            vm.RefreshRepositoryCommand.Execute(null);
            vm.RepositoryFiles.First(file => file.File.IsWorktreeRename).StageCommand.Execute(null);
            var wtStagedRow = vm.RepositoryFiles.FirstOrDefault(file => file.Code == "R ");
            Check("wtrename-staged-code", wtStagedRow is null ? "null" : wtStagedRow.Code, "R ");
            Check("wtrename-staged-label", wtStagedRow!.Label, "重命名");
            Check("wtrename-staged-unstage", wtStagedRow.ShowUnstage ? "true" : "false", "true");
            RunGit(root, "reset", "--hard", "HEAD");
            RunGit(root, "status", "--porcelain=v1");
            vm.RefreshRepositoryCommand.Execute(null);

            // 改名同时改内容：相似度 ≥50% 也认成一次改名，还原时内容跟着文件走。
            File.WriteAllText(
                Path.Combine(root, "wt-mod.txt"),
                string.Join(Environment.NewLine, ["l1", "l2", "l3", "l4", "l5", "l6"]) + Environment.NewLine);
            RunGit(root, "add", "wt-mod.txt");
            RunGit(root, "commit", "-m", "worktree rename modify base");
            vm.RefreshRepositoryCommand.Execute(null);
            File.Move(Path.Combine(root, "wt-mod.txt"), Path.Combine(root, "wt-mod2.txt"));
            File.WriteAllText(
                Path.Combine(root, "wt-mod2.txt"),
                string.Join(Environment.NewLine, ["l1", "l2", "l3", "l4", "l5", "l6 changed"]) + Environment.NewLine);
            vm.RefreshRepositoryCommand.Execute(null);
            var modRow = vm.RepositoryFiles.FirstOrDefault(file => file.File.IsWorktreeRename && file.Path == "wt-mod2.txt");
            Check("wtrename-modify-paired", modRow is null ? "null" : "true", "true");
            Check("wtrename-modify-similarity",
                modRow!.File.RenameSimilarity >= 50 && modRow.File.RenameSimilarity <= 100
                    ? "true" : modRow.File.RenameSimilarity.ToString(), "true");
            Check("wtrename-modify-single",
                vm.RepositoryFiles.Count(file => file.Path.Contains("wt-mod", StringComparison.Ordinal)).ToString(), "1");
            modRow.RestoreRenameCommand.Execute(null);
            Check("wtrename-modify-confirm-text",
                vm.DiscardConfirmText.Contains("相似度", StringComparison.Ordinal) ? "true" : vm.DiscardConfirmText, "true");
            vm.ConfirmDiscardCommand.Execute(null);
            Check("wtrename-modify-back", File.Exists(Path.Combine(root, "wt-mod.txt")) ? "true" : "false", "true");
            Check("wtrename-modify-content-kept",
                File.ReadAllText(Path.Combine(root, "wt-mod.txt")).Contains("l6 changed", StringComparison.Ordinal) ? "true" : "false",
                "true");
            RunGit(root, "checkout", "--", "wt-mod.txt");

            vm.CloseCommitDetailCommand.Execute(null);
            Check("commit-detail-closed", vm.IsCommitDetailOpen ? "true" : "false", "false");
            Check("commit-detail-lines-cleared", vm.CommitDetailLines.Count.ToString(), "0");

            // 打开子目录也允许，但要显示实际仓库根。
            var sub = Path.Combine(root, "sub");
            Directory.CreateDirectory(sub);
            vm.RepositoryPath = sub;
            vm.OpenRepositoryCommand.Execute(null);
            Check("subdir-opened", vm.HasRepository ? "true" : "false", "true");
            Check("subdir-root", vm.RepositoryRootText, $"仓库根 {root}");

            // 非仓库目录必须放在临时根之外：root 里已有 .git，git 会向上找到它。
            var notRepo = Path.Combine(Path.GetTempPath(), $"gitdesk-norepo-{Guid.NewGuid():N}");
            Directory.CreateDirectory(notRepo);
            vm.RepositoryPath = notRepo;
            vm.OpenRepositoryCommand.Execute(null);
            Check("not-repo-error", vm.HasRepositoryError ? "true" : "false", "true");
            Check("not-repo-card", vm.HasRepository ? "true" : "false", "false");
            Console.WriteLine($"CHECK not-repo-message error={vm.RepositoryError}");
            DeleteDirectoryBestEffort(notRepo);

            // ── 从零开始：git init / 克隆 / 最近仓库清单 ──
            var git = new LocalGitService();
            var scratch = Path.Combine(Path.GetTempPath(), $"gitdesk-scratch-{Guid.NewGuid():N}");
            Directory.CreateDirectory(scratch);

            Check("suggest-name-https", LocalGitService.SuggestFolderName("https://github.com/team/demo.git"), "demo");
            Check("suggest-name-ssh", LocalGitService.SuggestFolderName("git@github.com:team/demo2.git"), "demo2");
            Check("suggest-name-empty", LocalGitService.SuggestFolderName(string.Empty), "repo");
            Check("folder-name-slash", LocalGitService.IsValidFolderName("bad/name") ? "true" : "false", "false");

            var newRepo = Path.Combine(scratch, "brand-new");
            var created = git.Init(newRepo);
            Check("init-created", Directory.Exists(created) ? "true" : "false", "true");
            Check("init-git-dir", Directory.Exists(Path.Combine(created, ".git")) ? "true" : "false", "true");
            try
            {
                git.Init(newRepo);
                Check("init-again-rejected", "false", "true");
            }
            catch (InvalidOperationException ex)
            {
                Check("init-again-rejected", ex.Message.Contains("已经是 Git 仓库", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            Check("init-open", vm.OpenRepositoryFromPath(created) ? "true" : "false", "true");
            Check("init-open-clean", vm.RepositoryStateText, "工作区干净");
            Check("init-open-empty", vm.RepositoryCommits.Count.ToString(), "0");
            Check("recent-first", vm.RecentRepositories.Count > 0 ? vm.RecentRepositories[0].Path : "(none)", created);
            Check("recent-has-root", vm.RecentRepositories.Any(item => item.Path == root) ? "true" : "false", "true");
            Check("recent-visible", vm.HasRecentRepositories ? "true" : "false", "true");

            // 最近行的状态（分支 · 领先落后 · 改动数）要能补出来；路径失效的行不显示状态，只标不可用。
            // 取有提交的那个仓库（init 出来的空仓库 HEAD 还没出生，分支名天然是「(未命名分支)」）。
            vm.RefreshRecentStatuses();
            var recentStatusRow = vm.RecentRepositories.FirstOrDefault(item => !item.IsMissing && item.Path == root)
                ?? vm.RecentRepositories.FirstOrDefault(item => !item.IsMissing);
            Check("recent-status-filled",
                recentStatusRow is null
                    ? "(none)"
                    : recentStatusRow.StatusText.Contains(" · ", StringComparison.Ordinal) ? "filled" : $"pending:{recentStatusRow.StatusText}",
                "filled");
            Check("recent-status-has-branch",
                recentStatusRow is null ? "(none)" : recentStatusRow.StatusText.StartsWith("work", StringComparison.Ordinal) ? "work" : recentStatusRow.StatusText,
                "work");
            Check("recent-status-lastopened",
                recentStatusRow is null ? "(none)" : recentStatusRow.LastOpenedText.StartsWith("最后打开", StringComparison.Ordinal) ? "stamped" : recentStatusRow.LastOpenedText,
                "stamped");

            // REPO-01：打开异常分支。空路径 / 相对路径 / 不存在 / 不是仓库 / 长路径 / worktree / 损坏，
            // 每种都要有自己的说法和下一步，不能一律「打开失败」。
            Check("open-empty", vm.OpenRepositoryFromPath(string.Empty) ? "true" : "false", "false");
            Check("open-empty-issue",
                vm.RepositoryOpenIssue.Contains("还没有填仓库路径", StringComparison.Ordinal) ? "ok" : vm.RepositoryOpenIssue,
                "ok");

            Check("open-relative", vm.OpenRepositoryFromPath("relative/path") ? "true" : "false", "false");
            Check("open-relative-issue",
                vm.RepositoryOpenIssue.Contains("相对路径", StringComparison.Ordinal) ? "ok" : vm.RepositoryOpenIssue,
                "ok");
            Check("open-relative-no-fix", vm.HasRepositoryFixCommand ? "true" : "false", "false");

            var missingPath = Path.Combine(Path.GetTempPath(), $"gitdesk-missing-{Guid.NewGuid():N}");
            Check("open-missing", vm.OpenRepositoryFromPath(missingPath) ? "true" : "false", "false");
            Check("open-missing-issue",
                vm.RepositoryOpenIssue.Contains("不存在", StringComparison.Ordinal) ? "ok" : vm.RepositoryOpenIssue,
                "ok");

            // 不是仓库：不能只报错，要给「在这里初始化」，还得把父目录和目录名替人填好。
            var plainDir = Path.Combine(Path.GetTempPath(), $"gitdesk-plain-{Guid.NewGuid():N}");
            Directory.CreateDirectory(plainDir);
            Check("open-not-repo", vm.OpenRepositoryFromPath(plainDir) ? "true" : "false", "false");
            Check("open-not-repo-can-init", vm.CanInitHere ? "true" : "false", "true");
            vm.InitHereCommand.Execute(null);
            Check("open-not-repo-parent", vm.CreateRepositoryParent, Path.GetDirectoryName(plainDir) ?? string.Empty);
            Check("open-not-repo-name", vm.CreateRepositoryName, Path.GetFileName(plainDir));
            Check("open-not-repo-panel", vm.IsCreatePanelOpen ? "true" : "false", "true");
            vm.IsCreatePanelOpen = false;
            DeleteDirectoryBestEffort(plainDir);

            // 资源管理器复制出来的 \\?\ 前缀是常态，剥掉照样能开，文本框里仍留用户原样。
            var longPathInput = @"\\?\" + root;
            Check("open-longpath", vm.OpenRepositoryFromPath(longPathInput) ? "true" : "false", "true");
            Check("open-longpath-branch", vm.RepositoryBranchText, "work");
            Check("open-longpath-keeps-input", vm.RepositoryPath, longPathInput);

            // worktree 的 .git 是文件（里面一行 gitdir:），也得认出仓库根，不能当成「不是仓库」。
            var worktreePath = Path.Combine(Path.GetTempPath(), $"gitdesk-wt-{Guid.NewGuid():N}");
            RunGit(root, "worktree", "add", "--quiet", "-b", "wt-branch", worktreePath);
            Check("open-worktree-file", File.Exists(Path.Combine(worktreePath, ".git")) ? "true" : "false", "true");
            Check("open-worktree", vm.OpenRepositoryFromPath(worktreePath) ? "true" : "false", "true");
            Check("open-worktree-branch", vm.RepositoryBranchText, "wt-branch");
            // 清理失败不该判红：临时目录偶尔被索引/杀软占住，直接删目录兜底。
            try
            {
                RunGit(root, "worktree", "remove", "--force", worktreePath);
            }
            catch (InvalidOperationException)
            {
                DeleteDirectoryBestEffort(worktreePath);
            }

            // 符号链接按真实路径解析，别名不动。Windows 上非管理员建不了链接，建不了就跳过而不是判红。
            var linkPath = Path.Combine(Path.GetTempPath(), $"gitdesk-link-{Guid.NewGuid():N}");
            try
            {
                Directory.CreateSymbolicLink(linkPath, root);
                Check("open-symlink", vm.OpenRepositoryFromPath(linkPath) ? "true" : "false", "true");
                Check("open-symlink-alias-kept", vm.RepositoryPath, linkPath);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                Check("open-symlink-skip", "no-privilege", "no-privilege");
                Console.WriteLine($"CHECK skip-detail open-symlink message={ex.Message}");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(linkPath))
                    {
                        Directory.Delete(linkPath);
                    }
                }
                catch (IOException)
                {
                    // junction 删不掉就留给系统临时目录清理。
                }
            }

            // 损坏：克隆一份，把分支指针指到一个不存在的对象上。打开要进诊断入口，不能白屏。
            var brokenRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-broken-{Guid.NewGuid():N}");
            RunGit(Path.GetTempPath(), "clone", "--quiet", "--no-local", root, brokenRoot);
            var brokenRef = Path.Combine(brokenRoot, ".git", "refs", "heads", "work");
            if (File.Exists(brokenRef))
            {
                File.WriteAllText(brokenRef, new string('a', 40) + "\n");
                Check("open-corrupt", vm.OpenRepositoryFromPath(brokenRoot) ? "true" : "false", "false");
                Check("open-corrupt-issue", vm.HasRepositoryOpenIssue ? "true" : "false", "true");
                Check("open-corrupt-diagnosis-entry", vm.CanOpenDiagnosis ? "true" : "false", "true");
                vm.OpenRepositoryDiagnosisCommand.Execute(null);
                Check("open-corrupt-diagnosis-open", vm.IsRepositoryDiagnosisOpen ? "true" : "false", "true");
                Check("open-corrupt-fsck-has-text",
                    vm.RepositoryDiagnosisText.Length > 0 && vm.RepositoryDiagnosisText != "git 没有报告具体问题。" ? "ok" : vm.RepositoryDiagnosisText,
                    "ok");
                vm.CloseRepositoryDiagnosisCommand.Execute(null);
                Check("open-corrupt-diagnosis-closed", vm.IsRepositoryDiagnosisOpen ? "true" : "false", "false");
            }
            else
            {
                Check("open-corrupt-skip", "no-ref", "no-ref");
            }

            DeleteDirectoryBestEffort(brokenRoot);

            // blame：两次提交，第二次只动第一行的尾随空白 + 改第二行内容。
            // 用来分别验证“忽略空白”和“跳过 ignore-revs 提交”确实换了归属。
            var blameRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-blame-{Guid.NewGuid():N}");
            Directory.CreateDirectory(blameRoot);
            RunGit(blameRoot, "init", "--quiet", "-b", "work");
            File.WriteAllText(Path.Combine(blameRoot, "b.txt"), "alpha\nbeta\n");
            RunGit(blameRoot, "add", ".");
            RunGit(blameRoot, "commit", "--quiet", "-m", "blame base");
            var blameBase = RunGitOutput(blameRoot, "rev-parse", "HEAD").Trim();
            File.WriteAllText(Path.Combine(blameRoot, "b.txt"), "alpha   \nbeta two\n");
            RunGit(blameRoot, "commit", "--quiet", "-am", "blame second");
            var blameSecond = RunGitOutput(blameRoot, "rev-parse", "HEAD").Trim();

            var blamePlain = git.ReadBlame(blameRoot, "b.txt");
            Check("blame-ok", blamePlain.Ok ? "true" : "false", "true");
            Check("blame-line-count", blamePlain.Lines.Count.ToString(), "2");
            Check("blame-hash-len", blamePlain.Lines.Count > 0 ? blamePlain.Lines[0].ShortHash.Length.ToString() : "0", "8");
            Check("blame-line1-second",
                blamePlain.Lines.Count > 0 && blamePlain.Lines[0].ShortHash == blameSecond[..8] ? "true" : "false",
                "true");
            Check("blame-line2-second",
                blamePlain.Lines.Count > 1 && blamePlain.Lines[1].ShortHash == blameSecond[..8] ? "true" : "false",
                "true");
            Check("blame-content", blamePlain.Lines.Count > 1 ? blamePlain.Lines[1].Content : string.Empty, "beta two");
            Check("blame-author", blamePlain.Lines.Count > 0 && blamePlain.Lines[0].Author.Length > 0 ? "true" : "false", "true");
            Check("blame-date",
                blamePlain.Lines.Count > 0 && System.Text.RegularExpressions.Regex.IsMatch(blamePlain.Lines[0].Date, @"^\d{4}-\d{2}-\d{2}$") ? "true" : "false",
                "true");
            Check("blame-message", blamePlain.Message, "2 行 · 基于 HEAD");

            // 忽略只改空白：第一行应回到 base（第二行内容变了，仍归 second）。
            var blameWhitespace = git.ReadBlame(blameRoot, "b.txt", ignoreWhitespace: true);
            Check("blame-ignore-ws-line1",
                blameWhitespace.Lines.Count > 0 && blameWhitespace.Lines[0].ShortHash == blameBase[..8] ? "true" : "false",
                "true");
            Check("blame-ignore-ws-line2",
                blameWhitespace.Lines.Count > 1 && blameWhitespace.Lines[1].ShortHash == blameSecond[..8] ? "true" : "false",
                "true");

            // 没有 .git-blame-ignore-revs 时不能静默失效，要明确让人去补文件。
            var blameNoRevs = git.ReadBlame(blameRoot, "b.txt", ignoreRevsFile: true);
            Check("blame-revs-missing", blameNoRevs.Ok ? "true" : "false", "false");
            Check("blame-revs-missing-hint",
                blameNoRevs.Message.Contains(".git-blame-ignore-revs", StringComparison.Ordinal) ? "true" : "false",
                "true");

            // 把第二次提交写进忽略清单：第二行也应回到 base。
            File.WriteAllText(
                Path.Combine(blameRoot, ".git-blame-ignore-revs"),
                blameSecond + "\n# 只是挪空白的提交\n");
            var blameRevs = git.ReadBlame(blameRoot, "b.txt", ignoreRevsFile: true);
            Check("blame-revs-ok", blameRevs.Ok ? "true" : "false", "true");
            Check("blame-revs-line2",
                blameRevs.Lines.Count > 1 && blameRevs.Lines[1].ShortHash == blameBase[..8] ? "true" : "false",
                "true");

            // 文件不在 HEAD 里（新建未提交 / 已删除）要说清楚，而不是空表。
            var blameMissing = git.ReadBlame(blameRoot, "not-in-head.txt");
            Check("blame-not-in-head", blameMissing.Ok ? "true" : "false", "false");
            Check("blame-not-in-head-hint",
                blameMissing.Message.Contains("不在最后一次提交里", StringComparison.Ordinal) ? "true" : "false",
                "true");

            // 大文件（> 2 万行）先要一次确认，确认后才真的算。
            var blameBigText = new System.Text.StringBuilder();
            for (var i = 1; i <= 20005; i++)
            {
                blameBigText.Append("line ").Append(i).Append('\n');
            }

            File.WriteAllText(Path.Combine(blameRoot, "big.txt"), blameBigText.ToString());
            RunGit(blameRoot, "add", "big.txt");
            RunGit(blameRoot, "commit", "--quiet", "-m", "add big");
            var blameBigAsk = git.ReadBlame(blameRoot, "big.txt");
            Check("blame-big-needs-confirm", blameBigAsk.NeedsConfirm ? "true" : "false", "true");
            Check("blame-big-total", blameBigAsk.TotalLines.ToString(), "20005");
            Check("blame-big-no-lines", blameBigAsk.Lines.Count.ToString(), "0");
            var blameBigRun = git.ReadBlame(blameRoot, "big.txt", confirmLarge: true);
            Check("blame-big-confirmed-ok", blameBigRun.Ok ? "true" : "false", "true");
            Check("blame-big-confirmed-lines", blameBigRun.Lines.Count.ToString(), "20005");

            DeleteDirectoryBestEffort(blameRoot);

            // HIST-04：提交历史按条件过滤。仓库里刻意造出“只换行序、不改次数”的一次提交，
            // 用来分开验证 pickaxe（按出现次数变）和 grep（按 diff 行匹配）不是同一件事。
            var queryRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-query-{Guid.NewGuid():N}");
            Directory.CreateDirectory(queryRoot);
            RunGit(queryRoot, "init", "--quiet", "-b", "work");
            File.WriteAllText(Path.Combine(queryRoot, "a.txt"), "alpha\n");
            RunGit(queryRoot, "add", ".");
            RunGit(queryRoot, "commit", "--quiet", "-m", "init alpha");
            File.WriteAllText(Path.Combine(queryRoot, "a.txt"), "alpha\nrender\n");
            RunGit(queryRoot, "commit", "--quiet", "-am", "add render");
            var queryRender = RunGitOutput(queryRoot, "rev-parse", "HEAD").Trim();
            File.WriteAllText(Path.Combine(queryRoot, "a.txt"), "render\nalpha\n");
            RunGit(queryRoot, "commit", "--quiet", "-am", "swap lines");
            var querySwap = RunGitOutput(queryRoot, "rev-parse", "HEAD").Trim();
            File.WriteAllText(Path.Combine(queryRoot, "b.txt"), "bee\n");
            RunGit(queryRoot, "add", "b.txt");
            RunGit(queryRoot, "-c", "user.name=Bob", "-c", "user.email=bob@example.com", "commit", "--quiet", "-m", "b only");
            File.WriteAllText(Path.Combine(queryRoot, "a.txt"), "render\nalpha\npanelA\n");
            RunGit(queryRoot, "commit", "--quiet", "-am", "add panelA");
            // 只是把 panelA 改成 panelB：panel 的出现次数没变，pickaxe 不该命中，grep 应该命中。
            File.WriteAllText(Path.Combine(queryRoot, "a.txt"), "render\nalpha\npanelB\n");
            RunGit(queryRoot, "commit", "--quiet", "-am", "rename panel");
            var queryRename = RunGitOutput(queryRoot, "rev-parse", "HEAD").Trim();

            var queryByMessage = git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Message = "swap" });
            Check("query-message-ok", queryByMessage.Ok ? "true" : "false", "true");
            Check("query-message-total", queryByMessage.Total.ToString(), "1");
            Check("query-message-hash",
                queryByMessage.Commits.Count == 1 && querySwap.StartsWith(queryByMessage.Commits[0].ShortHash, StringComparison.Ordinal) ? "true" : "false",
                "true");
            Check("query-message-text", queryByMessage.Message, "命中 1 条提交");

            // 默认按字面匹配：带空格的片段也要能命中；开正则时 `^` 才开始生效。
            Check("query-message-literal",
                git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Message = "add r" }).Total.ToString(), "1");
            Check("query-message-regex",
                git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Message = "^(init|add) ", UseRegex = true }).Total.ToString(), "3");

            var queryByAuthor = git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Author = "bob" });
            Check("query-author-total", queryByAuthor.Total.ToString(), "1");
            Check("query-author-subject",
                queryByAuthor.Commits.Count == 1 ? queryByAuthor.Commits[0].Subject : string.Empty, "b only");

            var queryByPath = git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Path = "b.txt" });
            Check("query-path-total", queryByPath.Total.ToString(), "1");
            Check("query-path-subject",
                queryByPath.Commits.Count == 1 ? queryByPath.Commits[0].Subject : string.Empty, "b only");

            // pickaxe 只认“这段文字出现次数变了”：panelA 改 panelB 次数没变 → 不算。
            var queryPickaxe = git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Content = "panel" });
            Check("query-pickaxe-total", queryPickaxe.Total.ToString(), "1");
            Check("query-pickaxe-excludes-rename",
                queryPickaxe.Commits.Any(item => queryRename.StartsWith(item.ShortHash, StringComparison.Ordinal)) ? "true" : "false", "false");

            // grep 认 diff 里出现过这段文字的行：panelA→panelB 那次也算。
            var queryGrep = git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Content = "panel", Pickaxe = false });
            Check("query-grep-total", queryGrep.Total.ToString(), "2");
            Check("query-grep-includes-rename",
                queryGrep.Commits.Any(item => queryRename.StartsWith(item.ShortHash, StringComparison.Ordinal)) ? "true" : "false", "true");

            // 日期区间：提交时间就是刚才，所以用宽窗口命中、用未来/过去窗口落空。
            Check("query-date-window",
                git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Since = "2020-01-01", Until = "2030-12-31" }).Total.ToString(), "6");
            Check("query-date-future-empty",
                git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Since = "2030-01-01" }).Total.ToString(), "0");
            Check("query-date-past-empty",
                git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Until = "2000-01-01" }).Total.ToString(), "0");

            // 组合条件：作者 + 路径 + 内容一起上，只有 b only 那次既不是 render 相关内容也不可能同时成立。
            Check("query-combined-empty",
                git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Author = "bob", Content = "render", Pickaxe = false }).Total.ToString(), "0");
            Check("query-combined-hit",
                git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Author = "bob", Path = "b.txt", Message = "only" }).Total.ToString(), "1");

            // 空条件、坏日期、越界路径都要给能照做的提示，不能返回“0 条”糊过去。
            var queryEmpty = git.QueryCommits(queryRoot, GitCommitQuery.Empty);
            Check("query-empty-rejected", queryEmpty.Ok ? "true" : "false", "false");
            Check("query-empty-hint", queryEmpty.Message.Contains("至少填一项条件", StringComparison.Ordinal) ? "true" : "false", "true");
            var queryBadDate = git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Since = "abc" });
            Check("query-bad-date", queryBadDate.Message.Contains("起始日期格式不对", StringComparison.Ordinal) ? "true" : "false", "true");
            var queryBadPath = git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Path = "../outside.txt" });
            Check("query-bad-path", queryBadPath.Ok ? "true" : "false", "false");

            // 超过上限要明说“只取最近 N 条”，不能让人以为命中的是全部。
            var queryCapped = git.QueryCommits(queryRoot, GitCommitQuery.Empty with { Content = "panel", Pickaxe = false }, 2);
            Check("query-cap-truncated", queryCapped.Truncated ? "true" : "false", "true");
            Check("query-cap-count", queryCapped.Commits.Count.ToString(), "2");
            Check("query-cap-hint", queryCapped.Message.Contains("超过上限", StringComparison.Ordinal) ? "true" : "false", "true");

            // 条件摘要：既要能读，也要能原样拆回去（搜索历史靠它回填）。
            var described = new GitCommitQuery("add", "bob", string.Empty, string.Empty, "a.txt", "render", false, true).Describe();
            Check("query-describe", described, "信息=add · 作者=bob · 路径=a.txt · pickaxe=render");
            Check("query-describe-regex",
                new GitCommitQuery(string.Empty, string.Empty, "2026-01-01", string.Empty, string.Empty, "re.*r", true, false).Describe(),
                "自=2026-01-01 · grep=正则:re.*r");
            Check("query-describe-empty", GitCommitQuery.Empty.Describe(), "（无条件）");

            // 搜索历史：最近 10 条、去重后置顶、落盘再读回。
            var historyFile = Path.Combine(queryRoot, "history.txt");
            var historyStore = new CommitSearchHistoryStore(historyFile, maxItems: 3);
            historyStore.Add("信息=one");
            historyStore.Add("信息=two");
            historyStore.Add("信息=one");
            Check("query-history-dedupe", historyStore.Items.Count.ToString(), "2");
            Check("query-history-newest-first", historyStore.Items[0], "信息=one");
            historyStore.Add("信息=three");
            historyStore.Add("信息=four");
            Check("query-history-cap", historyStore.Items.Count.ToString(), "3");
            Check("query-history-cap-keeps-newest", historyStore.Items[0], "信息=four");
            Check("query-history-persisted", new CommitSearchHistoryStore(historyFile, 3).Items.Count.ToString(), "3");

            Environment.SetEnvironmentVariable("GITDESK_SEARCH_HISTORY_FILE", historyFile);
            Check("query-history-default-path", CommitSearchHistoryStore.DefaultPath(), historyFile);
            Environment.SetEnvironmentVariable("GITDESK_SEARCH_HISTORY_FILE", null);
            historyStore.Clear();
            Check("query-history-cleared", new CommitSearchHistoryStore(historyFile, 3).Items.Count.ToString(), "0");

            // 视图层：条件填进 VM，同步入口要真的换掉列表、给计数、给“图已简化”提示、记一条历史。
            if (vm.OpenRepositoryFromPath(queryRoot))
            {
                var beforeCount = vm.RepositoryCommits.Count;
                vm.ToggleCommitFilterCommand.Execute(null);
                Check("query-vm-panel-open", vm.IsCommitFilterOpen ? "true" : "false", "true");
                vm.CommitFilterContent = "render";
                var vmResult = vm.LoadCommitFilterSync();
                Check("query-vm-ok", vmResult.Ok ? "true" : "false", "true");
                Check("query-vm-rows", vm.RepositoryCommits.Count.ToString(), "1");
                Check("query-vm-applied", vm.IsCommitFilterApplied ? "true" : "false", "true");
                Check("query-vm-count-text", vm.CommitFilterResultText, "命中 1 条提交");
                Check("query-vm-graph-note",
                    vm.HasCommitFilterGraphNote && vm.CommitFilterGraphNote.Contains("图已简化", StringComparison.Ordinal) ? "true" : "false",
                    "true");
                Check("query-vm-history-row", vm.CommitSearchHistory.Count.ToString(), "1");
                Check("query-vm-history-text",
                    vm.CommitSearchHistory.Count == 1 ? vm.CommitSearchHistory[0].Text : string.Empty, "pickaxe=render");

                // 点历史行要把条件填回输入框，而不是直接再查一次。
                vm.CommitSearchHistory[0].UseCommand.Execute(null);
                Check("query-vm-history-refill", vm.CommitFilterContent, "render");

                // 空条件不许跑，要在面板里直接说清楚。
                vm.CommitFilterContent = string.Empty;
                var vmEmpty = vm.LoadCommitFilterSync();
                Check("query-vm-empty-rejected", vmEmpty.Ok ? "true" : "false", "false");
                Check("query-vm-empty-error", vm.HasCommitFilterError ? "true" : "false", "true");

                // 清条件要回到过滤前的条数，并撤掉“图已简化”提示。
                vm.ClearCommitFilterCommand.Execute(null);
                Check("query-vm-cleared-rows", vm.RepositoryCommits.Count.ToString(), "5");
                Check("query-vm-cleared-applied", vm.IsCommitFilterApplied ? "true" : "false", "false");
                Check("query-vm-cleared-note", vm.HasCommitFilterGraphNote ? "true" : "false", "false");
                Check("query-vm-cleared-before", beforeCount.ToString(), "5");
            }
            else
            {
                Check("query-vm-open", "false", "true");
            }

            DeleteDirectoryBestEffort(queryRoot);

            // 克隆用本地路径当远端：走的是同一条 clone 代码路径，只是没有真的网络握手。
            var cloneTarget = git.Clone(scratch, root, "cloned");
            Check("clone-dir", Directory.Exists(cloneTarget) ? "true" : "false", "true");
            Check("clone-file", File.Exists(Path.Combine(cloneTarget, "a.txt")) ? "true" : "false", "true");
            Check("clone-branch", git.Read(cloneTarget).Branch, "work");
            try
            {
                git.Clone(scratch, root, "cloned");
                Check("clone-existing-rejected", "false", "true");
            }
            catch (InvalidOperationException ex)
            {
                Check("clone-existing-rejected", ex.Message.Contains("目标已经存在", StringComparison.Ordinal) ? "true" : ex.Message, "true");
            }

            Check("clone-open", vm.OpenRepositoryFromPath(cloneTarget) ? "true" : "false", "true");
            Check("clone-open-branch", vm.RepositoryBranchText, "work");

            var storeFile = Path.Combine(scratch, "recent.json");
            var store = new RecentRepositoryStore(storeFile);
            Check("store-default-max", RecentRepositoryStore.DefaultMaxItems.ToString(), "20");
            Check("store-max", store.MaxItems.ToString(), "20");
            store.Add(created);
            store.Add(cloneTarget);
            store.Add(created);
            Check("store-dedupe", store.Load().Count.ToString(), "2");
            Check("store-order", store.Load()[0].Path, created);

            // 真实路径去重：同一目录换大小写、带尾分隔符都算同一条。
            store.Add(cloneTarget.ToUpperInvariant() + "\\");
            Check("store-realpath-dedupe",
                store.Load().Count(item => string.Equals(item.Path, cloneTarget, StringComparison.OrdinalIgnoreCase)).ToString(), "1");

            Check("store-available", RecentRepositoryStore.IsAvailable(created) ? "true" : "false", "true");
            Check("store-missing", RecentRepositoryStore.IsAvailable(Path.Combine(scratch, "gone-folder")) ? "true" : "false", "false");

            var timedAt = new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(8));
            store.Add(created, timedAt);
            Check("store-opened-at",
                store.Load()[0].LastOpenedAt.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm"), "2026-12-01 09:30");

            for (var index = 0; index < 25; index++)
            {
                store.Add(Path.Combine(scratch, $"repo-{index}"));
            }

            Check("store-cap", store.Load().Count.ToString(), store.MaxItems.ToString());
            Check("store-persisted", new RecentRepositoryStore(storeFile).Load().Count.ToString(), RecentRepositoryStore.DefaultMaxItems.ToString());

            // 上限可配：传 3 就只留 3 条。
            var smallStore = new RecentRepositoryStore(Path.Combine(scratch, "recent-small.json"), maxItems: 3);
            for (var index = 0; index < 6; index++)
            {
                smallStore.Add(Path.Combine(scratch, $"small-{index}"));
            }

            Check("store-configurable-cap", smallStore.Load().Count.ToString(), "3");

            // 老文件是纯字符串数组，读的时候不能丢。
            var legacyFile = Path.Combine(scratch, "recent-legacy.json");
            File.WriteAllText(legacyFile, @"[""C:\\legacy\\one"",""C:\\legacy\\two""]");
            var legacyStore = new RecentRepositoryStore(legacyFile);
            Check("store-legacy-count", legacyStore.Load().Count.ToString(), "2");
            Check("store-legacy-path", legacyStore.Load()[0].Path, @"C:\legacy\one");
            Check("store-legacy-opened",
                legacyStore.Load()[0].LastOpenedAt == DateTimeOffset.MinValue ? "unknown" : "known", "unknown");

            // 重新定位：旧条目换成新位置，不新增死条目。
            var missingOld = Path.Combine(scratch, "repo-old-gone");
            var movedNew = Path.Combine(scratch, "repo-moved");
            Directory.CreateDirectory(movedNew);
            store.Add(missingOld);
            store.Replace(missingOld, movedNew);
            Check("store-replace-old-gone",
                store.Load().Any(item => item.Path.EndsWith("repo-old-gone", StringComparison.OrdinalIgnoreCase)) ? "true" : "false", "false");
            Check("store-replace-new-first", store.Load()[0].Path, movedNew);

            vm.ForgetRecent(created);
            Check("recent-forget", vm.RecentRepositories.Any(item => item.Path == created) ? "true" : "false", "false");
            DeleteDirectoryBestEffort(scratch);

            var historyService = new LocalGitService();
            var fileHistory = historyService.ReadFileHistory(root, "a.txt");
            Check("file-history-nonempty", fileHistory.Count > 0 ? "true" : "false", "true");
            Check("file-history-hash-len", fileHistory[0].ShortHash.Length.ToString(), "7");
            Check("file-history-capped", historyService.ReadFileHistory(root, "a.txt", 1).Count.ToString(), "1");
            Console.WriteLine($"CHECK file-history-first {fileHistory[0].ShortHash} {fileHistory[0].Date} {fileHistory[0].Subject}");
            var escapeBlocked = "no-throw";
            try
            {
                historyService.ReadFileHistory(root, "../outside.txt");
            }
            catch (Exception ex)
            {
                escapeBlocked = ex.Message.Contains("路径", StringComparison.Ordinal) ? "blocked" : ex.Message;
            }

            Check("file-history-path-blocked", escapeBlocked, "blocked");

            // ===== COMMIT-08 / 09 / 05：提交前检查、空提交保护、撤销这次提交、hook 校验 =====
            var hookRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-hooks-{Guid.NewGuid():N}");
            Directory.CreateDirectory(hookRoot);
            RunGit(hookRoot, "init", "-b", "work");
            RunGit(hookRoot, "config", "user.name", "GitDesk SelfTest");
            RunGit(hookRoot, "config", "user.email", "selftest@gitdesk.local");
            File.WriteAllText(Path.Combine(hookRoot, "h.txt"), "alpha");
            RunGit(hookRoot, "add", "h.txt");
            RunGit(hookRoot, "commit", "-m", "hook base");

            var commitService = new LocalGitService();
            var preflightClean = commitService.ReadCommitPreflight(hookRoot);
            Check("preflight-clean-head", preflightClean.HasHead ? "true" : "false", "true");
            Check("preflight-clean-staged", preflightClean.StagedCount.ToString(), "0");
            Check("preflight-clean-conflict", preflightClean.HasConflicts ? "true" : "false", "false");
            Check("preflight-clean-text", preflightClean.StatusText, "已暂存 0 个文件");

            // 有未暂存改动时要说清“只提交已暂存内容”。
            File.WriteAllText(Path.Combine(hookRoot, "h.txt"), "alpha plus");
            var preflightDirty = commitService.ReadCommitPreflight(hookRoot);
            Check("preflight-dirty-unstaged", preflightDirty.UnstagedCount.ToString(), "1");
            Check("preflight-dirty-text", preflightDirty.StatusText,
                "已暂存 0 个文件 · 另有 1 个未暂存（只提交已暂存内容）");

            // 空索引提交默认被拦，文案要指到“允许空提交”。
            var emptyBlocked = "no-throw";
            try
            {
                commitService.CommitStaged(hookRoot, "empty commit");
            }
            catch (InvalidOperationException ex)
            {
                emptyBlocked = ex.Message.Contains("允许空提交", StringComparison.Ordinal) ? "blocked" : ex.Message;
            }

            Check("commit-empty-blocked", emptyBlocked, "blocked");

            // 勾了允许空提交就真能提交，提交数 +1。
            var beforeEmpty = RunGitOutput(hookRoot, "rev-list", "--count", "HEAD").Trim();
            var emptyHash = commitService.CommitStaged(hookRoot, "empty allowed", false, true);
            Check("commit-empty-allowed-hash", emptyHash.Length.ToString(), "7");
            Check("commit-empty-allowed-count", RunGitOutput(hookRoot, "rev-list", "--count", "HEAD").Trim(),
                (int.Parse(beforeEmpty) + 1).ToString());

            // 撤销这次提交：先只读描述（是否已推送、等效命令），再真撤销，改动回暂存区。
            var undoInfo = commitService.ReadUndoCommit(hookRoot);
            Check("undo-read-ok", undoInfo.Ok ? "true" : "false", "true");
            Check("undo-read-subject", undoInfo.Subject.EndsWith("empty allowed", StringComparison.Ordinal) ? "true" : undoInfo.Subject, "true");
            Check("undo-read-command", undoInfo.Command, "git reset --soft HEAD~1");
            Check("undo-read-pushed", undoInfo.WasPushed ? "true" : "false", "false");
            var undoResult = commitService.UndoLastCommit(hookRoot);
            Check("undo-run-ok", undoResult.Ok ? "true" : "false", "true");
            Check("undo-run-count", RunGitOutput(hookRoot, "rev-list", "--count", "HEAD").Trim(), beforeEmpty);
            Check("undo-run-message", undoResult.Message.Contains("已撤销", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("undo-run-index-kept", commitService.Read(hookRoot).StagedCount.ToString(), "0");

            // 没有任何提交的仓库里不给撤销，要说清原因。
            var vacuumRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-vacuum-{Guid.NewGuid():N}");
            Directory.CreateDirectory(vacuumRoot);
            RunGit(vacuumRoot, "init", "-b", "work");
            RunGit(vacuumRoot, "config", "user.name", "GitDesk SelfTest");
            RunGit(vacuumRoot, "config", "user.email", "selftest@gitdesk.local");
            var vacuumUndo = commitService.ReadUndoCommit(vacuumRoot);
            Check("undo-vacuum-blocked", vacuumUndo.Ok ? "true" : "false", "false");
            Check("undo-vacuum-message", vacuumUndo.Message, "仓库还没有提交，没有可以撤销的对象。");
            DeleteDirectoryBestEffort(vacuumRoot);

            // hook 目录：仓库里没有 hook 时三步都跳过，且照样算通过（不能因为没装 hook 就卡住提交）。
            var hooksDir = Path.Combine(hookRoot, ".git", "hooks");
            Directory.CreateDirectory(hooksDir);
            var noHook = commitService.RunCommitHooks(hookRoot, "hook probe", 30, null);
            Check("hook-none-ok", noHook.Ok ? "true" : "false", "true");
            Check("hook-none-steps", noHook.Steps.Count.ToString(), "3");
            Check("hook-none-skipped", noHook.Steps.Count(step => step.Skipped).ToString(), "3");
            Check("hook-none-log-saved", File.Exists(noHook.LogPath) ? "true" : "false", "true");

            // 通过的 hook：输出要逐行回调出来（界面靠它实时刷）。
            var hookLines = new List<string>();
            var passHook = Path.Combine(hooksDir, "pre-commit");
            File.WriteAllText(passHook, "#!/bin/sh\necho pre-commit-ok\nexit 0\n", new UTF8Encoding(false));
            var passRun = commitService.RunCommitHooks(hookRoot, "hook probe", 30, hookLines.Add);
            Check("hook-pass-ok", passRun.Ok ? "true" : "false", "true");
            Check("hook-pass-steps", passRun.Steps.Count.ToString(), "3");
            Check("hook-pass-ran", passRun.Steps.Count(step => !step.Skipped).ToString(), "1");
            Check("hook-pass-live-output", hookLines.Any(line => line.Contains("pre-commit-ok", StringComparison.Ordinal)) ? "true" : "false", "true");
            Check("hook-pass-summary", passRun.LogText.Contains("全部 hook 通过", StringComparison.Ordinal) ? "true" : "false", "true");

            // 失败的 hook：拦下提交，保留原始输出，指明是哪一个 hook。
            File.WriteAllText(passHook, "#!/bin/sh\necho boom-from-hook\nexit 1\n", new UTF8Encoding(false));
            var failRun = commitService.RunCommitHooks(hookRoot, "hook probe", 30, null);
            Check("hook-fail-ok", failRun.Ok ? "true" : "false", "false");
            Check("hook-fail-name", failRun.FailedHook, "pre-commit");
            Check("hook-fail-output", failRun.LogText.Contains("boom-from-hook", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("hook-fail-summary", failRun.FailureText.Contains("没通过", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("hook-fail-log-saved", File.Exists(failRun.LogPath) ? "true" : "false", "true");

            // 超时：默认 300 秒，这里给 5 秒，睡 30 秒的 hook 必须被终止且说清超时。
            File.WriteAllText(passHook, "#!/bin/sh\nsleep 30\nexit 0\n", new UTF8Encoding(false));
            var timeoutRun = commitService.RunCommitHooks(hookRoot, "hook probe", 5, null);
            Check("hook-timeout-ok", timeoutRun.Ok ? "true" : "false", "false");
            Check("hook-timeout-flag", timeoutRun.TimedOut ? "true" : "false", "true");
            Check("hook-timeout-seconds", timeoutRun.TimeoutSeconds.ToString(), "5");
            Check("hook-timeout-summary", timeoutRun.FailureText.Contains("秒还没结束", StringComparison.Ordinal) ? "true" : "false", "true");

            // 撤掉 hook 后照常提交，确认前面几次失败没把仓库弄脏。
            File.Delete(passHook);
            RunGit(hookRoot, "add", "h.txt");
            var afterHookHash = commitService.CommitStaged(hookRoot, "after hook cleanup");
            Check("hook-cleanup-commit", afterHookHash.Length.ToString(), "7");
            Check("hook-cleanup-count", RunGitOutput(hookRoot, "rev-list", "--count", "HEAD").Trim(), "2");
            DeleteDirectoryBestEffort(hookRoot);

            // ===== M4 BRANCH-05 变基：体检 → 备份点 → 重放 / 冲突暂停 / 跳过 / 中止 =====
            var rebaseService = new LocalGitService();
            var rebaseRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-rebase-{Guid.NewGuid():N}");
            Directory.CreateDirectory(rebaseRoot);
            RunGit(rebaseRoot, "init", "-b", "work");
            RunGit(rebaseRoot, "config", "user.name", "GitDesk SelfTest");
            RunGit(rebaseRoot, "config", "user.email", "selftest@gitdesk.local");
            File.WriteAllText(Path.Combine(rebaseRoot, "base.txt"), "base");
            RunGit(rebaseRoot, "add", "base.txt");
            RunGit(rebaseRoot, "commit", "-m", "base commit");
            RunGit(rebaseRoot, "checkout", "-b", "feature");
            File.WriteAllText(Path.Combine(rebaseRoot, "f.txt"), "one");
            RunGit(rebaseRoot, "add", "f.txt");
            RunGit(rebaseRoot, "commit", "-m", "feature one");
            File.WriteAllText(Path.Combine(rebaseRoot, "f.txt"), "one two");
            RunGit(rebaseRoot, "commit", "-am", "feature two");
            RunGit(rebaseRoot, "checkout", "work");
            File.WriteAllText(Path.Combine(rebaseRoot, "w.txt"), "work");
            RunGit(rebaseRoot, "add", "w.txt");
            RunGit(rebaseRoot, "commit", "-m", "work one");

            var rebasePreflight = rebaseService.ReadRebasePreflight(rebaseRoot, "feature");
            Check("rebase-preflight-clean", rebasePreflight.Clean ? "true" : "false", "true");
            Check("rebase-preflight-branch", rebasePreflight.Branch, "work");
            Check("rebase-preflight-count", rebasePreflight.CommitCount.ToString(), "1");
            Check("rebase-preflight-target", rebasePreflight.TargetShort.Length.ToString(), "7");
            Check("rebase-preflight-pushed", rebasePreflight.Pushed ? "true" : "false", "false");
            Check("rebase-preflight-text", rebasePreflight.Text.Contains("重放到", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-state-none", rebaseService.ReadRebaseState(rebaseRoot).InProgress ? "true" : "false", "false");

            // 目标不存在：说清是哪个目标，别把 git 原文丢给用户。
            string rebaseBadTarget;
            try
            {
                rebaseService.ReadRebasePreflight(rebaseRoot, "no-such-branch");
                rebaseBadTarget = "(no throw)";
            }
            catch (InvalidOperationException ex)
            {
                rebaseBadTarget = ex.Message;
            }
            Check("rebase-preflight-bad-target", rebaseBadTarget, "找不到 no-such-branch 这个分支或提交。");

            // 工作区脏（含未跟踪）：体检只说实话，开始变基要拦住。
            File.WriteAllText(Path.Combine(rebaseRoot, "dirty.txt"), "dirty");
            var dirtyPreflight = rebaseService.ReadRebasePreflight(rebaseRoot, "feature");
            Check("rebase-preflight-dirty", dirtyPreflight.Clean ? "true" : "false", "false");
            Check("rebase-preflight-dirty-text", dirtyPreflight.Text.Contains("先提交或 stash", StringComparison.Ordinal) ? "true" : "false", "true");
            string dirtyStart;
            try
            {
                rebaseService.StartRebase(rebaseRoot, "feature");
                dirtyStart = "(no throw)";
            }
            catch (InvalidOperationException ex)
            {
                dirtyStart = ex.Message;
            }
            Check("rebase-start-dirty-blocked", dirtyStart, "工作区还有未提交的改动，先提交或 stash 再变基。");
            File.Delete(Path.Combine(rebaseRoot, "dirty.txt"));

            var rebaseRun = rebaseService.StartRebase(rebaseRoot, "feature");
            Check("rebase-run-ok", rebaseRun.Ok ? "true" : "false", "true");
            Check("rebase-run-conflicted", rebaseRun.Conflicted ? "true" : "false", "false");
            Check("rebase-run-backup", rebaseRun.BackupRef.StartsWith("refs/gitdesk/backup/rebase-", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-run-message", rebaseRun.Message.Contains("重放完成", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-run-count", RunGitOutput(rebaseRoot, "rev-list", "--count", "HEAD").Trim(), "4");
            Check("rebase-run-head", RunGitOutput(rebaseRoot, "log", "-1", "--pretty=%s").Trim(), "work one");
            Check("rebase-run-onto", RunGitOutput(rebaseRoot, "rev-list", "--count", "feature..HEAD").Trim(), "1");
            Check("rebase-run-clean-state", rebaseService.ReadRebaseState(rebaseRoot).InProgress ? "true" : "false", "false");

            var rebaseBackups = rebaseService.ReadBackupRefs(rebaseRoot);
            Check("rebase-backup-listed", rebaseBackups.Count >= 1 ? "true" : "false", "true");
            Check("rebase-backup-short", rebaseBackups[0].ShortName.Contains("rebase-", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-backup-display", rebaseBackups[0].Display.Contains(rebaseBackups[0].ShortHash, StringComparison.Ordinal) ? "true" : "false", "true");
            DeleteDirectoryBestEffort(rebaseRoot);

            // 冲突现场：停在变基里、报冲突文件、继续被拦、跳过能收尾、中止能完整还原。
            var rebaseConflictRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-rebase-conflict-{Guid.NewGuid():N}");
            Directory.CreateDirectory(rebaseConflictRoot);
            RunGit(rebaseConflictRoot, "init", "-b", "work");
            RunGit(rebaseConflictRoot, "config", "user.name", "GitDesk SelfTest");
            RunGit(rebaseConflictRoot, "config", "user.email", "selftest@gitdesk.local");
            File.WriteAllText(Path.Combine(rebaseConflictRoot, "c.txt"), "one");
            RunGit(rebaseConflictRoot, "add", "c.txt");
            RunGit(rebaseConflictRoot, "commit", "-m", "conflict base");
            RunGit(rebaseConflictRoot, "checkout", "-b", "side");
            File.WriteAllText(Path.Combine(rebaseConflictRoot, "c.txt"), "side");
            RunGit(rebaseConflictRoot, "commit", "-am", "side edit");
            RunGit(rebaseConflictRoot, "checkout", "work");
            File.WriteAllText(Path.Combine(rebaseConflictRoot, "c.txt"), "main");
            RunGit(rebaseConflictRoot, "commit", "-am", "main edit");
            RunGit(rebaseConflictRoot, "checkout", "side");

            var conflictRun = rebaseService.StartRebase(rebaseConflictRoot, "work");
            Check("rebase-conflict-ok", conflictRun.Ok ? "true" : "false", "false");
            Check("rebase-conflict-flag", conflictRun.Conflicted ? "true" : "false", "true");
            Check("rebase-conflict-files", conflictRun.ConflictedFiles.Count.ToString(), "1");
            Check("rebase-conflict-file", conflictRun.ConflictedFiles[0], "c.txt");
            Check("rebase-conflict-message", conflictRun.Message.Contains("继续、跳过这个提交或中止", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-conflict-backup", conflictRun.BackupRef.StartsWith("refs/gitdesk/backup/rebase-", StringComparison.Ordinal) ? "true" : "false", "true");

            var conflictState = rebaseService.ReadRebaseState(rebaseConflictRoot);
            Check("rebase-state-in-progress", conflictState.InProgress ? "true" : "false", "true");
            Check("rebase-state-has-conflict", conflictState.HasConflict ? "true" : "false", "true");
            Check("rebase-state-total", conflictState.Total >= 1 ? "true" : "false", "true");
            Check("rebase-state-commit", conflictState.CurrentCommit.EndsWith("side edit", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-state-backup", conflictState.BackupRef.StartsWith("refs/gitdesk/backup/rebase-", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-state-progress", conflictState.ProgressText.Contains("/", StringComparison.Ordinal) ? "true" : "false", "true");

            string continueBlocked;
            try
            {
                rebaseService.ContinueRebase(rebaseConflictRoot);
                continueBlocked = "(no throw)";
            }
            catch (InvalidOperationException ex)
            {
                continueBlocked = ex.Message;
            }
            Check("rebase-continue-blocked", continueBlocked.Contains("冲突文件没解决", StringComparison.Ordinal) ? "true" : "false", "true");

            string startTwice;
            try
            {
                rebaseService.StartRebase(rebaseConflictRoot, "work");
                startTwice = "(no throw)";
            }
            catch (InvalidOperationException ex)
            {
                startTwice = ex.Message;
            }
            Check("rebase-start-twice-blocked", startTwice, "已经有一次变基没做完，先继续或中止它。");

            File.WriteAllText(Path.Combine(rebaseConflictRoot, "c.txt"), "resolved");
            RunGit(rebaseConflictRoot, "add", "c.txt");
            var skipRun = rebaseService.SkipRebaseCommit(rebaseConflictRoot);
            Check("rebase-skip-ok", skipRun.Ok ? "true" : "false", "true");
            Check("rebase-skip-conflicted", skipRun.Conflicted ? "true" : "false", "false");
            Check("rebase-skip-count", RunGitOutput(rebaseConflictRoot, "rev-list", "--count", "HEAD").Trim(), "2");
            Check("rebase-skip-head", RunGitOutput(rebaseConflictRoot, "log", "-1", "--pretty=%s").Trim(), "main edit");
            Check("rebase-skip-state", rebaseService.ReadRebaseState(rebaseConflictRoot).InProgress ? "true" : "false", "false");

            string continueAfterDone;
            try
            {
                rebaseService.ContinueRebase(rebaseConflictRoot);
                continueAfterDone = "(no throw)";
            }
            catch (InvalidOperationException ex)
            {
                continueAfterDone = ex.Message;
            }
            Check("rebase-continue-no-task", continueAfterDone, "当前没有进行中的变基。");

            RunGit(rebaseConflictRoot, "checkout", "-b", "side2", "HEAD~1");
            File.WriteAllText(Path.Combine(rebaseConflictRoot, "c.txt"), "side2");
            RunGit(rebaseConflictRoot, "commit", "-am", "side2 edit");
            var side2Head = RunGitOutput(rebaseConflictRoot, "rev-parse", "HEAD").Trim();
            var abortStart = rebaseService.StartRebase(rebaseConflictRoot, "work");
            Check("rebase-abort-start-conflict", abortStart.Conflicted ? "true" : "false", "true");
            var abortRun = rebaseService.AbortRebase(rebaseConflictRoot);
            Check("rebase-abort-ok", abortRun.Ok ? "true" : "false", "true");
            Check("rebase-abort-message", abortRun.Message.Contains("已中止变基", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-abort-backup-hint", abortRun.Message.Contains("备份点", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("rebase-abort-restored", RunGitOutput(rebaseConflictRoot, "rev-parse", "HEAD").Trim(), side2Head);
            Check("rebase-abort-state", rebaseService.ReadRebaseState(rebaseConflictRoot).InProgress ? "true" : "false", "false");
            DeleteDirectoryBestEffort(rebaseConflictRoot);

            // ===== M4 BRANCH-08 Reset：三种模式、丢几条 / 动哪些文件、一律留备份点、能回到重置前 =====
            var resetService = new LocalGitService();
            var resetRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-reset-{Guid.NewGuid():N}");
            Directory.CreateDirectory(resetRoot);
            RunGit(resetRoot, "init", "-b", "work");
            RunGit(resetRoot, "config", "user.name", "GitDesk SelfTest");
            RunGit(resetRoot, "config", "user.email", "selftest@gitdesk.local");
            File.WriteAllText(Path.Combine(resetRoot, "r.txt"), "1");
            RunGit(resetRoot, "add", "r.txt");
            RunGit(resetRoot, "commit", "-m", "reset base");
            File.WriteAllText(Path.Combine(resetRoot, "r.txt"), "2");
            RunGit(resetRoot, "commit", "-am", "reset second");
            File.WriteAllText(Path.Combine(resetRoot, "r.txt"), "3");
            RunGit(resetRoot, "commit", "-am", "reset third");

            var softPre = resetService.ReadResetPreflight(resetRoot, "HEAD~2", LocalGitService.GitResetMode.Soft);
            Check("reset-soft-mode", softPre.Mode.ToString(), "Soft");
            Check("reset-soft-lost", softPre.CommitsLost.ToString(), "2");
            Check("reset-soft-list", softPre.LostCommits.Count.ToString(), "2");
            Check("reset-soft-files", softPre.FilesTouched.Count.ToString(), "1");
            Check("reset-soft-file", softPre.FilesTouched[0], "r.txt");
            Check("reset-soft-pushed", softPre.Pushed ? "true" : "false", "false");
            Check("reset-soft-text", softPre.Text.Contains("留在暂存区", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("reset-soft-backup-name", softPre.BackupRef.Contains("reset-soft-", StringComparison.Ordinal) ? "true" : "false", "true");

            var softRun = resetService.ResetToCommit(resetRoot, "HEAD~2", LocalGitService.GitResetMode.Soft);
            Check("reset-soft-run-mode", softRun.Mode, "Soft");
            Check("reset-soft-run-backup", softRun.BackupRef.StartsWith("refs/gitdesk/backup/reset-soft-", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("reset-soft-run-count", RunGitOutput(resetRoot, "rev-list", "--count", "HEAD").Trim(), "1");
            Check("reset-soft-run-staged", resetService.Read(resetRoot).StagedCount >= 1 ? "true" : "false", "true");
            Check("reset-soft-run-worktree", File.ReadAllText(Path.Combine(resetRoot, "r.txt")).Trim(), "3");
            Check("reset-soft-run-message", softRun.Message.Contains("软重置", StringComparison.Ordinal) ? "true" : "false", "true");

            var backRun = resetService.ResetBackToBackup(resetRoot, softRun.BackupRef);
            Check("reset-back-message", backRun.Message.Contains("已回到重置前", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("reset-back-count", RunGitOutput(resetRoot, "rev-list", "--count", "HEAD").Trim(), "3");
            Check("reset-back-head", RunGitOutput(resetRoot, "log", "-1", "--pretty=%s").Trim(), "reset third");

            string badBackup;
            try
            {
                resetService.ResetBackToBackup(resetRoot, "refs/heads/work");
                badBackup = "(no throw)";
            }
            catch (InvalidOperationException ex)
            {
                badBackup = ex.Message;
            }
            Check("reset-back-guard", badBackup, "只能回到 GitDesk 自己打的备份点。");

            var hardPre = resetService.ReadResetPreflight(resetRoot, "HEAD~1", LocalGitService.GitResetMode.Hard);
            Check("reset-hard-text", hardPre.Text.Contains("都会被盖成", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("reset-hard-files", hardPre.FilesTouched.Count.ToString(), "1");
            var hardRun = resetService.ResetToCommit(resetRoot, "HEAD~1", LocalGitService.GitResetMode.Hard);
            Check("reset-hard-mode", hardRun.Mode, "Hard");
            Check("reset-hard-count", RunGitOutput(resetRoot, "rev-list", "--count", "HEAD").Trim(), "2");
            Check("reset-hard-worktree", File.ReadAllText(Path.Combine(resetRoot, "r.txt")).Trim(), "2");
            Check("reset-hard-backup", hardRun.BackupRef.StartsWith("refs/gitdesk/backup/reset-hard-", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("reset-hard-message", hardRun.Message.Contains("硬重置", StringComparison.Ordinal) ? "true" : "false", "true");

            resetService.ResetBackToBackup(resetRoot, hardRun.BackupRef);
            Check("reset-hard-restored", RunGitOutput(resetRoot, "log", "-1", "--pretty=%s").Trim(), "reset third");
            Check("reset-hard-restored-file", File.ReadAllText(Path.Combine(resetRoot, "r.txt")).Trim(), "3");

            var mixedRun = resetService.ResetToCommit(resetRoot, "HEAD~1", LocalGitService.GitResetMode.Mixed);
            Check("reset-mixed-mode", mixedRun.Mode, "Mixed");
            Check("reset-mixed-staged", resetService.Read(resetRoot).StagedCount.ToString(), "0");
            Check("reset-mixed-worktree", File.ReadAllText(Path.Combine(resetRoot, "r.txt")).Trim(), "3");
            resetService.ResetBackToBackup(resetRoot, mixedRun.BackupRef);

            // 推过的分支：预演要把“远程得强推”说出来。
            var resetBareRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-reset-remote-{Guid.NewGuid():N}");
            Directory.CreateDirectory(resetBareRoot);
            RunGit(resetBareRoot, "init", "--bare");
            RunGit(resetRoot, "remote", "add", "origin", resetBareRoot);
            RunGit(resetRoot, "push", "-u", "origin", "work");
            var pushedPre = resetService.ReadResetPreflight(resetRoot, "HEAD~1", LocalGitService.GitResetMode.Soft);
            Check("reset-pushed-flag", pushedPre.Pushed ? "true" : "false", "true");
            Check("reset-pushed-text", pushedPre.Text.Contains("强推", StringComparison.Ordinal) ? "true" : "false", "true");
            DeleteDirectoryBestEffort(resetBareRoot);
            DeleteDirectoryBestEffort(resetRoot);

            // ===== 第 51 刀 M9 MAINT-01：分级日志 / 脱敏 / 轮转 / 诊断包 =====
            var logRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-log-{Guid.NewGuid():N}");
            Directory.CreateDirectory(logRoot);
            var logger = new GitDeskLogger(logRoot, "gitdesk.log", 4096, 3);
            logger.Debug("debug line");
            logger.Info("info line");
            logger.Warn("warn line");
            logger.Error("error line");
            var allLines = logger.Tail(50);
            Check("log-four-levels", string.Join(",", allLines.Select(line => line.Contains("[DEBUG]") ? "D" : line.Contains("[INFO]") ? "I" : line.Contains("[WARN]") ? "W" : line.Contains("[ERROR]") ? "E" : "?")), "D,I,W,E");
            Check("log-info-only", logger.Tail(GitDeskLogLevel.Info, 10).Count.ToString(), "1");

            var credentialText = "remote https://alice:s3cr3t-token@example.com/team/repo.git";
            var redactedUrl = GitDeskRedactor.Redact(credentialText);
            Check("redact-url-user", redactedUrl.Contains("alice", StringComparison.Ordinal) ? "true" : "false", "false");
            Check("redact-url-secret", redactedUrl.Contains("s3cr3t-token", StringComparison.Ordinal) ? "true" : "false", "false");
            Check("redact-url-keeps-host", redactedUrl.Contains("https://***@example.com/team/repo.git", StringComparison.Ordinal) ? "true" : "false", "true");

            var profilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "work", "repo");
            var redactedPath = GitDeskRedactor.Redact($"fatal: {profilePath}: not found");
            Check("redact-user-path", redactedPath.Contains("%USERPROFILE%", StringComparison.Ordinal) ? "true" : "false", "true");

            logger.Error(credentialText);
            var fileText = File.ReadAllText(logger.LogPath);
            Check("log-file-redacted", fileText.Contains("s3cr3t-token", StringComparison.Ordinal) ? "true" : "false", "false");

            for (var i = 0; i < 260; i++)
            {
                logger.Info($"rotate padding {i} — 这是一行用来把日志撑过上限的中文,顺手验证轮转不会写坏文件。");
            }

            Check("log-rotated", File.Exists($"{logger.LogPath}.1") ? "true" : "false", "true");
            Check("log-rotate-capped", (new FileInfo(logger.LogPath).Length <= 4096).ToString().ToLowerInvariant(), "true");
            Check("log-rotate-keeps-newest", logger.Tail(5).Any(line => line.Contains("rotate padding 259", StringComparison.Ordinal)) ? "true" : "false", "true");

            var diagSections = resetService.BuildDiagnosticSections(root, logger);
            Check("diag-section-count", diagSections.Count.ToString(), "5");
            Check("diag-section-keys", string.Join(",", diagSections.Select(section => section.Key)), "version,git,repository,recent,log");
            Check("diag-git-version", diagSections.First(section => section.Key == "git").Content.Contains("git version", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("diag-repo-summary", diagSections.First(section => section.Key == "repository").Content.Contains("已跟踪改动", StringComparison.Ordinal) ? "true" : "false", "true");
            Check("diag-recent-has-entry", diagSections.First(section => section.Key == "recent").Content.Contains("rotate padding", StringComparison.Ordinal) ? "true" : "false", "true");
            var notARepoRoot = Path.Combine(logRoot, "no-repo");
            Directory.CreateDirectory(notARepoRoot);
            var noRepoSummary = resetService.BuildDiagnosticSections(notARepoRoot, logger)
                .First(section => section.Key == "repository").Content;
            Check("diag-repo-missing", noRepoSummary.Contains("不是 Git 仓库", StringComparison.Ordinal) ? "true" : "false", "true");

            var zipPath = Path.Combine(logRoot, "diag.zip");
            DiagnosticPackage.Export(zipPath, diagSections);
            Check("diag-zip-exists", File.Exists(zipPath) ? "true" : "false", "true");
            using (var zip = System.IO.Compression.ZipFile.OpenRead(zipPath))
            {
                Check("diag-zip-entries", string.Join(",", zip.Entries.Select(entry => entry.FullName)), "manifest.txt,version.txt,git.txt,repository.txt,recent.txt,log.txt");
                using var reader = new StreamReader(zip.Entries.First(entry => entry.FullName == "manifest.txt").Open());
                var manifest = reader.ReadToEnd();
                Check("diag-manifest", manifest.Contains("包含 5 项", StringComparison.Ordinal) ? "true" : "false", "true");
            }

            var partialZip = Path.Combine(logRoot, "diag-partial.zip");
            DiagnosticPackage.Export(partialZip, diagSections.Where(section => section.Key is "version" or "log"));
            using (var zip = System.IO.Compression.ZipFile.OpenRead(partialZip))
            {
                Check("diag-partial-entries", zip.Entries.Count.ToString(), "3");
            }

            var secretSection = new DiagnosticSection("version", "版本信息", "自检用", credentialText);
            var secretZip = Path.Combine(logRoot, "diag-secret.zip");
            DiagnosticPackage.Export(secretZip, [secretSection]);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(secretZip))
            {
                using var reader = new StreamReader(zip.Entries.First(entry => entry.FullName == "version.txt").Open());
                Check("diag-zip-redacted", reader.ReadToEnd().Contains("s3cr3t-token", StringComparison.Ordinal) ? "true" : "false", "false");
            }

            DeleteDirectoryBestEffort(logRoot);

            // 第五十二刀：M5 REMOTE-05 凭据库 + REMOTE-07 网络分类与重试。
            var credRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-cred-{Guid.NewGuid():N}");
            Directory.CreateDirectory(credRoot);
            var credStore = new GitDeskCredentialStore(credRoot, preferWindowsStore: false);
            Check("credential-backend-file",
                credStore.Backend == GitDeskCredentialBackend.EncryptedFile ? "true" : "false", "true");
            var savedBackend = credStore.Save(new GitDeskCredential(
                "github.com", "wangfaning", GitDeskCredential.TokenKind, "ghp_secret_value"));
            Check("credential-save-backend",
                savedBackend == GitDeskCredentialBackend.EncryptedFile ? "true" : "false", "true");
            var credLoaded = credStore.Load("github.com");
            Check("credential-load-host", credLoaded?.Host ?? string.Empty, "github.com");
            Check("credential-load-user", credLoaded?.UserName ?? string.Empty, "wangfaning");
            Check("credential-load-secret", credLoaded?.Secret ?? string.Empty, "ghp_secret_value");
            Check("credential-load-kind", credLoaded?.KindText ?? string.Empty, "个人访问令牌");
            Check("credential-display-no-secret",
                (credLoaded?.Display ?? string.Empty).Contains("ghp_secret_value") ? "true" : "false", "false");
            var credFiles = Directory.GetFiles(credRoot, "*.cred");
            Check("credential-file-count", credFiles.Length.ToString(), "1");
            var credFileText = File.ReadAllText(credFiles[0]);
            Check("credential-file-encrypted",
                credFileText.Contains("ghp_secret_value") ? "true" : "false", "false");
            var credListed = credStore.List();
            Check("credential-list-count", credListed.Count.ToString(), "1");
            Check("credential-list-no-secret",
                credListed.Any(item => item.Secret.Contains("ghp_secret_value")) ? "true" : "false", "false");
            Check("credential-load-normalized", credStore.Load("HTTPS://github.com/x")?.UserName ?? string.Empty, "wangfaning");
            Check("credential-normalize-url",
                GitDeskCredentialStore.NormalizeHost("https://user:tok@GitHub.com/a/b.git"), "github.com");
            Check("credential-normalize-ssh",
                GitDeskCredentialStore.NormalizeHost("git@code.example.com:team/repo.git"), "code.example.com");
            Check("credential-normalize-bare",
                GitDeskCredentialStore.NormalizeHost("  github.com  "), "github.com");
            Check("credential-delete", credStore.Delete("github.com") ? "true" : "false", "true");
            Check("credential-deleted-load", credStore.Load("github.com") is null ? "true" : "false", "true");

            var guardPath = Path.Combine(credRoot, "attempts.json");
            var credGuard = new GitDeskCredentialGuard(guardPath);
            Check("guard-initial", credGuard.ShouldStopRetrying("github.com") ? "true" : "false", "false");
            credGuard.RecordFailure("github.com");
            credGuard.RecordFailure("github.com");
            Check("guard-after-two", credGuard.ShouldStopRetrying("github.com") ? "true" : "false", "false");
            var guardThird = credGuard.RecordFailure("github.com");
            Check("guard-third-count", guardThird.ToString(), "3");
            Check("guard-stop-after-three", credGuard.ShouldStopRetrying("github.com") ? "true" : "false", "true");
            Check("guard-describe-mentions-three",
                credGuard.Describe("github.com").Contains("3") ? "true" : "false", "true");
            credGuard.RecordSuccess("github.com");
            Check("guard-success-resets", credGuard.FailureCount("github.com").ToString(), "0");
            credGuard.RecordFailure("github.com");
            var credGuardReloaded = new GitDeskCredentialGuard(guardPath);
            Check("guard-persisted", credGuardReloaded.FailureCount("github.com").ToString(), "1");
            credGuardReloaded.ResetAll();
            Check("guard-reset-all", credGuardReloaded.FailureCount("github.com").ToString(), "0");

            var diagAuth = GitDeskRemoteDiagnoser.Classify(
                "fatal: Authentication failed for 'https://github.com/x/y.git'", 128, false);
            Check("diag-auth-kind", diagAuth.Kind.ToString(), "Auth");
            Check("diag-auth-no-retry", diagAuth.CanRetry ? "true" : "false", "false");
            Check("diag-auth-credential-problem", diagAuth.IsCredentialProblem ? "true" : "false", "true");
            var diagPermission = GitDeskRemoteDiagnoser.Classify(
                "remote: Permission to x/y.git denied to u.\nfatal: unable to access 'https://github.com/x/y.git/': The requested URL returned error: 403", 128, false);
            Check("diag-permission-kind", diagPermission.Kind.ToString(), "Permission");
            Check("diag-network-kind", GitDeskRemoteDiagnoser.Classify(
                "fatal: unable to access 'https://github.com/x/y.git/': Could not resolve host: github.com", 128, false).Kind.ToString(),
                "Network");
            Check("diag-network-retry", GitDeskRemoteDiagnoser.Classify(
                "fatal: the remote end hung up unexpectedly", 128, false).CanRetry ? "true" : "false", "true");
            Check("diag-timeout-kind", GitDeskRemoteDiagnoser.Classify(string.Empty, -1, true).Kind.ToString(), "Timeout");
            Check("diag-cert-kind", GitDeskRemoteDiagnoser.Classify(
                "fatal: unable to access: SSL certificate problem: self signed certificate", 128, false).Kind.ToString(),
                "Certificate");
            Check("diag-proxy-kind", GitDeskRemoteDiagnoser.Classify(
                "fatal: unable to access: CONNECT tunnel failed, response 407 proxy", 128, false).Kind.ToString(), "Proxy");
            Check("diag-lfs-kind", GitDeskRemoteDiagnoser.Classify(
                "error: failed to push some refs\nsmudge filter lfs failed", 1, false).Kind.ToString(), "Lfs");
            Check("diag-missing-kind", GitDeskRemoteDiagnoser.Classify(
                "remote: Repository not found.\nfatal: repository 'https://github.com/x/y.git/' not found", 128, false).Kind.ToString(),
                "RepositoryMissing");
            Check("diag-ok-none", GitDeskRemoteDiagnoser.Classify("anything", 0, false).Kind.ToString(), "None");
            var diagRejected = GitDeskRemoteDiagnoser.Classify(
                "To https://github.com/x/y.git\n ! [rejected]        main -> main (non-fast-forward)\nerror: failed to push some refs to 'https://github.com/x/y.git'", 1, false);
            Check("diag-rejected-kind", diagRejected.Kind.ToString(), "Rejected");
            Check("diag-rejected-no-retry", diagRejected.CanRetry ? "true" : "false", "false");
            Check("diag-lease-stale-kind", GitDeskRemoteDiagnoser.Classify(
                " ! [rejected]        main -> main (stale info)\nerror: failed to push some refs", 1, false).Kind.ToString(),
                "LeaseStale");
            Check("diag-summary-redacts",
                GitDeskRemoteDiagnoser.Classify(
                    "fatal: unable to access 'https://u:tok3n@github.com/x/y.git/': timeout", 128, false)
                    .Summary.Contains("tok3n") ? "true" : "false", "false");

            var lockProbeRoot = Path.Combine(credRoot, "lockrepo");
            Directory.CreateDirectory(Path.Combine(lockProbeRoot, ".git", "refs", "heads"));
            File.WriteAllText(Path.Combine(lockProbeRoot, ".git", "index.lock"), "x");
            File.WriteAllText(Path.Combine(lockProbeRoot, ".git", "refs", "heads", "main.lock"), "x");
            var leftover = GitDeskRemoteDiagnoser.FindLeftoverLocks(lockProbeRoot);
            Check("lock-detect-count", leftover.Count.ToString(), "2");
            Check("lock-not-deleted", File.Exists(Path.Combine(lockProbeRoot, ".git", "index.lock")) ? "true" : "false", "true");
            Check("lock-empty-repo", GitDeskRemoteDiagnoser.FindLeftoverLocks(string.Empty).Count.ToString(), "0");

            // 远端指向不存在的本地目录：git 报 “does not appear to be a git repository”，分类为不可重试，重试循环立刻停。
            RunGit(root, "remote", "add", "broken", Path.Combine(credRoot, "no-such-remote"));
            var retryServiceProgram = new LocalGitService();
            var retryResult = retryServiceProgram.FetchRemoteWithRetry(root, "broken", 3, 0);
            Check("retry-not-ok", retryResult.Ok ? "true" : "false", "false");
            Check("retry-stop-immediately", retryResult.Attempts.ToString(), "1");
            Check("retry-log-has-stop", retryResult.AttemptLog.Any(line => line.Contains("已停止")) ? "true" : "false", "true");
            Check("retry-last-diagnosis",
                retryResult.Last.Diagnosis?.Kind.ToString() ?? "null", "RepositoryMissing");
            RunGit(root, "remote", "remove", "broken");

            vm.RepositoryPath = Path.Combine(root, "missing-folder");
            vm.OpenRepositoryCommand.Execute(null);
            Check("missing-error", vm.HasRepositoryError ? "true" : "false", "true");
            Console.WriteLine($"CHECK missing-message error={vm.RepositoryError}");

            vm.RepositoryPath = root;
            vm.OpenRepositoryCommand.Execute(null);
            Check("reopen-branch", vm.RepositoryBranchText, "work");
            Check("reopen-state", vm.RepositoryStateText, "0 处改动 · 1 个未跟踪");
            await Task.Delay(100);
        }
        finally
        {
            DeleteDirectoryBestEffort(root);
        }

        Console.WriteLine($"RESULT {(failures.Count == 0 ? "OK" : "FAIL")} failures={failures.Count}");
        foreach (var failure in failures)
        {
            Console.WriteLine($"FAILED {failure}");
        }
    }

    /// <summary>
    /// 真窗口自检：真正启动主窗口，打开临时仓库，确认提交行渲染出来、点开后 diff 浮层渲染出 diff 文本。
    /// 这是补“界面从未点验”的缺口，不依赖桌面控制授权（进程自己驱动自己）。
    /// </summary>
    private static void RunRepositoryRenderSelfTest()
    {
        var failures = new List<string>();
        var root = Path.Combine(Path.GetTempPath(), $"gitdesk-render-{Guid.NewGuid():N}");
        var shotDir = Environment.GetEnvironmentVariable("GITDESK_SHOT_DIR") ?? Path.GetTempPath();

        void Check(string label, string actual, string expected)
        {
            var ok = actual == expected;
            if (!ok)
            {
                failures.Add($"{label}: expected {expected} actual {actual}");
            }

            Console.WriteLine($"CHECK {label} actual={actual} expected={expected} ok={ok}");
        }

        void Fail(string label, Exception ex)
        {
            failures.Add($"{label}: {ex.Message}");
            Console.WriteLine($"CHECK {label} error={ex.Message}");
        }

        try
        {
            Directory.CreateDirectory(root);

            // 最近仓库清单也走临时文件：一条能用的 root + 一条已经不在的路径，好验证"不可用 / 重新定位"。
            var recentFile = Path.Combine(Path.GetTempPath(), $"gitdesk-render-recent-{Guid.NewGuid():N}.json");
            var goneRecent = Path.Combine(root, "recent-gone");
            File.WriteAllText(
                recentFile,
                "[\"" + root.Replace("\\", "\\\\") + "\",\"" + goneRecent.Replace("\\", "\\\\") + "\"]");
            Environment.SetEnvironmentVariable("GITDESK_RECENT_FILE", recentFile);
            Environment.SetEnvironmentVariable(
                "GITDESK_SEARCH_HISTORY_FILE",
                Path.Combine(Path.GetTempPath(), $"gitdesk-render-query-history-{Guid.NewGuid():N}.json"));

            RunGit(root, "init", "-b", "work");
            RunGit(root, "config", "user.name", "GitDesk RenderTest");
            RunGit(root, "config", "user.email", "render@gitdesk.local");
            File.WriteAllText(Path.Combine(root, "a.txt"), "one" + Environment.NewLine + "alpha" + Environment.NewLine + "beta");
            RunGit(root, "add", "a.txt");
            RunGit(root, "commit", "-m", "first commit");
            File.WriteAllText(Path.Combine(root, "b.txt"), "two");
            RunGit(root, "add", "b.txt");
            RunGit(root, "commit", "-m", "second commit");
            File.WriteAllText(Path.Combine(root, "a.txt"), "one" + Environment.NewLine + "gamma" + Environment.NewLine + "beta");
            RunGit(root, "add", "a.txt");
            RunGit(root, "commit", "-m", "third commit");



            // 留一处未提交改动 + 一个未跟踪文件，让截图里能看到改动清单。
            File.WriteAllText(Path.Combine(root, "a.txt"), "one and more");
            File.WriteAllText(Path.Combine(root, "untracked.txt"), "x");
        }
        catch (Exception ex)
        {
            Fail("prepare", ex);
        }

        App.WindowReady = (window, vm) =>
        {
            DispatcherTimer.RunOnce(() =>
            {
                try
                {
                    vm.IsLoginVisible = false;
                    vm.RepositoryPath = root;
                    vm.OpenRepositoryCommand.Execute(null);
                    Check("render-open", vm.HasRepository ? "true" : "false", "true");

                    // 等一帧：提交列表与按钮模板在界面上真正实例化后再找。
                    DispatcherTimer.RunOnce(() =>
                    {
                        try
                        {
                            var commitButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Command == vm.RepositoryCommits[0].OpenDetailCommand);
                            Check("render-commit-row", commitButton is null ? "false" : "true", "true");
                            var stageButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Content is string text && text == "暂存");
                            Check("render-stage-button", stageButton is null ? "false" : "true", "true");
                            Check("render-stage-command", stageButton?.Command is null ? "false" : "true", "true");
                            var stageAllButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Content is string text && text == "全部暂存");
                            Check("render-stage-all-button", stageAllButton is null ? "false" : "true", "true");
                            Check("render-stage-all-command", stageAllButton?.Command is null ? "false" : "true", "true");
                            var unstageAllButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Content is string text && text == "取消全部暂存");
                            Check("render-unstage-all-button", unstageAllButton is null ? "false" : "true", "true");
                            Check("render-unstage-all-command", unstageAllButton?.Command is null ? "false" : "true", "true");
                            // 从零开始：真实按钮展开面板 → 输入控件与最近仓库行出现 → 截图 → 收起，不改变仓库状态。
                            var createToggle = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Content is string text && text == "新建 / 克隆");
                            Check("render-create-toggle", createToggle is null ? "false" : "true", "true");
                            createToggle?.Command?.Execute(null);
                            window.UpdateLayout();
                            Check("render-create-panel", vm.IsCreatePanelOpen ? "true" : "false", "true");
                            var createParentBox = window.GetVisualDescendants().OfType<TextBox>()
                                .FirstOrDefault(b => b.Watermark is string watermark
                                    && watermark.StartsWith("新建在哪个目录", StringComparison.Ordinal));
                            Check("render-create-parent", createParentBox is null ? "false" : "true", "true");
                            var cloneUrlBox = window.GetVisualDescendants().OfType<TextBox>()
                                .FirstOrDefault(b => b.Watermark is string watermark
                                    && watermark.StartsWith("仓库地址", StringComparison.Ordinal));
                            Check("render-clone-url", cloneUrlBox is null ? "false" : "true", "true");
                            var createRepoButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Content is string text && text == "新建仓库");
                            Check("render-create-button", createRepoButton?.Command is null ? "false" : "true", "true");
                            var recentButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Command is not null
                                    && vm.RecentRepositories.Any(row => ReferenceEquals(row.OpenCommand, b.Command)));
                            Check("render-recent-row", recentButton is null ? "false" : "true", "true");
                            Check("render-recent-lastopened",
                                window.GetVisualDescendants().OfType<TextBlock>()
                                    .Any(t => t.IsVisible && (t.Text ?? string.Empty).StartsWith("最后打开", StringComparison.Ordinal))
                                    ? "true" : "false", "true");
                            var recentMissingText = window.GetVisualDescendants().OfType<TextBlock>()
                                .FirstOrDefault(t => t.IsVisible && t.Name == "RecentMissingText");
                            Check("render-recent-missing-visible",
                                recentMissingText is null
                                    ? "false"
                                    : (recentMissingText.Text ?? string.Empty).Contains("不可用", StringComparison.Ordinal) ? "true" : "false",
                                "true");
                            var missingRow = vm.RecentRepositories.FirstOrDefault(row => row.IsMissing);
                            Check("render-recent-missing-status-empty",
                                missingRow is null ? "(none)" : missingRow.StatusText.Length == 0 ? "empty" : "not-empty", "empty");
                            var recentRelinkButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.IsVisible && b.Name == "RecentRelinkButton");
                            Check("render-recent-relink-button", recentRelinkButton?.Command is null ? "false" : "true", "true");

                            // 正常路径是后台补状态；这里同步补一遍再看截图，图里才能看到「分支 · 领先落后 · 改动数」。
                            vm.RefreshRecentStatuses();
                            var filledRow = vm.RecentRepositories.FirstOrDefault(row => !row.IsMissing);
                            Check("render-recent-status-filled",
                                filledRow is null
                                    ? "(none)"
                                    : filledRow.StatusText.Contains(" · ", StringComparison.Ordinal) ? "filled" : $"pending:{filledRow.StatusText}",
                                "filled");
                            window.UpdateLayout();
                            Check("shot-recent-list",
                                SaveWindowShot(window, Path.Combine(shotDir, "repo-recent-list.png")) ? "true" : "false", "true");
                            Check("shot-create-panel",
                                SaveWindowShot(window, Path.Combine(shotDir, "repo-create-panel.png")) ? "true" : "false", "true");
                            createToggle?.Command?.Execute(null);
                            window.UpdateLayout();
                            Check("render-create-panel-closed", vm.IsCreatePanelOpen ? "false" : "true", "true");

                            Check("shot-repo-panel", SaveWindowShot(window, Path.Combine(shotDir, "repo-panel.png")) ? "true" : "false", "true");

                            // 全部撤销：确认框要逐条列出受影响文件；截图后取消，不改变后续步骤的仓库状态。
                            var discardAllButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Content is string text && text == "全部撤销");
                            Check("render-discard-all-button", discardAllButton is null ? "false" : "true", "true");
                            Check("render-discard-all-command", discardAllButton?.Command is null ? "false" : "true", "true");
                            discardAllButton?.Command?.Execute(null);
                            window.UpdateLayout();
                            Check("render-discard-all-confirm", vm.IsDiscardAllConfirmOpen ? "true" : "false", "true");
                            Check("shot-discard-all-confirm", SaveWindowShot(window, Path.Combine(shotDir, "repo-discard-all-confirm.png")) ? "true" : "false", "true");
                            vm.CancelDiscardAllCommand.Execute(null);
                            window.UpdateLayout();
                            Check("render-discard-all-cancelled", vm.IsDiscardAllConfirmOpen ? "false" : "true", "true");

                            // 点“撤销改动”：先出确认框（不执行），截图后取消，再走原来的暂存流程。
                            var discardButton = window.GetVisualDescendants().OfType<Button>()
                                .FirstOrDefault(b => b.Content is string text && text == "撤销改动");
                            Check("render-discard-button", discardButton is null ? "false" : "true", "true");
                            Check("render-discard-command", discardButton?.Command is null ? "false" : "true", "true");
                            discardButton?.Command?.Execute(null);
                            DispatcherTimer.RunOnce(() =>
                            {
                                Check("render-discard-confirm", vm.IsDiscardConfirmOpen ? "true" : "false", "true");
                                Check("shot-discard-confirm", SaveWindowShot(window, Path.Combine(shotDir, "repo-discard-confirm.png")) ? "true" : "false", "true");
                                vm.CancelDiscardCommand.Execute(null);
                                Check("render-discard-cancelled", vm.IsDiscardConfirmOpen ? "false" : "true", "true");

                                // 点文件名看工作区差异：只读浮层打开、能看到这次的 +delta，截一张图后关闭。
                                var pathButton = window.GetVisualDescendants().OfType<Button>()
                                    .FirstOrDefault(b => b.Content is TextBlock label && label.Text == "a.txt" && b.IsVisible);
                                Check("render-workdiff-entry", pathButton is null ? "false" : "true", "true");
                                pathButton?.Command?.Execute(null);
                                DispatcherTimer.RunOnce(() =>
                                {
                                    Check("render-workdiff-open", vm.IsCommitDetailOpen ? "true" : "false", "true");
                                    Check("render-workdiff-diff", window.GetVisualDescendants().OfType<TextBlock>()
                                        .Any(t => t.Text == "+one and more") ? "true" : "false", "true");
                                    Check("shot-repo-working-diff", SaveWindowShot(window, Path.Combine(shotDir, "repo-working-diff.png")) ? "true" : "false", "true");

                                    // “文件历史”：在差异浮层里点按钮，按路径读 git log --follow，只读。
                                    var historyButton = window.GetVisualDescendants().OfType<Button>()
                                        .FirstOrDefault(b => b.Content is string text && text == "文件历史" && b.IsVisible);
                                    Check("render-file-history-entry", historyButton is null ? "false" : "true", "true");
                                    historyButton?.Command?.Execute(null);
                                    DispatcherTimer.RunOnce(() =>
                                    {
                                        Check("render-file-history-open", vm.IsFileHistoryOpen ? "true" : "false", "true");
                                        Check("render-file-history-items", vm.FileHistoryItems.Count > 0 ? "true" : "false", "true");
                                        Check("render-file-history-title", vm.FileHistoryTitle, "a.txt");
                                        Console.WriteLine($"CHECK file-history-hint {vm.FileHistoryHint}");
                                        Check("shot-file-history", SaveWindowShot(window, Path.Combine(shotDir, "repo-file-history.png")) ? "true" : "false", "true");
                                        vm.CloseFileHistoryCommand.Execute(null);
                                        window.UpdateLayout();

                                        // 逐行 blame：差异浮层的按钮 → 760 宽浮层，只读、基于 HEAD。
                                        var blameButton = window.GetVisualDescendants().OfType<Button>()
                                            .FirstOrDefault(b => b.Content is string blameText && blameText == "逐行 blame" && b.IsVisible);
                                        Check("render-blame-entry", blameButton is null ? "false" : "true", "true");
                                        Check("render-blame-entry-bound", blameButton?.Command is null ? "false" : "true", "true");
                                        vm.LoadBlameSync();
                                        window.UpdateLayout();
                                        Check("render-blame-open", vm.IsBlameOpen ? "true" : "false", "true");
                                        Check("render-blame-rows", vm.BlameItems.Count > 0 ? "true" : "false", "true");
                                        Check("render-blame-title", vm.BlameTitle, "a.txt");
                                        Check("render-blame-note-head",
                                            vm.BlameNote.Contains("HEAD", StringComparison.Ordinal) ? "true" : "false", "true");
                                        Check("render-blame-panel-box",
                                            window.GetVisualDescendants().OfType<Border>()
                                                .Any(b => Math.Abs(b.Width - 760) < 0.5) ? "true" : "false", "true");
                                        Check("render-blame-ignore-checks",
                                            window.GetVisualDescendants().OfType<CheckBox>()
                                                .Any(c => c.Content is string label && label == "忽略只改空白") ? "true" : "false", "true");
                                        Check("shot-blame-panel", SaveWindowShot(window, Path.Combine(shotDir, "repo-blame-panel.png")) ? "true" : "false", "true");

                                        // 双击某行 → 打开那条提交的只读详情，blame 自己收起来。
                                        var blameRow = vm.BlameItems[0];
                                        Check("render-blame-row-hash", blameRow.ShortHash.Length > 0 ? "true" : "false", "true");
                                        blameRow.OpenCommitCommand.Execute(null);
                                        window.UpdateLayout();
                                        Check("render-blame-jump-closed", vm.IsBlameOpen ? "true" : "false", "false");
                                        Check("render-blame-jump-commit",
                                            vm.IsCommitDetailOpen && vm.CommitDetailTitle.Length > 0 ? "true" : "false", "true");

                                        vm.CloseCommitDetailCommand.Execute(null);
                                        window.UpdateLayout();

                                        // 点一下“暂存”：同一行应变成“取消暂存”，并留一张暂存后的截图。
                                        stageButton?.Command?.Execute(null);
                                    }, TimeSpan.FromMilliseconds(160));
                                DispatcherTimer.RunOnce(() =>
                                {
                                    var unstageButton = window.GetVisualDescendants().OfType<Button>()
                                        .FirstOrDefault(b => b.Content is string text && text == "取消暂存");
                                    Check("render-unstage-after-stage", unstageButton is null ? "false" : "true", "true");
                                    Check("render-stage-status", vm.StatusMessage.Contains("已暂存", StringComparison.Ordinal) ? "true" : "false", "true");
                                Check("shot-repo-staged", SaveWindowShot(window, Path.Combine(shotDir, "repo-staged.png")) ? "true" : "false", "true");

                                // 再提交：填信息、点“提交”，等一帧后首条提交应是这次的内容。
                                vm.CommitMessage = "render commit";
                                var submitButton = window.GetVisualDescendants().OfType<Button>()
                                    .FirstOrDefault(b => b.Content is string text && text == "提交");
                                Check("render-commit-button", submitButton is null ? "false" : "true", "true");
                                Check("render-commit-command", submitButton?.Command is null ? "false" : "true", "true");
                                submitButton?.Command?.Execute(null);

                                DispatcherTimer.RunOnce(() =>
                                {
                                    Check("render-committed-subject", vm.RepositoryCommits[0].Subject, "render commit");
                                    Check("render-committed-message", vm.CommitMessage, "");
                                    Check("shot-repo-committed", SaveWindowShot(window, Path.Combine(shotDir, "repo-committed.png")) ? "true" : "false", "true");

                                    vm.RepositoryCommits[0].OpenDetailCommand.Execute(null);
                                    Check("render-overlay-state", vm.IsCommitDetailOpen ? "true" : "false", "true");

                                    DispatcherTimer.RunOnce(() =>
                                    {
                                        var diffBlocks = window.GetVisualDescendants().OfType<TextBlock>().ToList();
                                        var diffRendered = diffBlocks.Any(t => t.Text is not null
                                            && t.Text.Contains("diff --git", StringComparison.Ordinal));
                                        Check("render-diff-text", diffRendered ? "true" : "false", "true");
                                        // 行级高亮类挂在行容器 Grid 上；行号是独立的两列 TextBlock。
                                        var diffGrids = window.GetVisualDescendants().OfType<Grid>().ToList();
                                        Check("render-diff-added", diffGrids.Any(g => g.Classes.Contains("diffAdded")) ? "true" : "false", "true");
                                        Check("render-diff-removed", diffGrids.Any(g => g.Classes.Contains("diffRemoved")) ? "true" : "false", "true");
                                        Check("render-diff-hunk", diffGrids.Any(g => g.Classes.Contains("diffHunk")) ? "true" : "false", "true");
                                        Check("render-diff-gutter-old", diffBlocks.Any(t => t.Text == "1") ? "true" : "false", "true");
                                        Check("render-diff-gutter-new", diffBlocks.Any(t => t.Text == "3") ? "true" : "false", "true");
                                        Check("shot-commit-diff", SaveWindowShot(window, Path.Combine(shotDir, "commit-diff.png")) ? "true" : "false", "true");

                                        // hunk 折叠：表头上的“折叠”按钮真实可点，点完正文消失并出现隐藏行数提示。
                                        // 每一行都带同文案的按钮，靠 IsVisible 只露 hunk 行，所以这里要挑可见且可折叠的那个。
                                        var toggleButton = window.GetVisualDescendants().OfType<Button>()
                                            .FirstOrDefault(b => b.Content is string text && text == "折叠"
                                                && b.IsVisible
                                                && b.DataContext is DiffRowViewModel row && row.CanToggle);
                                        Check("render-hunk-toggle", toggleButton is null ? "false" : "true", "true");
                                        var rowsBefore = vm.CommitDetailLines.Count;
                                        toggleButton?.Command?.Execute(toggleButton.CommandParameter);

                                        DispatcherTimer.RunOnce(() =>
                                        {
                                            Check("render-hunk-collapsed", (vm.CommitDetailLines.Count < rowsBefore).ToString(), "True");
                                            var collapsedBlocks = window.GetVisualDescendants().OfType<TextBlock>().ToList();
                                            Check("render-hunk-collapsed-hint", collapsedBlocks.Any(t => t.Text is not null
                                                && t.Text.StartsWith("…已折叠", StringComparison.Ordinal)) ? "true" : "false", "true");
                                            var expandButton = window.GetVisualDescendants().OfType<Button>()
                                                .FirstOrDefault(b => b.Content is string text && text == "展开" && b.IsVisible);
                                            Check("render-hunk-expand-button", expandButton is null ? "false" : "true", "true");
                                            Check("shot-commit-diff-collapsed", SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-collapsed.png")) ? "true" : "false", "true");

                                            expandButton?.Command?.Execute(expandButton.CommandParameter);
                                            DispatcherTimer.RunOnce(() =>
                                            {
                                                Check("render-hunk-expanded", vm.CommitDetailLines.Count.ToString(), rowsBefore.ToString());

                                                // 全部折叠 / 全部展开：两个按钮真实可见且能一键切换。
                                                var collapseAllButton = window.GetVisualDescendants().OfType<Button>()
                                                    .FirstOrDefault(b => b.Content is string text && text == "全部折叠" && b.IsVisible);
                                                var expandAllButton = window.GetVisualDescendants().OfType<Button>()
                                                    .FirstOrDefault(b => b.Content is string text && text == "全部展开" && b.IsVisible);
                                                Check("render-collapse-all-button", collapseAllButton is null ? "false" : "true", "true");
                                                Check("render-expand-all-button", expandAllButton is null ? "false" : "true", "true");
                                                collapseAllButton?.Command?.Execute(null);

                                                DispatcherTimer.RunOnce(() =>
                                                {
                                                    Check("render-collapse-all-applied", (vm.CommitDetailLines.Count < rowsBefore).ToString(), "True");
                                                    Check("shot-commit-diff-collapse-all", SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-collapse-all.png")) ? "true" : "false", "true");
                                                    var expandAllAgain = window.GetVisualDescendants().OfType<Button>()
                                                        .FirstOrDefault(b => b.Content is string text && text == "全部展开" && b.IsVisible);
                                                    expandAllAgain?.Command?.Execute(null);

                                                    DispatcherTimer.RunOnce(() =>
                                                    {
                                                        Check("render-expand-all-applied", vm.CommitDetailLines.Count.ToString(), rowsBefore.ToString());
                                                        vm.CloseCommitDetailCommand.Execute(null);
                                                        window.UpdateLayout();

                                                        // 逐段暂存（写操作）：重新改一行 → 打开工作区 diff → 点“暂存此段” → 只这一段进索引。
                                                        File.WriteAllText(Path.Combine(root, "a.txt"), "one" + Environment.NewLine + "gamma" + Environment.NewLine + "delta");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        var stageRow = vm.RepositoryFiles.FirstOrDefault(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
                                                        stageRow?.OpenDiffCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-hunk-stage-entry", vm.CommitDetailLines.Any(l => l.CanStageHunk) ? "true" : "false", "true");
                                                        var stageHunkButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string text && text == "暂存此段" && b.IsVisible);
                                                        Check("render-hunk-stage-button", stageHunkButton is null ? "false" : "true", "true");
                                                        Check("shot-hunk-stage", SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-stage-hunk.png")) ? "true" : "false", "true");

                                                        // 多段勾选：hunk 头的勾选框勾上后，统计行的“暂存选中 N 段”按钮才可用。
                                                        var hunkBox = window.GetVisualDescendants().OfType<CheckBox>()
                                                            .FirstOrDefault(c => c.DataContext is DiffRowViewModel row && row.CanSelectHunk && c.IsVisible);
                                                        Check("render-hunk-select-box", hunkBox is null ? "false" : "true", "true");
                                                        Check("render-hunk-select-disabled", vm.CanApplySelectedHunks ? "true" : "false", "false");
                                                        if (hunkBox is not null)
                                                        {
                                                            hunkBox.IsChecked = true;
                                                        }

                                                        window.UpdateLayout();
                                                        Check("render-hunk-select-count", vm.SelectedHunkCount.ToString(), "1");
                                                        Check("render-hunk-select-label", vm.ApplySelectedLabel, "暂存选中 1 段");
                                                        var stageSelectedButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string text && text.StartsWith("暂存选中", StringComparison.Ordinal) && b.IsVisible);
                                                        Check("render-hunk-select-button", stageSelectedButton is null ? "false" : "true", "true");
                                                        Check("shot-hunk-select", SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-select-hunk.png")) ? "true" : "false", "true");
                                                        if (hunkBox is not null)
                                                        {
                                                            hunkBox.IsChecked = false;
                                                        }

                                                        window.UpdateLayout();

                                                        // 行级勾选：新增/删除行左侧也有勾选框，勾一行按钮就变“暂存选中 1 行”。
                                                        var lineBox = window.GetVisualDescendants().OfType<CheckBox>()
                                                            .FirstOrDefault(c => c.DataContext is DiffRowViewModel lineRow && lineRow.CanSelectLine && c.IsVisible);
                                                        Check("render-line-box", lineBox is null ? "false" : "true", "true");
                                                        if (lineBox is not null)
                                                        {
                                                            lineBox.IsChecked = true;
                                                        }

                                                        window.UpdateLayout();
                                                        Check("render-line-label", vm.ApplySelectedLabel, "暂存选中 1 行");
                                                        Check("shot-line-select", SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-select-line.png")) ? "true" : "false", "true");
                                                        if (lineBox is not null)
                                                        {
                                                            lineBox.IsChecked = false;
                                                        }

                                                        window.UpdateLayout();
                                                        stageHunkButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        var stagedNames = RunGitOutput(root, "diff", "--cached", "--name-only");
                                                        Check("render-hunk-stage-applied", stagedNames.Contains("a.txt", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-hunk-stage-status", vm.StatusMessage.Contains("已暂存", StringComparison.Ordinal) ? "true" : "false", "true");

                                                        // 已暂存差异：hunk 头换成“取消此段”，统计行给“全选 / 取消暂存选中 N 段”。
                                                        vm.CloseCommitDetailCommand.Execute(null);
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        var stagedRow = vm.RepositoryFiles.FirstOrDefault(f => f.Path.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
                                                        stagedRow?.OpenDiffCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-unstage-entry", vm.HasUnstageableDiff ? "true" : "false", "true");
                                                        var unstageButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string unstageText && unstageText == "取消此段" && b.IsVisible);
                                                        Check("render-unstage-button", unstageButton is null ? "false" : "true", "true");
                                                        var unstageBox = window.GetVisualDescendants().OfType<CheckBox>()
                                                            .FirstOrDefault(c => c.DataContext is DiffRowViewModel unstageRow && unstageRow.CanUnstageHunk && c.IsVisible);
                                                        Check("render-unstage-box", unstageBox is null ? "false" : "true", "true");
                                                        var selectAllButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string selectText && selectText == "全选" && b.IsVisible);
                                                        Check("render-unstage-select-all", selectAllButton is null ? "false" : "true", "true");
                                                        selectAllButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-unstage-count", vm.SelectedHunkCount.ToString(), "1");
                                                        Check("render-unstage-label", vm.ApplySelectedLabel, "取消暂存选中 1 段");
                                                        Check("render-unstage-toggle-label", vm.SelectAllLabel, "清空选择");
                                                        Check("shot-unstage-hunk", SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-unstage-hunk.png")) ? "true" : "false", "true");
                                                        var unstageApplyButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string applyText && applyText.StartsWith("取消暂存选中", StringComparison.Ordinal) && b.IsVisible);
                                                        Check("render-unstage-apply-button", unstageApplyButton is null ? "false" : "true", "true");
                                                        unstageApplyButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-unstage-applied",
                                                            RunGitOutput(root, "diff", "--cached", "--name-only").Contains("a.txt", StringComparison.Ordinal) ? "true" : "false",
                                                            "false");
                                                        Check("render-unstage-status", vm.StatusMessage.Contains("已从索引撤回", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        vm.CloseCommitDetailCommand.Execute(null);
                                                        RunGit(root, "restore", "--staged", "--", "a.txt");
                                                        RunGit(root, "restore", "--", "a.txt");
                                                        // 未跟踪文件加入索引：点“暂存”后真正进索引，按钮换“取消暂存”。
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var untrackedRow = vm.RepositoryFiles.FirstOrDefault(f => f.Path == "untracked.txt");
                                                        Check("render-untracked-row", untrackedRow is null ? "false" : "true", "true");
                                                        var stageUntrackedButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string stageText && stageText == "暂存" && b.IsVisible
                                                                && b.DataContext is RepositoryFileViewModel untrackedFile && untrackedFile.Path == "untracked.txt");
                                                        Check("render-untracked-stage-button", stageUntrackedButton is null ? "false" : "true", "true");
                                                        stageUntrackedButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-untracked-staged",
                                                            RunGitOutput(root, "diff", "--cached", "--name-only").Contains("untracked.txt", StringComparison.Ordinal) ? "true" : "false",
                                                            "true");
                                                        Check("shot-untracked-staged", SaveWindowShot(window, Path.Combine(shotDir, "repo-untracked-staged.png")) ? "true" : "false", "true");
                                                        RunGit(root, "restore", "--staged", "--", "untracked.txt");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();

                                                        // 重命名：git mv 之后一行显示新旧路径，只给“取消暂存”，点开是重命名差异。
                                                        RunGit(root, "mv", "a.txt", "a-renamed.txt");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var renameRow = vm.RepositoryFiles.FirstOrDefault(f => f.PathText.Contains("原 a.txt", StringComparison.Ordinal));
                                                        Check("render-rename-row", renameRow is null ? "false" : "true", "true");
                                                        var renameUnstageButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string renameText && renameText == "取消暂存" && b.IsVisible
                                                                && b.DataContext is RepositoryFileViewModel renameFile && renameFile.Path == "a-renamed.txt");
                                                        Check("render-rename-unstage-button", renameUnstageButton is null ? "false" : "true", "true");
                                                        Check("shot-rename-list", SaveWindowShot(window, Path.Combine(shotDir, "repo-renamed-list.png")) ? "true" : "false", "true");
                                                        renameRow?.OpenDiffCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-rename-meta", vm.CommitDetailMeta.Contains("重命名", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-rename-title", vm.CommitDetailTitle, "a-renamed.txt（原 a.txt）");
                                                        Check("shot-rename-diff", SaveWindowShot(window, Path.Combine(shotDir, "repo-renamed.png")) ? "true" : "false", "true");
                                                        vm.CloseCommitDetailCommand.Execute(null);
                                                        if (renameRow is not null)
                                                        {
                                                            renameRow.UnstageCommand.Execute(null);
                                                        }

                                                        window.UpdateLayout();
                                                        RunGit(root, "add", "--", "a.txt", "a-renamed.txt");
                                                        RunGit(root, "restore", "--staged", "--", "a.txt", "a-renamed.txt");
                                                        RunGit(root, "restore", "--", "a.txt");
                                                        File.Delete(Path.Combine(root, "a-renamed.txt"));
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        // 还原旧名：索引侧改名行给一次整文件还原，点开是确认框，确认后文件搬回旧名、索引回到 HEAD。
                                                        RunGit(root, "mv", "a.txt", "a-renamed.txt");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var restoreRow = vm.RepositoryFiles.FirstOrDefault(f => f.Path == "a-renamed.txt" && f.File.IsRename);
                                                        Check("render-restore-row", restoreRow is null ? "false" : "true", "true");
                                                        var restoreButtons = window.GetVisualDescendants().OfType<Button>()
                                                            .Where(b => b.Content is string restoreText && restoreText == "还原旧名" && b.IsVisible).ToList();
                                                        Check("render-restore-button",
                                                            restoreButtons.Any(b => b.DataContext is RepositoryFileViewModel rf && rf.Path == "a-renamed.txt") ? "true" : "false",
                                                            "true");
                                                        Check("shot-rename-restore-list", SaveWindowShot(window, Path.Combine(shotDir, "repo-rename-restore-list.png")) ? "true" : "false", "true");
                                                        restoreRow?.RestoreRenameCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-restore-confirm-open", vm.IsDiscardConfirmOpen ? "true" : "false", "true");
                                                        Check("render-restore-confirm-title", vm.DiscardConfirmTitle, "还原旧名？");
                                                        Check("render-restore-confirm-button",
                                                            window.GetVisualDescendants().OfType<Button>()
                                                                .Any(b => b.Content is string confirmText && confirmText == "还原旧名" && b.IsVisible && ReferenceEquals(b.DataContext, vm)) ? "true" : "false",
                                                            "true");
                                                        Check("shot-rename-restore-confirm", SaveWindowShot(window, Path.Combine(shotDir, "repo-rename-restore-confirm.png")) ? "true" : "false", "true");
                                                        vm.ConfirmDiscardCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-restore-old-back", File.Exists(Path.Combine(root, "a.txt")) ? "true" : "false", "true");
                                                        Check("render-restore-new-gone", File.Exists(Path.Combine(root, "a-renamed.txt")) ? "true" : "false", "false");
                                                        Check("render-restore-row-gone", vm.RepositoryFiles.Any(f => f.Path == "a-renamed.txt") ? "true" : "false", "false");
                                                        // 工作区侧改名：git 只报“删除 + 未跟踪”，按内容一致配对成一条重命名行，给“暂存 + 还原旧名”。
                                                        File.Move(Path.Combine(root, "a.txt"), Path.Combine(root, "a-moved.txt"));
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var wtRenderRow = vm.RepositoryFiles.FirstOrDefault(f => f.File.IsWorktreeRename);
                                                        Check("render-wtrename-row", wtRenderRow is null ? "false" : "true", "true");
                                                        Check("render-wtrename-path", wtRenderRow?.PathText ?? string.Empty, "a-moved.txt（原 a.txt）");
                                                        Check("render-wtrename-label", wtRenderRow?.Label ?? string.Empty, "重命名");
                                                        var wtStageButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string wtStageText && wtStageText == "暂存" && b.IsVisible
                                                                && b.DataContext is RepositoryFileViewModel wtFile && wtFile.Path == "a-moved.txt");
                                                        Check("render-wtrename-stage-button", wtStageButton is null ? "false" : "true", "true");
                                                        var wtRestoreButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string wtRestoreText && wtRestoreText == "还原旧名" && b.IsVisible
                                                                && b.DataContext is RepositoryFileViewModel wtRestoreFile && wtRestoreFile.Path == "a-moved.txt");
                                                        Check("render-wtrename-restore-button", wtRestoreButton is null ? "false" : "true", "true");
                                                        Check("shot-wtrename-list",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-worktree-rename-list.png")) ? "true" : "false", "true");
                                                        wtRenderRow?.RestoreRenameCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-wtrename-confirm-open", vm.IsDiscardConfirmOpen ? "true" : "false", "true");
                                                        Check("render-wtrename-confirm-text",
                                                            vm.DiscardConfirmText.Contains("还没进索引", StringComparison.Ordinal) ? "true" : vm.DiscardConfirmText, "true");
                                                        Check("shot-wtrename-confirm",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-worktree-rename-confirm.png")) ? "true" : "false", "true");
                                                        vm.ConfirmDiscardCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-wtrename-back", File.Exists(Path.Combine(root, "a.txt")) ? "true" : "false", "true");
                                                        Check("render-wtrename-gone",
                                                            vm.RepositoryFiles.Any(f => f.File.IsWorktreeRename) ? "true" : "false", "false");
                                                        // 改名同时改内容：相似度 ≥50% 仍认成一次改名，确认框里写出相似度。
                                                        var wtEditBefore = File.ReadAllText(Path.Combine(root, "a.txt"));
                                                        File.Move(Path.Combine(root, "a.txt"), Path.Combine(root, "a-edited.txt"));
                                                        File.WriteAllText(
                                                            Path.Combine(root, "a-edited.txt"),
                                                            wtEditBefore + Environment.NewLine + "appended line" + Environment.NewLine);
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var wtEditRow = vm.RepositoryFiles.FirstOrDefault(f => f.File.IsWorktreeRename);
                                                        Check("render-wtrename-edit-row", wtEditRow is null ? "false" : "true", "true");
                                                        Check("render-wtrename-edit-similarity",
                                                            wtEditRow is not null && wtEditRow.File.RenameSimilarity > 0 ? "true" : "false", "true");
                                                        Check("shot-wtrename-edit",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-worktree-rename-modified.png")) ? "true" : "false", "true");
                                                        wtEditRow?.RestoreRenameCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-wtrename-edit-confirm-text",
                                                            vm.DiscardConfirmText.Contains("相似度", StringComparison.Ordinal) ? "true" : vm.DiscardConfirmText, "true");
                                                        Check("shot-wtrename-edit-confirm",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-worktree-rename-modified-confirm.png")) ? "true" : "false", "true");
                                                        vm.ConfirmDiscardCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-wtrename-edit-back", File.Exists(Path.Combine(root, "a.txt")) ? "true" : "false", "true");
                                                        RunGit(root, "checkout", "--", "a.txt");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        // 提交间比较：勾两条 → 按钮可用 → 浮层给“旧 → 新”的差异。
                                                        var compareButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string compareText && compareText.StartsWith("勾两条提交对比", StringComparison.Ordinal) && b.IsVisible);
                                                        Check("render-compare-button", compareButton is null ? "false" : "true", "true");
                                                        Check("render-compare-disabled", vm.CanCompareCommits ? "true" : "false", "false");
                                                        var commitBoxes = window.GetVisualDescendants().OfType<CheckBox>()
                                                            .Where(c => c.DataContext is MainWindowViewModel.RepositoryCommitViewModel && c.IsVisible).Take(2).ToList();
                                                        Check("render-compare-boxes", commitBoxes.Count.ToString(), "2");
                                                        foreach (var box in commitBoxes)
                                                        {
                                                            box.IsChecked = true;
                                                        }

                                                        window.UpdateLayout();
                                                        Check("render-compare-label", vm.CompareCommitsLabel, "对比选中 2 条");
                                                        Check("render-compare-enabled", vm.CanCompareCommits ? "true" : "false", "true");
                                                        Check("shot-commit-select", SaveWindowShot(window, Path.Combine(shotDir, "repo-commit-select.png")) ? "true" : "false", "true");
                                                        compareButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-compare-open", vm.IsCommitDetailOpen ? "true" : "false", "true");
                                                        Check("render-compare-title", vm.CommitDetailTitle.Contains("→", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-compare-meta", vm.CommitDetailMeta, "两次提交之间的差异（旧 → 新）");
                                                        Check("shot-compare", SaveWindowShot(window, Path.Combine(shotDir, "commit-compare.png")) ? "true" : "false", "true");
                                                        // 第二十三刀：从共同祖先起（三点）比较，标题与口径随勾选切换，仍只读。
                                                        var mergeBaseBox = window.GetVisualDescendants().OfType<CheckBox>()
                                                            .FirstOrDefault(b => b.IsVisible && ReferenceEquals(b.DataContext, vm)
                                                                && b.Content is string boxText && boxText == "从共同祖先起");
                                                        Check("render-mergebase-box", mergeBaseBox is null ? "false" : "true", "true");
                                                        vm.CompareFromMergeBase = true;
                                                        window.UpdateLayout();
                                                        Check("render-mergebase-hint", vm.CompareModeHint, "从共同祖先起（merge-base → 新）");
                                                        vm.CompareCommitsCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-mergebase-title",
                                                            vm.CommitDetailTitle.Contains("（从共同祖先起）", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-mergebase-meta", vm.CommitDetailMeta, "从共同祖先起的差异（merge-base → 新）");
                                                        Check("shot-compare-mergebase",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "commit-compare-merge-base.png")) ? "true" : "false", "true");
                                                        vm.CompareFromMergeBase = false;
                                                        // 第十九刀：当前行高亮 + 按行号跳转（只读，不改仓库）。
                                                        Check("render-jump-empty", (vm.HasCurrentLine ? "true" : "false") + "|" + vm.JumpLineInput, "false|");
                                                        var firstLocatable = vm.CommitDetailLines.FirstOrDefault(r => r.CanLocate && r.NewNumber is > 0);
                                                        firstLocatable?.SelectCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-jump-clicked", vm.HasCurrentLine ? "true" : "false", "true");
                                                        Check("render-jump-clicked-text",
                                                            vm.CurrentLineText.StartsWith("当前 新第", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-jump-clicked-input", vm.JumpLineInput, (firstLocatable?.NewNumber ?? 0).ToString());
                                                        Check("render-jump-single-current",
                                                            vm.CommitDetailLines.Count(r => r.IsCurrent).ToString(), "1");
                                                        Check("shot-diff-jump",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-jump.png")) ? "true" : "false", "true");
                                                        vm.JumpLineInput = "0";
                                                        vm.JumpToLineCommand.Execute(null);
                                                        Check("render-jump-invalid", vm.StatusMessage, "行号要填正整数");
                                                        vm.JumpLineInput = "9999";
                                                        vm.JumpToLineCommand.Execute(null);
                                                        Check("render-jump-missing",
                                                            vm.StatusMessage.Contains("不在这段差异里", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        var targetNumber = vm.CommitDetailLines.Where(r => r.NewNumber is > 0).Select(r => r.NewNumber!.Value).Max();
                                                        vm.JumpLineInput = targetNumber.ToString();
                                                        vm.JumpToLineCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-jump-ok", vm.StatusMessage, $"已定位到第 {targetNumber} 行");
                                                        Check("render-jump-ok-current",
                                                            vm.CommitDetailLines.Any(r => r.IsCurrent && r.NewNumber == targetNumber) ? "true" : "false", "true");
                                                        vm.CollapseAllHunksCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var hidden = vm.CommitDetailLines.Any(r => r.NewNumber == targetNumber) ? "true" : "false";
                                                        Check("render-jump-collapsed-hidden", hidden, "false");
                                                        vm.JumpLineInput = targetNumber.ToString();
                                                        vm.JumpToLineCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-jump-auto-expand",
                                                            vm.CommitDetailLines.Any(r => r.IsCurrent && r.NewNumber == targetNumber) ? "true" : "false", "true");
                                                        vm.ClearCurrentLineCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-jump-cleared",
                                                            (vm.HasCurrentLine ? "true" : "false") + "|" + vm.CommitDetailLines.Count(r => r.IsCurrent), "false|0");
                                                        // 第二十刀：拖拽批量选行（同一区间重算，回缩能取消）。
                                                        File.WriteAllText(Path.Combine(root, "b.txt"), "two changed\ndrag one\ndrag two\n");
                                                        vm.OpenRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var dragFileButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.DataContext is RepositoryFileViewModel dragFile && dragFile.Path == "b.txt" && b.IsVisible);
                                                        Check("render-drag-row", dragFileButton is null ? "false" : "true", "true");
                                                        dragFileButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-drag-overlay", vm.HasStageableDiff ? "true" : "false", "true");
                                                        var dragRows = vm.CommitDetailLines.Where(r => r.CanSelectLine).ToList();
                                                        Check("render-drag-selectable", dragRows.Count >= 2 ? "true" : "false", "true");
                                                        vm.BeginLineDrag();
                                                        vm.ApplyLineDragRange(dragRows[0], dragRows[^1]);
                                                        window.UpdateLayout();
                                                        Check("render-drag-all",
                                                            vm.CommitDetailLines.Count(r => r.IsLineSelected).ToString(), dragRows.Count.ToString());
                                                        Check("render-drag-label", vm.ApplySelectedLabel, $"暂存选中 {dragRows.Count} 行");
                                                        Check("shot-drag-select",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-drag-select.png")) ? "true" : "false", "true");
                                                        vm.ApplyLineDragRange(dragRows[^1], dragRows[0]);
                                                        Check("render-drag-reverse",
                                                            vm.CommitDetailLines.Count(r => r.IsLineSelected).ToString(), dragRows.Count.ToString());
                                                        vm.ApplyLineDragRange(dragRows[0], dragRows[0]);
                                                        Check("render-drag-shrink",
                                                            vm.CommitDetailLines.Count(r => r.IsLineSelected).ToString(), "1");
                                                        vm.EndLineDrag();
                                                        vm.ToggleSelectAllHunksCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-drag-cleared",
                                                            vm.CommitDetailLines.Count(r => r.IsLineSelected).ToString(), "0");
                                                        // 第二十一刀：单行“整行替换”成组提示（勾一侧 → 提示 → 一键勾齐）。
                                                        var removedRow = vm.CommitDetailLines.First(r => r.CanSelectLine && r.IsRemoved);
                                                        removedRow.IsLineSelected = true;
                                                        window.UpdateLayout();
                                                        Check("render-pair-hint", vm.HasUnpairedReplace ? "true" : "false", "true");
                                                        Check("render-pair-text", vm.UnpairedReplaceText, "1 处替换只勾了一部分");
                                                        Check("shot-pair-hint",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "commit-diff-pair-hint.png")) ? "true" : "false", "true");
                                                        vm.PairWholeReplaceCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-pair-fixed",
                                                            vm.CommitDetailLines.Count(r => r.IsLineSelected).ToString(), dragRows.Count.ToString());
                                                        Check("render-pair-hint-gone", vm.HasUnpairedReplace ? "true" : "false", "false");
                                                        Check("render-pair-status", vm.StatusMessage, "已按组补齐 1 处替换");
                                                        foreach (var row in vm.CommitDetailLines)
                                                        {
                                                            row.IsLineSelected = false;
                                                        }

                                                        // 反向：只勾新增侧也提示，补齐同样覆盖整组。
                                                        vm.CommitDetailLines.First(r => r.CanSelectLine && r.IsAdded).IsLineSelected = true;
                                                        window.UpdateLayout();
                                                        Check("render-pair-hint-added", vm.HasUnpairedReplace ? "true" : "false", "true");
                                                        vm.PairWholeReplaceCommand.Execute(null);
                                                        Check("render-pair-fixed-added",
                                                            vm.CommitDetailLines.Count(r => r.IsLineSelected).ToString(), dragRows.Count.ToString());
                                                        Check("render-pair-hint-gone-added", vm.HasUnpairedReplace ? "true" : "false", "false");
                                                        foreach (var row in vm.CommitDetailLines)
                                                        {
                                                            row.IsLineSelected = false;
                                                        }

                                                        window.UpdateLayout();

                                                        vm.CloseCommitDetailCommand.Execute(null);
                                                        RunGit(root, "checkout", "--", "b.txt");
                                                        vm.OpenRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();


                                                        vm.CloseCommitDetailCommand.Execute(null);
                                                        foreach (var box in commitBoxes)
                                                        {
                                                            box.IsChecked = false;
                                                        }

                                                        window.UpdateLayout();

                                                        // 第二十四刀：本地分支下拉——只列本地分支，切换后仓库卡立即换分支名。
                                                        RunGit(root, "branch", "alt", "HEAD~1");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var branchBox = window.GetVisualDescendants().OfType<ComboBox>()
                                                            .FirstOrDefault(c => c.IsVisible && ReferenceEquals(c.DataContext, vm)
                                                                && c.ItemsSource is IEnumerable<string> branchNames
                                                                && branchNames.Contains("work") && branchNames.Contains("alt"));
                                                        Check("render-branch-box", branchBox is null ? "false" : "true", "true");
                                                        Check("render-branch-choices", vm.HasBranchChoices ? "true" : "false", "true");
                                                        vm.SelectedBranch = "alt";
                                                        window.UpdateLayout();
                                                        Check("render-branch-switched", vm.RepositoryBranchText, "alt");
                                                        Check("render-branch-selected", (branchBox?.SelectedItem as string) ?? "—", "alt");
                                                        Check("shot-branch-switch",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-branch-switch.png")) ? "true" : "false", "true");
                                                        vm.SelectedBranch = "work";
                                                        window.UpdateLayout();
                                                        Check("render-branch-back", vm.RepositoryBranchText, "work");
                                                        RunGit(root, "branch", "-D", "alt");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();

                                                        // 第 41 刀：分支面板——按钮可见、面板打开、新建后切回、行内文字渲染，出图。
                                                        var branchPanelButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content is string branchLabel && branchLabel == "分支");
                                                        Check("render-branch-panel-button", branchPanelButton is null ? "false" : "true", "true");
                                                        branchPanelButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-panel-open", vm.IsBranchPanelOpen ? "true" : "false", "true");
                                                        vm.NewBranchName = "render-panel";
                                                        vm.CreateBranchCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-panel-created", vm.RepositoryBranchText, "render-panel");
                                                        vm.BranchRows.First(r => r.Name == "work").SwitchCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-panel-back", vm.RepositoryBranchText, "work");
                                                        Check("render-branch-panel-rows",
                                                            window.GetVisualDescendants().OfType<TextBlock>()
                                                                .Any(t => t.IsVisible && t.Text == "render-panel") ? "true" : "false", "true");
                                                        Check("shot-branch-panel",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-branch-panel.png")) ? "true" : "false", "true");
                                                        vm.BranchRows.First(r => r.Name == "render-panel").DeleteCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-panel-deleted", vm.BranchRows.Any(r => r.Name == "render-panel") ? "true" : "false", "false");
                                                        vm.CloseBranchPanelCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-panel-closed", vm.IsBranchPanelOpen ? "true" : "false", "false");

                                                        // 第 42 刀：起点、脏工作区三选一、合并策略与预演确认。
                                                        branchPanelButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        var startPointBox = window.GetVisualDescendants().OfType<ComboBox>()
                                                            .FirstOrDefault(c => c.IsVisible && c.Name == "BranchStartPointBox");
                                                        Check("render-branch-start-box", startPointBox is null ? "false" : "true", "true");
                                                        Check("render-branch-start-editable", startPointBox is null || !startPointBox.IsEditable ? "false" : "true", "true");
                                                        Check("render-branch-start-options",
                                                            vm.BranchStartPointOptions.Contains("work") ? "true" : "false", "true");
                                                        var switchBox = window.GetVisualDescendants().OfType<CheckBox>()
                                                            .FirstOrDefault(c => c.IsVisible && c.Name == "SwitchToNewBranchBox");
                                                        Check("render-branch-switch-checkbox", switchBox?.IsChecked == true ? "true" : "false", "true");
                                                        var upstreamBox = window.GetVisualDescendants().OfType<CheckBox>()
                                                            .FirstOrDefault(c => c.IsVisible && c.Name == "SetUpstreamBox");
                                                        Check("render-branch-upstream-checkbox", upstreamBox is null ? "false" : (upstreamBox.IsChecked == true ? "on" : "off"), "off");
                                                        vm.NewBranchName = "bad name";
                                                        window.UpdateLayout();
                                                        Check("render-branch-name-hint", vm.NewBranchNameHint, "git 不接受这个名字：bad name");
                                                        Check("render-branch-name-hint-visible",
                                                            window.GetVisualDescendants().OfType<TextBlock>()
                                                                .Any(t => t.IsVisible && t.Name == "BranchNameHintText") ? "true" : "false", "true");
                                                        vm.NewBranchName = string.Empty;
                                                        window.UpdateLayout();
                                                        var dirtyBox = window.GetVisualDescendants().OfType<ComboBox>()
                                                            .FirstOrDefault(c => c.IsVisible && c.Name == "DirtyActionBox");
                                                        Check("render-branch-dirty-options", dirtyBox is null ? "—" : string.Join("|", dirtyBox.ItemsSource.Cast<string>()),
                                                            "拒绝：先提交或撤销|带上改动一起切|先暂存，切完再恢复");
                                                        var strategyBox = window.GetVisualDescendants().OfType<ComboBox>()
                                                            .FirstOrDefault(c => c.IsVisible && c.Name == "MergeStrategyBox");
                                                        Check("render-branch-strategy-options", strategyBox is null ? "—" : string.Join("|", strategyBox.ItemsSource.Cast<string>()),
                                                            "默认（能快进就快进）|只允许快进|强制生成合并提交|压成一个提交");
                                                        Check("render-branch-merge-confirm-hidden", vm.IsMergeConfirmOpen ? "true" : "false", "false");
                                                        vm.BranchStartPoint = "HEAD~1";
                                                        vm.NewBranchName = "render-merge";
                                                        vm.CreateBranchCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-from-point", vm.RepositoryBranchText, "render-merge");
                                                        Check("render-branch-from-point-behind", vm.BranchRows.Any(r => r.Name == "work") ? "true" : "false", "true");
                                                        vm.BranchStartPoint = string.Empty;
                                                        vm.BranchRows.First(r => r.Name == "work").SwitchCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        vm.BranchRows.First(r => r.Name == "render-merge").MergeCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-merge-preview", vm.IsMergeConfirmOpen ? "true" : "false", "true");
                                                        Check("render-branch-merge-preview-text", vm.MergePreviewText, "已经是最新的：这个分支没有要合进来的提交");
                                                        Check("render-branch-merge-confirm-visible",
                                                            window.GetVisualDescendants().OfType<Button>()
                                                                .Any(b => b.IsVisible && b.Name == "ConfirmMergeButton") ? "true" : "false", "true");
                                                        Check("shot-branch-merge-preview",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-branch-merge-preview.png")) ? "true" : "false", "true");
                                                        vm.CancelMergeCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-merge-cancelled", vm.IsMergeConfirmOpen ? "true" : "false", "false");
                                                        vm.BranchRows.First(r => r.Name == "render-merge").DeleteCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-branch-merge-cleaned", vm.BranchRows.Any(r => r.Name == "render-merge") ? "true" : "false", "false");
                                                        vm.CloseBranchPanelCommand.Execute(null);
                                                        window.UpdateLayout();

                                                        // 第 44 刀：Stash 面板——按钮可见、面板打开、存一条带未跟踪、出预览、出图、弹出恢复、关面板。
                                                        var stashButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content is string stashLabel && stashLabel == "Stash");
                                                        Check("render-stash-button", stashButton is null ? "false" : "true", "true");
                                                        stashButton?.Command?.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-stash-panel-open", vm.IsStashPanelOpen ? "true" : "false", "true");
                                                        Check("render-stash-panel-box",
                                                            window.GetVisualDescendants().OfType<TextBox>()
                                                                .Any(t => t.IsVisible && t.Name == "StashMessageBox") ? "true" : "false", "true");
                                                        var stashFile = Path.Combine(root, "stash-render.txt");
                                                        File.WriteAllText(stashFile, "stash render" + Environment.NewLine);
                                                        vm.StashMessage = "渲染自检";
                                                        vm.StashIncludeUntracked = true;
                                                        window.UpdateLayout();
                                                        Check("render-stash-untracked-checked",
                                                            window.GetVisualDescendants().OfType<CheckBox>()
                                                                .Any(c => c.IsVisible && c.Name == "StashUntrackedBox" && c.IsChecked == true) ? "true" : "false", "true");
                                                        vm.SaveStashCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-stash-saved", vm.StashRows.Count.ToString(), "1");
                                                        Check("render-stash-hint", vm.StashHint.Contains("已存成 stash@{0}", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-stash-untracked-hint", vm.StashHint.Contains("连带", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-stash-file-gone", File.Exists(stashFile) ? "true" : "false", "false");
                                                        vm.StashRows[0].PreviewCommand.Execute(0);
                                                        window.UpdateLayout();
                                                        Check("render-stash-preview", vm.HasStashPreview ? "true" : "false", "true");
                                                        Check("render-stash-preview-text", vm.StashPreviewText.Contains("+stash render", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-stash-preview-visible",
                                                            window.GetVisualDescendants().OfType<TextBlock>()
                                                                .Any(t => t.IsVisible && t.Name == "StashPreviewBlock") ? "true" : "false", "true");
                                                        Check("shot-stash-panel",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-stash-panel.png")) ? "true" : "false", "true");
                                                        vm.StashRows[0].PopCommand.Execute(0);
                                                        window.UpdateLayout();
                                                        Check("render-stash-popped", vm.StashRows.Count.ToString(), "0");
                                                        Check("render-stash-file-back", File.Exists(stashFile) ? "true" : "false", "true");
                                                        vm.CloseStashPanelCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-stash-panel-closed", vm.IsStashPanelOpen ? "true" : "false", "false");
                                                        if (File.Exists(stashFile))
                                                        {
                                                            File.Delete(stashFile);
                                                        }

                                                        // 第二十五刀：远端清单 + 只读连接测试。
                                                        var renderRemoteRoot = Path.Combine(Path.GetTempPath(), $"gitdesk-render-remote-{Guid.NewGuid():N}");
                                                        Directory.CreateDirectory(renderRemoteRoot);
                                                        RunGit(renderRemoteRoot, "init", "--bare", "-b", "work");
                                                        RunGit(root, "remote", "add", "origin", renderRemoteRoot);
                                                        RunGit(root, "push", "origin", "work");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-remote-visible", vm.HasRemotes ? "true" : "false", "true");
                                                        Check("render-remote-count", vm.RepositoryRemotes.Count.ToString(), "1");
                                                        var remoteTestButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content as string == "测试连接");
                                                        Check("render-remote-button", remoteTestButton is null ? "false" : "true", "true");
                                                        var renderProbe = vm.ProbeRemoteNow(vm.RepositoryRemotes[0]);
                                                        window.UpdateLayout();
                                                        Check("render-remote-probe", renderProbe.Ok ? "true" : "false", "true");
                                                        Check("render-remote-probe-text", vm.RepositoryRemotes[0].ProbeText, "连接正常，可见 1 个分支");
                                                        var remoteFetchButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content as string == "抓取");
                                                        Check("render-remote-fetch-button", remoteFetchButton is null ? "false" : "true", "true");
                                                        Check("shot-remotes",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-remotes.png")) ? "true" : "false", "true");
                                                        RunGit(root, "update-ref", "-d", "refs/remotes/origin/work");
                                                        var renderFetch = vm.FetchRemoteNow(vm.RepositoryRemotes[0]);
                                                        window.UpdateLayout();
                                                        Check("render-remote-fetch", renderFetch.Ok ? "true" : "false", "true");
                                                        Check("render-remote-fetch-text", vm.RepositoryRemotes[0].FetchText,
                                                            "已抓取，更新 1 个远端分支（本地分支与工作区未动）");
                                                        Check("render-remote-fetch-status", vm.StatusMessage,
                                                            "远端 origin：已抓取，更新 1 个远端分支（本地分支与工作区未动）");
                                                        Check("shot-fetch",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-fetch.png")) ? "true" : "false", "true");

                                                        // 第五十二刀：网络异常分类 + 后台重试入口 + 凭据面板（秘密值不回填）。
                                                        vm.RepositoryRemotes[0].ApplyFetch(new LocalGitService.GitFetchResult(
                                                            false,
                                                            0,
                                                            "抓取失败：网络：检查代理 / DNS，或稍后重试｜unable to access",
                                                            new GitDeskRemoteDiagnosis(
                                                                GitDeskRemoteFailureKind.Network,
                                                                "网络",
                                                                "检查代理 / DNS，或稍后重试",
                                                                true,
                                                                false,
                                                                "unable to access")));
                                                        window.UpdateLayout();
                                                        Check("render-remote-diagnosis",
                                                            vm.RepositoryRemotes[0].HasDiagnosis ? "true" : "false", "true");
                                                        Check("render-remote-diagnosis-retry",
                                                            vm.RepositoryRemotes[0].CanRetry ? "true" : "false", "true");
                                                        var retryButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content as string == "后台重试");
                                                        Check("render-remote-retry-button", retryButton is null ? "false" : "true", "true");
                                                        var diagButtons = window.GetVisualDescendants().OfType<Button>()
                                                            .Count(b => b.IsVisible && b.Content as string == "诊断包");
                                                        Check("render-remote-diagnostics-button", diagButtons >= 2 ? "true" : "false", "true");
                                                        vm.RepositoryRemotes[0].CredentialsCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-credential-open",
                                                            vm.IsCredentialOpen ? "true" : "false", "true");
                                                        var credentialSaveButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Name == "SaveCredentialButton");
                                                        Check("render-credential-save-button",
                                                            credentialSaveButton is null ? "false" : "true", "true");
                                                        vm.CredentialHost = "github.com";
                                                        vm.CredentialUserName = "wangfaning";
                                                        vm.CredentialSecret = "ghp_render_only_token";
                                                        vm.CredentialIsToken = true;
                                                        vm.SaveCredentialCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-credential-saved",
                                                            vm.ShowCredentialOk ? "true" : "false", "true");
                                                        Check("render-credential-secret-cleared", vm.CredentialSecret, "");
                                                        Check("render-credential-backend-text",
                                                            vm.CredentialBackendText.Contains("凭据存放") ? "true" : "false", "true");
                                                        Check("render-credential-result-no-secret",
                                                            vm.CredentialResultText.Contains("ghp_render_only_token") ? "true" : "false", "false");
                                                        Check("shot-credential-panel",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-credential-panel.png")) ? "true" : "false", "true");
                                                        vm.DeleteCredentialCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-credential-deleted",
                                                            vm.CredentialResultText.Contains("已删除") ? "true" : "false", "true");
                                                        vm.CloseCredentialPanelCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-credential-closed",
                                                            vm.IsCredentialOpen ? "true" : "false", "false");

                                                        // 第二十七刀：推送——有上游且领先时才可点，确认框走浮层，推完“领先”归零。
                                                        RunGit(root, "branch", "--set-upstream-to=origin/work", "work");
                                                        File.AppendAllText(Path.Combine(root, "b.txt"), "render push" + Environment.NewLine);
                                                        RunGit(root, "add", "b.txt");
                                                        RunGit(root, "commit", "-m", "render push");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-push-text", vm.PushStatusText, "origin/work · 领先 1 · 落后 0");
                                                        Check("render-push-enabled", vm.CanPush ? "true" : "false", "true");
                                                        var pushButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content as string == "推送");
                                                        Check("render-push-button", pushButton is null ? "false" : "true", "true");
                                                        vm.RequestPushCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-push-confirm", vm.IsPushConfirmOpen ? "true" : "false", "true");
                                                        Check("render-push-title", vm.PushConfirmTitle, "推送到 origin/work？");
                                                        Check("shot-push-confirm",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-push-confirm.png")) ? "true" : "false", "true");
                                                        vm.CancelPushCommand.Execute(null);
                                                        var renderPush = vm.PushNow();
                                                        window.UpdateLayout();
                                                        Check("render-push-ok", renderPush.Ok ? "true" : "false", "true");
                                                        Check("render-push-status", vm.StatusMessage, "已推送 1 个提交到 origin/work");
                                                        Check("render-push-ahead-zero", vm.PushStatusText, "origin/work · 领先 0 · 落后 0");
                                                        Check("shot-pushed",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-pushed.png")) ? "true" : "false", "true");

                                                        // 第二十八刀：拉取——落后时可点，确认后 fetch + merge，快进后落后归零。
                                                        var renderOther = Path.Combine(Path.GetTempPath(), $"gitdesk-render-other-{Guid.NewGuid():N}");
                                                        RunGit(Path.GetTempPath(), "clone", renderRemoteRoot, renderOther);
                                                        RunGit(renderOther, "config", "user.name", "GitDesk RenderOther");
                                                        RunGit(renderOther, "config", "user.email", "other@local.test");
                                                        File.WriteAllText(Path.Combine(renderOther, "e.txt"), "remote ff" + Environment.NewLine);
                                                        RunGit(renderOther, "add", "e.txt");
                                                        RunGit(renderOther, "commit", "-m", "remote ff");
                                                        RunGit(renderOther, "push", "origin", "work");
                                                        vm.FetchRemoteNow(vm.RepositoryRemotes[0]);
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-pull-behind", vm.PushStatusText, "origin/work · 领先 0 · 落后 1");
                                                        Check("render-pull-enabled", vm.CanPull ? "true" : "false", "true");
                                                        var pullButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content as string == "拉取");
                                                        Check("render-pull-button", pullButton is null ? "false" : "true", "true");
                                                        vm.RequestPullCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-pull-confirm", vm.IsPullConfirmOpen ? "true" : "false", "true");
                                                        Check("render-pull-title", vm.PullConfirmTitle, "从 origin/work 拉取？");
                                                        Check("shot-pull-confirm",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-pull-confirm.png")) ? "true" : "false", "true");
                                                        vm.CancelPullCommand.Execute(null);
                                                        var renderPull = vm.PullNow();
                                                        window.UpdateLayout();
                                                        Check("render-pull-ok", renderPull.Ok ? "true" : "false", "true");
                                                        Check("render-pull-message", renderPull.Message, "已拉取 1 个提交（快进）");
                                                        Check("render-pull-behind-zero", vm.PushStatusText, "origin/work · 领先 0 · 落后 0");
                                                        Check("shot-pulled",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-pulled.png")) ? "true" : "false", "true");

                                                        // 第二十九刀：多行信息 + 改写最后一条提交（先造一条本地提交，避免“已推送”拦截）。
                                                        File.WriteAllText(Path.Combine(root, "f.txt"), "local amend" + Environment.NewLine);
                                                        RunGit(root, "add", "f.txt");
                                                        vm.CommitMessage = "local amend commit";
                                                        vm.CommitStagedCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        var renderAmendCount = RunGitOutput(root, "rev-list", "--count", "HEAD").Trim();
                                                        Check("render-amend-ahead", vm.PushStatusText, "origin/work · 领先 1 · 落后 0");
                                                        Check("render-amend-enabled", vm.CanAmend ? "true" : "false", "true");
                                                        var amendButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content as string == "并入最后一次提交");
                                                        Check("render-amend-button", amendButton is null ? "false" : "true", "true");
                                                        var commitButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.IsVisible && b.Content as string == "提交");
                                                        Check("render-amend-commit-button", commitButton is null ? "false" : "true", "true");
                                                        var messageBox = window.GetVisualDescendants().OfType<TextBox>()
                                                            .FirstOrDefault(t => t.AcceptsReturn);
                                                        Check("render-amend-multiline", messageBox is null ? "false" : "true", "true");
                                                        File.AppendAllText(Path.Combine(root, "f.txt"), "more amend" + Environment.NewLine);
                                                        RunGit(root, "add", "f.txt");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        vm.CommitMessage = "amend subject\n\nbody line";
                                                        window.UpdateLayout();
                                                        Check("render-amend-stat", vm.HasCommitMessageStat ? "true" : "false", "true");
                                                        Check("render-amend-stat-text",
                                                            vm.CommitMessageStatText.Contains("正文 1 行", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-amend-label", vm.AmendLabel, "改写最后一条提交");
                                                        vm.RequestAmendCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-amend-confirm", vm.IsAmendConfirmOpen ? "true" : "false", "true");
                                                        Check("render-amend-title", vm.AmendConfirmTitle, "改写最后一条提交？");
                                                        Check("shot-amend-confirm",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-amend-confirm.png")) ? "true" : "false", "true");
                                                        vm.ConfirmAmendCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-amend-subject", RunGitOutput(root, "log", "-1", "--format=%s").Trim(), "amend subject");
                                                        Check("render-amend-count", RunGitOutput(root, "rev-list", "--count", "HEAD").Trim(), renderAmendCount);
                                                        Check("render-amend-list", vm.RepositoryCommits[0].Subject, "amend subject");
                                                        Check("shot-amended",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-amended.png")) ? "true" : "false", "true");
                                                        // 造一次真正的分叉：先把当前改写结果推上去，再改写那条提交，于是领先 1 / 落后 1。
                                                        RunGit(root, "push", "origin", "work");
                                                        RunGit(root, "commit", "--amend", "--no-edit");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        Check("render-force-push-diverged", vm.PushStatusText, "origin/work · 领先 1 · 落后 1");
                                                        Check("render-force-push-enabled", vm.CanForcePush ? "true" : "false", "true");
                                                        vm.RequestForcePushCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-force-push-confirm", vm.IsForcePushConfirmOpen ? "true" : "false", "true");
                                                        Check("render-force-push-hint",
                                                            vm.ForcePushConfirmHint.Contains("--force-with-lease", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("shot-force-push-confirm",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-force-push-confirm.png")) ? "true" : "false", "true");
                                                        vm.CancelForcePushCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-force-push-cancel", vm.IsForcePushConfirmOpen ? "true" : "false", "false");
                                                        RunGit(root, "reset", "--hard", "origin/work");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        Check("render-force-push-restored", vm.PushStatusText, "origin/work · 领先 0 · 落后 0");

                                                        // 第 36 刀：改写中间提交的信息（reword）。
                                                        File.WriteAllText(Path.Combine(root, "r.txt"), "reword render 1" + Environment.NewLine);
                                                        RunGit(root, "add", "r.txt");
                                                        RunGit(root, "commit", "-m", "reword render 1");
                                                        File.WriteAllText(Path.Combine(root, "r.txt"), "reword render 2" + Environment.NewLine);
                                                        RunGit(root, "add", "r.txt");
                                                        RunGit(root, "commit", "-m", "reword render 2");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        var renderRewordRow = vm.RepositoryCommits.FirstOrDefault(c => c.Subject == "reword render 1");
                                                        Check("render-reword-button", renderRewordRow is not null && renderRewordRow.CanReword ? "true" : "false", "true");
                                                        Check("render-reword-pushed-hidden",
                                                            vm.RepositoryCommits.Any(c => !c.CanReword) ? "true" : "false", "true");
                                                        renderRewordRow!.RewordCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-reword-open", vm.IsRewordOpen ? "true" : "false", "true");
                                                        Check("render-reword-prefill", vm.RewordMessage, "reword render 1");
                                                        Check("shot-reword-open",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-reword-open.png")) ? "true" : "false", "true");
                                                        vm.RewordMessage = "reword render 1 (renamed)";
                                                        window.UpdateLayout();
                                                        vm.ConfirmRewordCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-reword-done", vm.IsRewordOpen ? "true" : "false", "false");
                                                        Check("render-reword-subject",
                                                            RunGitOutput(root, "log", "-1", "--format=%s", "HEAD~1").Trim(), "reword render 1 (renamed)");
                                                        Check("shot-reword-done",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-reword-done.png")) ? "true" : "false", "true");

                                                        // 第三十刀：冲突现场保留 → 面板 → 三方预览 → 用我的 → 完成合并。
                                                        RunGit(renderOther, "pull", "--ff-only", "origin", "work");
                                                        File.WriteAllText(Path.Combine(root, "a.txt"), "local render conflict" + Environment.NewLine);
                                                        RunGit(root, "add", "a.txt");
                                                        RunGit(root, "commit", "-m", "local render conflict");
                                                        File.WriteAllText(Path.Combine(renderOther, "a.txt"), "remote render conflict" + Environment.NewLine);
                                                        RunGit(renderOther, "add", "a.txt");
                                                        RunGit(renderOther, "commit", "-m", "remote render conflict");
                                                        RunGit(renderOther, "push", "origin", "work");
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        vm.FetchRemoteNow(vm.RepositoryRemotes[0]);
                                                        vm.RefreshRepositoryCommand.Execute(null);
                                                        vm.KeepPullConflict = true;
                                                        var renderConflictPull = vm.PullNow();
                                                        window.UpdateLayout();
                                                        Check("render-merge-kept", renderConflictPull.ConflictKept ? "true" : "false", "true");
                                                        Check("render-merge-panel", vm.HasMergeConflict ? "true" : "false", "true");
                                                        Check("render-merge-count", vm.MergeConflicts.Count.ToString(), "1");
                                                        Check("render-merge-complete-disabled", vm.CanCompleteMerge ? "true" : "false", "false");
                                                        var renderConflicted = vm.RepositoryFiles.FirstOrDefault(f => f.Path == "a.txt");
                                                        Check("render-merge-no-stage",
                                                            renderConflicted is not null && !renderConflicted.ShowStage && !renderConflicted.ShowDiscard
                                                                ? "true" : "false", "true");
                                                        Check("shot-merge-conflict",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-merge-conflict.png")) ? "true" : "false", "true");
                                                        vm.MergeConflicts[0].PreviewCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-merge-preview",
                                                            vm.IsConflictPreviewOpen
                                                            && vm.ConflictOursText.Contains("local render conflict", StringComparison.Ordinal)
                                                            && vm.ConflictTheirsText.Contains("remote render conflict", StringComparison.Ordinal)
                                                                ? "true" : "false", "true");
                                                        Check("shot-conflict-preview",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-conflict-preview.png")) ? "true" : "false", "true");
                                                        Check("render-merge-editor-markers",
                                                            vm.ConflictEditText.Contains("<<<<<<<", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-merge-blocks", vm.ConflictBlocks.Count.ToString(), "1");
                                                        Check("render-merge-blocks-hint",
                                                            vm.ConflictBlockHint.Contains("1 处", StringComparison.Ordinal) ? "true" : vm.ConflictBlockHint, "true");
                                                        Check("shot-conflict-blocks",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-conflict-blocks.png")) ? "true" : "false", "true");
                                                        vm.SaveConflictEditCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-merge-guard", vm.HasConflictSaveBlocked ? "true" : "false", "true");
                                                        Check("shot-conflict-blocked",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-conflict-save-blocked.png")) ? "true" : "false", "true");
                                                        vm.ConflictBlocksAllTheirsCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-merge-block-theirs",
                                                            !vm.ConflictEditText.Contains("<<<<<<<", StringComparison.Ordinal)
                                                            && vm.ConflictEditText.Contains("remote render conflict", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-merge-block-cleared", vm.ConflictBlocks.Count.ToString(), "0");
                                                        Check("shot-conflict-edit",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-conflict-edit.png")) ? "true" : "false", "true");
                                                        vm.ConflictEditText = "resolved: keep both" + Environment.NewLine;
                                                        window.UpdateLayout();
                                                        Check("render-merge-edit-stat",
                                                            vm.ConflictEditStatText.StartsWith("1 行", StringComparison.Ordinal) ? "true" : vm.ConflictEditStatText, "true");
                                                        Check("shot-conflict-edited",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-conflict-edited.png")) ? "true" : "false", "true");
                                                        vm.SaveConflictEditCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-merge-resolved", vm.MergeConflicts.Count.ToString(), "0");
                                                        Check("render-merge-edit-content",
                                                            File.ReadAllText(Path.Combine(root, "a.txt")).Trim(), "resolved: keep both");
                                                        Check("render-merge-can-complete", vm.CanCompleteMerge ? "true" : "false", "true");
                                                        vm.CompleteMergeNowCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-merge-done", vm.HasMergeConflict ? "true" : "false", "false");
                                                        Check("render-merge-status",
                                                            vm.StatusMessage.StartsWith("已完成合并 ", StringComparison.Ordinal) ? "true" : vm.StatusMessage, "true");
                                                        Check("shot-merge-completed",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-merge-completed.png")) ? "true" : "false", "true");

                                                        // 第 46 刀 REPO-01：非 Git 目录要落在异常条上（能直接去初始化），不是白屏也不是悄悄成功。
                                                        var renderPlain = Path.Combine(Path.GetTempPath(), $"gitdesk-render-plain-{Guid.NewGuid():N}");
                                                        Directory.CreateDirectory(renderPlain);
                                                        var openedPlain = vm.OpenRepositoryFromPath(renderPlain);
                                                        window.UpdateLayout();
                                                        Check("render-open-issue-opened", openedPlain ? "true" : "false", "false");
                                                        Check("render-open-issue-bar", vm.HasRepositoryOpenIssue ? "true" : "false", "true");
                                                        Check("render-open-issue-init", vm.CanInitHere ? "true" : "false", "true");
                                                        var initHereButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Name == "InitHereButton");
                                                        Check("render-open-issue-init-button",
                                                            initHereButton is null ? "false" : initHereButton.IsVisible ? "true" : "false", "true");
                                                        // 路径单独一行给 mono 文本，长路径不会把整段话挤成两截。
                                                        var issuePathText = window.GetVisualDescendants().OfType<SelectableTextBlock>()
                                                            .FirstOrDefault(t => t.IsVisible
                                                                && (t.Text ?? string.Empty).Contains(Path.GetFileName(renderPlain), StringComparison.Ordinal));
                                                        Check("render-open-issue-path", issuePathText is null ? "false" : "true", "true");
                                                        // 非仓库没有 git 数据可 fsck，诊断入口就该收起来，别给一个点了没用的按钮。
                                                        var openDiagnosisButton = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Name == "OpenDiagnosisButton");
                                                        Check("render-open-issue-diagnosis-button",
                                                            openDiagnosisButton is null ? "false" : openDiagnosisButton.IsVisible ? "true" : "false", "false");
                                                        Check("shot-open-issue",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-open-issue.png")) ? "true" : "false", "true");
                                                        DeleteDirectoryBestEffort(renderPlain);
                                                        vm.ForgetRecent(renderPlain);

                                                        // 真损坏的仓库：分支指针指向不存在的对象。体检要当场判坏，异常条上才给诊断入口。
                                                        var renderBroken = Path.Combine(Path.GetTempPath(), $"gitdesk-render-broken-{Guid.NewGuid():N}");
                                                        RunGit(Path.GetTempPath(), "clone", "--quiet", "--no-local", root, renderBroken);
                                                        var renderBranch = RunGitOutput(renderBroken, "rev-parse", "--abbrev-ref", "HEAD").Trim();
                                                        var renderBrokenRef = Path.Combine(renderBroken, ".git", "refs", "heads", renderBranch);
                                                        if (File.Exists(renderBrokenRef))
                                                        {
                                                            File.WriteAllText(renderBrokenRef, new string('a', 40) + "\n");
                                                            Check("render-open-broken-opened",
                                                                vm.OpenRepositoryFromPath(renderBroken) ? "true" : "false", "false");
                                                            window.UpdateLayout();
                                                            Check("render-open-broken-bar", vm.HasRepositoryOpenIssue ? "true" : "false", "true");
                                                            Check("render-open-broken-diagnosis-button",
                                                                openDiagnosisButton is null ? "false" : openDiagnosisButton.IsVisible ? "true" : "false", "true");
                                                            openDiagnosisButton?.Command?.Execute(null);
                                                            window.UpdateLayout();
                                                            Check("render-open-diagnosis-shown", vm.IsRepositoryDiagnosisOpen ? "true" : "false", "true");
                                                            var diagnosisText = window.GetVisualDescendants().OfType<SelectableTextBlock>()
                                                                .FirstOrDefault(t => t.Name == "RepositoryDiagnosisBlock");
                                                            Check("render-open-diagnosis-block",
                                                                diagnosisText is null ? "false" : diagnosisText.IsVisible ? "true" : "false", "true");
                                                            Check("render-open-diagnosis-text",
                                                                (vm.RepositoryDiagnosisText ?? string.Empty).Length > 0 ? "true" : "false", "true");
                                                            Check("shot-open-diagnosis",
                                                                SaveWindowShot(window, Path.Combine(shotDir, "repo-open-diagnosis.png")) ? "true" : "false", "true");
                                                            vm.CloseRepositoryDiagnosisCommand.Execute(null);
                                                            window.UpdateLayout();
                                                            Check("render-open-diagnosis-closed", vm.IsRepositoryDiagnosisOpen ? "false" : "true", "true");
                                                            vm.ForgetRecent(renderBroken);
                                                        }
                                                        else
                                                        {
                                                            Check("render-open-broken-skip", "no-ref", "no-ref");
                                                        }

                                                        // HIST-04：提交搜索面板 —— 入口在提交列表上方，展开、填条件、套结果、截图，再清回原样。
                                                        // 上一段停在坏仓库上，先回正常仓库，提交列表才有内容。
                                                        vm.OpenRepositoryFromPath(root);
                                                        window.UpdateLayout();
                                                        var filterToggle = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string toggleText && toggleText == "搜索提交" && b.IsVisible);
                                                        Check("render-query-entry", filterToggle is null ? "false" : "true", "true");
                                                        Check("render-query-entry-bound", filterToggle?.Command is null ? "false" : "true", "true");
                                                        vm.ToggleCommitFilterCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-query-panel-open", vm.IsCommitFilterOpen ? "true" : "false", "true");
                                                        Check("render-query-panel-visible",
                                                            window.GetVisualDescendants().OfType<TextBox>()
                                                                .Any(t => t.Watermark is string mark && mark.Contains("提交信息包含", StringComparison.Ordinal) && t.IsEffectivelyVisible) ? "true" : "false",
                                                            "true");
                                                        vm.CommitFilterContent = "render";
                                                        var renderQuery = vm.LoadCommitFilterSync();
                                                        window.UpdateLayout();
                                                        Check("render-query-ok", renderQuery.Ok ? "true" : "false", "true");
                                                        Check("render-query-count-text",
                                                            vm.CommitFilterResultText.Contains("命中", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-query-graph-note",
                                                            window.GetVisualDescendants().OfType<TextBlock>()
                                                                .Any(t => t.Text is string note && note.Contains("图已简化", StringComparison.Ordinal) && t.IsEffectivelyVisible) ? "true" : "false",
                                                            "true");
                                                        Check("render-query-history-row",
                                                            window.GetVisualDescendants().OfType<Button>()
                                                                .Any(b => b.Content is string historyText && historyText == "pickaxe=render" && b.IsVisible) ? "true" : "false",
                                                            "true");
                                                        // 面板在提交区下方，820 高会被截掉；截图时临时加高窗口，拍完还原。
                                                        var shotHeight = window.Height;
                                                        window.Height = 1180;
                                                        window.UpdateLayout();
                                                        Check("shot-commit-search",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-commit-search.png")) ? "true" : "false", "true");
                                                        window.Height = shotHeight;
                                                        window.UpdateLayout();
                                                        vm.ClearCommitFilterCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-query-cleared", vm.IsCommitFilterApplied ? "true" : "false", "false");
                                                        Check("render-query-cleared-rows", vm.RepositoryCommits.Count > 0 ? "true" : "false", "true");

                                                        // ===== COMMIT-05 / 08 / 09 渲染：提交区控件、hook 浮层、撤销确认浮层 =====
                                                        Check("render-commit-allow-empty",
                                                            window.GetVisualDescendants().OfType<CheckBox>()
                                                                .Any(c => c.Content is string boxText && boxText == "允许空提交" && c.IsEffectivelyVisible) ? "true" : "false",
                                                            "true");
                                                        var commitEntry = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string commitText && commitText == "提交" && b.IsVisible);
                                                        Check("render-commit-hook-entry",
                                                            commitEntry?.Command is null ? "false" : "true", "true");
                                                        Check("render-commit-undo-entry",
                                                            window.GetVisualDescendants().OfType<Button>()
                                                                .Any(b => b.Content is string undoText && undoText == "撤销这次提交" && b.IsVisible) ? "true" : "false",
                                                            "true");
                                                        Check("render-commit-preflight",
                                                            window.GetVisualDescendants().OfType<TextBlock>()
                                                                .Any(t => t.Text is string preflightText && preflightText.Contains("已暂存", StringComparison.Ordinal) && t.IsEffectivelyVisible) ? "true" : "false",
                                                            "true");

                                                        vm.CommitHookSummary = "pre-commit（提交前检查）没通过（退出码 1），提交被拦下；暂存区和提交信息都还在。最后输出：boom-from-hook";
                                                        vm.CommitHookOutput = "▶ pre-commit（提交前检查）（pre-commit）\npre-commit-ok\nboom-from-hook\n— commit-msg（提交信息校验）：仓库里没有这个 hook，跳过";
                                                        vm.CommitHookLogPath = Path.Combine(Path.GetTempPath(), "gitdesk-hook-selftest.log");
                                                        vm.IsCommitHookOpen = true;
                                                        window.UpdateLayout();
                                                        Check("render-hook-open", vm.IsCommitHookOpen ? "true" : "false", "true");
                                                        Check("render-hook-output",
                                                            window.GetVisualDescendants().OfType<SelectableTextBlock>()
                                                                .Any(t => t.Text is string outputText && outputText.Contains("boom-from-hook", StringComparison.Ordinal) && t.IsEffectivelyVisible) ? "true" : "false",
                                                            "true");
                                                        Check("render-hook-copy",
                                                            window.GetVisualDescendants().OfType<Button>()
                                                                .Any(b => b.Content is string copyText && copyText == "复制日志" && b.IsVisible) ? "true" : "false",
                                                            "true");
                                                        Check("shot-commit-hook",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-commit-hook.png")) ? "true" : "false", "true");
                                                        vm.CloseCommitHookCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-hook-closed", vm.IsCommitHookOpen ? "true" : "false", "false");
                                                        vm.CommitHookOutput = string.Empty;
                                                        vm.CommitHookSummary = string.Empty;
                                                        vm.CommitHookLogPath = string.Empty;

                                                        vm.RequestUndoCommitCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-undo-open", vm.IsUndoCommitConfirmOpen ? "true" : "false", "true");
                                                        Check("render-undo-hint",
                                                            vm.UndoCommitHint.Contains("等效命令", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        Check("render-undo-button",
                                                            window.GetVisualDescendants().OfType<Button>()
                                                                .Any(b => (b.Content is string undoLabel && undoLabel == "撤销提交" && b.IsEffectivelyVisible)) ? "true" : "false",
                                                            "true");
                                                        Check("shot-undo-commit",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-undo-commit.png")) ? "true" : "false", "true");
                                                        vm.CancelUndoCommitCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-undo-closed", vm.IsUndoCommitConfirmOpen ? "true" : "false", "false");

                                                        // ===== BRANCH-05 / 08 渲染：变基/重置入口、面板、预演、硬重置二次确认 =====
                                                        // 变基要求工作区干净：前面的合并/冲突演练会留下零散改动，这里先收干净再预演。
                                                        RunGit(root, "add", "-A");
                                                        RunGit(root, "commit", "-m", "render m4 clean", "--allow-empty");
                                                        var rebaseEntry = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string rebaseText && rebaseText == "变基/重置" && b.IsVisible);
                                                        Check("render-rebase-entry", rebaseEntry?.Command is null ? "false" : "true", "true");
                                                        var renderHeadBefore = RunGitOutput(root, "rev-parse", "--short", "HEAD").Trim();
                                                        vm.ToggleRebasePanelCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-rebase-panel", vm.IsRebasePanelOpen ? "true" : "false", "true");
                                                        Check("render-rebase-targets", vm.RebaseTargetOptions.Count > 0 ? "true" : "false", "true");
                                                        Check("render-rebase-target-box",
                                                            window.GetVisualDescendants().OfType<ComboBox>()
                                                                .Any(c => c.Name == "RebaseTargetBox" && c.IsEffectivelyVisible) ? "true" : "false", "true");
                                                        vm.RebaseTarget = "HEAD~1";
                                                        vm.PreviewRebaseCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-rebase-preview",
                                                            vm.RebaseHint.Contains("重放", StringComparison.Ordinal)
                                                            || vm.RebaseHint.Contains("已经", StringComparison.Ordinal) ? "true" : vm.RebaseHint, "true");
                                                        Check("shot-rebase-panel",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-rebase-panel.png")) ? "true" : "false", "true");

                                                        // 硬重置必须先弹确认：标题点名目标、提示里要说清备份点与不可恢复。
                                                        vm.SelectedResetMode = "Hard：工作区和暂存区都覆盖";
                                                        vm.RequestResetCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-reset-confirm", vm.IsResetConfirmOpen ? "true" : "false", "true");
                                                        Check("render-reset-confirm-title",
                                                            vm.ResetConfirmTitle.Contains("硬重置", StringComparison.Ordinal) ? "true" : vm.ResetConfirmTitle, "true");
                                                        Check("render-reset-confirm-hint",
                                                            vm.ResetConfirmHint.Contains("备份点", StringComparison.Ordinal) ? "true" : vm.ResetConfirmHint, "true");
                                                        Check("shot-reset-confirm",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-reset-confirm.png")) ? "true" : "false", "true");
                                                        vm.CancelResetCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-reset-cancel", vm.IsResetConfirmOpen ? "true" : "false", "false");
                                                        Check("render-reset-untouched",
                                                            RunGitOutput(root, "rev-parse", "--short", "HEAD").Trim(), renderHeadBefore);
                                                        vm.CloseRebasePanelCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-rebase-closed", vm.IsRebasePanelOpen ? "true" : "false", "false");

                                                        // ===== MAINT-01 渲染：诊断包入口、五项勾选、导出压缩包、脱敏说明 =====
                                                        var diagEntry = window.GetVisualDescendants().OfType<Button>()
                                                            .FirstOrDefault(b => b.Content is string diagText && diagText == "诊断包" && b.IsVisible);
                                                        Check("render-diag-entry", diagEntry?.Command is null ? "false" : "true", "true");
                                                        vm.ToggleDiagnosticsPanelCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-diag-open", vm.IsDiagnosticsOpen ? "true" : "false", "true");
                                                        Check("render-diag-items", string.Join(",", vm.DiagnosticsItems.Select(item => item.Section.Key)), "version,git,repository,recent,log");
                                                        Check("render-diag-list-visible",
                                                            window.GetVisualDescendants().OfType<ItemsControl>()
                                                                .Any(control => control.Name == "DiagnosticsItemsList" && control.IsEffectivelyVisible) ? "true" : "false", "true");
                                                        Check("render-diag-hint", vm.DiagnosticsHint.Contains("共 5 项", StringComparison.Ordinal) ? "true" : vm.DiagnosticsHint, "true");
                                                        Check("render-diag-repo-has-branch",
                                                            vm.DiagnosticsItems.First(item => item.Section.Key == "repository").Section.Content.Contains("当前分支", StringComparison.Ordinal) ? "true" : "false", "true");
                                                        vm.DiagnosticsItems.First(item => item.Section.Key == "log").IsIncluded = false;
                                                        Check("render-diag-uncheck", vm.DiagnosticsItems.Count(item => item.IsIncluded).ToString(), "4");
                                                        Check("shot-diagnostics",
                                                            SaveWindowShot(window, Path.Combine(shotDir, "repo-diagnostics.png")) ? "true" : "false", "true");
                                                        vm.DiagnosticsItems.First(item => item.Section.Key == "log").IsIncluded = false;
                                                        vm.ExportDiagnosticsPackageCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-diag-export", vm.HasDiagnosticsResult ? "true" : "false", "true");
                                                        Check("render-diag-export-text",
                                                            vm.DiagnosticsResultText.Contains("已导出 4 项", StringComparison.Ordinal) ? "true" : vm.DiagnosticsResultText, "true");
                                                        vm.SelectAllDiagnosticsCommand.Execute(null);
                                                        Check("render-diag-select-all", vm.DiagnosticsItems.Count(item => item.IsIncluded).ToString(), "5");
                                                        vm.CloseDiagnosticsPanelCommand.Execute(null);
                                                        window.UpdateLayout();
                                                        Check("render-diag-closed", vm.IsDiagnosticsOpen ? "true" : "false", "false");

                                                        DeleteDirectoryBestEffort(renderBroken);
                                                        DeleteDirectoryBestEffort(renderOther);
                                                        RunGit(root, "remote", "remove", "origin");
                                                        DeleteDirectoryBestEffort(renderRemoteRoot);
                                                        // 自检不该把临时仓库留在真实“最近打开”清单里。
                                                        vm.ForgetRecent(root);
                                                        vm.ForgetRecent(renderOther);
                                                        vm.ForgetRecent(renderRemoteRoot);
                                                        window.Close();
                                                    }, TimeSpan.FromMilliseconds(400));
                                                }, TimeSpan.FromMilliseconds(400));
                                            }, TimeSpan.FromMilliseconds(400));
                                        }, TimeSpan.FromMilliseconds(400));
                                    }, TimeSpan.FromMilliseconds(700));
                                }, TimeSpan.FromMilliseconds(600));
                            }, TimeSpan.FromMilliseconds(600));
                            }, TimeSpan.FromMilliseconds(400));
                            }, TimeSpan.FromMilliseconds(400));
                        }
                        catch (Exception ex)
                        {
                            Fail("render-commit", ex);
                            window.Close();
                        }
                    }, TimeSpan.FromMilliseconds(600));
                }
                catch (Exception ex)
                {
                    Fail("render-open", ex);
                    window.Close();
                }
            }, TimeSpan.FromMilliseconds(400));
        };

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(Array.Empty<string>());
        App.WindowReady = null;

        Console.WriteLine($"RESULT {(failures.Count == 0 ? "OK" : "FAIL")} failures={failures.Count}");
        foreach (var failure in failures)
        {
            Console.WriteLine($"FAILED {failure}");
        }

        Environment.ExitCode = failures.Count == 0 ? 0 : 1;
        DeleteDirectoryBestEffort(root);
    }

    /// <summary>把当前窗口离屏渲染成 PNG，作为真实界面证据（不依赖系统截图与桌面控制）。</summary>
    private static bool SaveWindowShot(Window window, string path)
    {
        try
        {
            var width = (int)Math.Round(window.Bounds.Width);
            var height = (int)Math.Round(window.Bounds.Height);
            if (width <= 0 || height <= 0)
            {
                return false;
            }

            var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            bitmap.Render(window);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            bitmap.Save(path);
            Console.WriteLine($"SHOT {path}");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SHOT-FAILED {path} {ex.Message}");
            return false;
        }
    }

    /// <summary>删临时仓库：git 会在 .git 里留只读对象，先清只读属性再删，失败不影响结论。</summary>
    private static string FirstLabel(IEnumerable<RepositoryFileViewModel> files, string path)
    {
        foreach (var file in files)
        {
            if (file.Path.EndsWith(path, StringComparison.OrdinalIgnoreCase))
            {
                return file.Label;
            }
        }

        return "—";
    }

    private static string FirstLabel(IEnumerable<GitFileStatus> files, string path)
    {
        foreach (var file in files)
        {
            if (file.Path.EndsWith(path, StringComparison.OrdinalIgnoreCase))
            {
                return file.Label;
            }
        }

        return "—";
    }

    private static void DeleteDirectoryBestEffort(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                catch (IOException)
                {
                    // 个别文件被占用，跳过。
                }
            }

            Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"CHECK cleanup-warning path={path} message={ex.Message}");
        }
    }

    private static void RunGit(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 git 进程。");
        process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} 失败：{error.Trim()}");
        }
    }

    /// <summary>跑一段会抛的动作，把异常文案取出来给断言用。</summary>
    private static string CatchMessage(Action action)
    {
        try
        {
            action();
            return "(没有抛异常)";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static string RunGitOutput(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 git 进程。");
        var output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return output.Replace("\r\n", "\n");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 30000)
    {
        var start = Environment.TickCount64;
        while (!condition() && Environment.TickCount64 - start < timeoutMs)
        {
            await Task.Delay(200);
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
