using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MingXin.GitDesk.Desktop.Models;
using MingXin.GitDesk.Desktop.Services;

namespace MingXin.GitDesk.Desktop.ViewModels;

public sealed partial class WorkspaceItemViewModel : ObservableObject
{
    public WorkspaceItemViewModel(WorkspaceDto dto)
    {
        Id = dto.Id;
        Name = dto.Name;
        RawDescription = dto.Description;
        Description = string.IsNullOrWhiteSpace(dto.Description) ? "未填写描述" : dto.Description;
        IsActive = dto.IsActive;
        StatusText = dto.IsActive ? "启用" : "已禁用";
        var updated = dto.LastModificationTime ?? dto.CreationTime;
        UpdatedText = updated.ToLocalTime().ToString("MM-dd HH:mm");
        ResourceCount = dto.ResourceCount;
        _resourceCountText = ResourceCountText;
    }

    public Guid Id { get; }
    public string Name { get; }
    public string? RawDescription { get; }
    public string Description { get; }
    public bool IsActive { get; }
    public string StatusText { get; }
    public string UpdatedText { get; }
    public int? ResourceCount { get; private set; }
    [ObservableProperty] private string _resourceCountText = "—";

    public void UpdateResourceCount(int count)
    {
        ResourceCount = count;
        ResourceCountText = count.ToString();
    }
}

public sealed partial class ResourceItemViewModel : ObservableObject
{
    public ResourceItemViewModel(WorkspaceResourceDto dto)
    {
        Id = dto.Id;
        WorkspaceId = dto.WorkspaceId;
        Type = dto.Type;
        Name = dto.Name;
        Endpoint = dto.Endpoint;
        Tags = dto.Tags;
        RawMetadataJson = dto.MetadataJson ?? string.Empty;
        TagsInputText = string.Join(", ", dto.Tags);
        IsEnabled = dto.IsEnabled;
        StatusText = dto.IsEnabled ? "启用" : "已禁用";
        TypeName = dto.Type switch
        {
            1 => "Git 仓库",
            2 => "数据库",
            3 => "SSH 主机",
            4 => "Docker 端点",
            _ => "资源"
        };
        TypeShort = dto.Type switch
        {
            1 => "git",
            2 => "db",
            3 => "ssh",
            4 => "docker",
            _ => "res"
        };
        MetadataDisplay = FormatMetadata(dto.MetadataJson);
        TagsText = dto.Tags.Count == 0 ? "无标签" : string.Join(" · ", dto.Tags);
    }

    public Guid Id { get; }
    public Guid WorkspaceId { get; }
    public int Type { get; }
    public string Name { get; }
    public string Endpoint { get; }
    public List<string> Tags { get; }
    public string RawMetadataJson { get; }
    public string TagsInputText { get; }
    public bool IsEnabled { get; }
    public string StatusText { get; }
    public string TypeName { get; }
    public string TypeShort { get; }
    public string MetadataDisplay { get; }
    public string TagsText { get; }
    [ObservableProperty] private bool _isSelected;

    private static string FormatMetadata(string? metadataJson)
    {
        if (string.IsNullOrWhiteSpace(metadataJson))
        {
            return "无元数据";
        }

        try
        {
            using var document = JsonDocument.Parse(metadataJson);
            return JsonSerializer.Serialize(
                document.RootElement,
                new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException)
        {
            return metadataJson;
        }
    }
}

public partial class MainWindowViewModel : ObservableObject
{
    private readonly GitDeskApiClient _apiClient;
    private readonly DesktopOptions _options;
    private readonly LocalGitService _gitService = new();
    private readonly GitDeskLogger _logger = new();

    /// <summary>远端凭据：优先 Windows 凭据管理器，拿不到就降级 DPAPI 加密文件；口令只在内存与凭据库之间走。</summary>
    private readonly GitDeskCredentialStore _credentialStore = new();

    /// <summary>同一凭据连续失败计数；到 3 次停止自动重试，避免企业环境把账号刷锁。</summary>
    private readonly GitDeskCredentialGuard _credentialGuard = new();
    private readonly RecentRepositoryStore _recentStore;
    private readonly List<WorkspaceItemViewModel> _allWorkspaces = [];

    /// <summary>等重新定位的旧记录；下次打开成功后用它替换，不再新增一条。</summary>
    private string _pendingRelinkPath = string.Empty;

    /// <summary>最近清单状态补全的代号：清单重建一次就加一，旧的后台结果直接丢掉。</summary>
    private int _recentStatusToken;

    /// <summary>上一次打开诊断的结果，决定异常条、修复命令、诊断入口各自显不显示。</summary>
    private LocalGitService.GitOpenDiagnosis? _lastDiagnosis;

    /// <summary>体检过了但真读的时候还是炸了（典型是对象库缺东西）：这时也要给诊断入口，不能只留一句错误。</summary>
    private bool _openReadFailed;
    private const int ResourcePageSize = 20;
    private const int WorkspacePageSize = 30;
    private CancellationTokenSource? _detailCts;
    private int _resourceSkip;
    private int _workspaceSkip;
    private int _workspaceLoadSeq;
    private bool _isApplyingFilter;
    private Guid? _editingWorkspaceId;
    private Guid? _editingResourceId;
    private Guid? _deleteWorkspaceId;
    private Guid? _deleteResourceId;
    private bool _deleteIsWorkspace;
    private Guid? _pendingDetailStatusId;
    private string? _pendingDetailStatusMessage;

    public MainWindowViewModel(GitDeskApiClient apiClient, DesktopOptions options, RecentRepositoryStore? recentStore = null, CommitSearchHistoryStore? commitHistoryStore = null)
    {
        _apiClient = apiClient;
        _options = options;
        _recentStore = recentStore ?? new RecentRepositoryStore();
        _commitSearchHistory = commitHistoryStore ?? new CommitSearchHistoryStore();

        LoginUserName = options.UserName ?? "admin";
        LoginPassword = options.Password ?? string.Empty;
        LoginTenantId = options.TenantId ?? string.Empty;
        ApiBaseText = apiClient.BaseUri.ToString().TrimEnd('/');
        LoginServerText = ApiBaseText;
        ConnectionText = apiClient.HasToken ? "已连接" : "未登录";
        StatusMessage = "团队工作区与资源管理";
        UpdateTenantBadge();
        ApplyRecent(_recentStore.Load());
    }

    [ObservableProperty] private bool _isDiagnosticsOpen;
    [ObservableProperty] private string _diagnosticsHint = "把版本、Git 版本与路径、仓库状态摘要、最近操作、脱敏日志打成一个压缩包，方便贴给同事排查。";
    [ObservableProperty] private string _diagnosticsResultText = string.Empty;
    [ObservableProperty] private bool _hasDiagnosticsResult;
    public ObservableCollection<DiagnosticItemViewModel> DiagnosticsItems { get; } = [];

    [RelayCommand]
    private void ToggleDiagnosticsPanel()
    {
        IsDiagnosticsOpen = !IsDiagnosticsOpen;
        if (!IsDiagnosticsOpen)
        {
            return;
        }

        RefreshDiagnostics();
    }

    [RelayCommand]
    private void CloseDiagnosticsPanel()
    {
        IsDiagnosticsOpen = false;
        HasDiagnosticsResult = false;
        DiagnosticsResultText = string.Empty;
    }

    [RelayCommand]
    private void SelectAllDiagnostics()
    {
        foreach (var item in DiagnosticsItems)
        {
            item.IsIncluded = true;
        }
    }

    [RelayCommand]
    private void ExportDiagnosticsPackage()
    {
        try
        {
            var picked = DiagnosticsItems.Where(item => item.IsIncluded).ToList();
            if (picked.Count == 0)
            {
                HasDiagnosticsResult = true;
                DiagnosticsResultText = "至少要勾一项，否则导出的包是空的。";
                return;
            }

            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GitDesk",
                "diagnostics");
            var fileName = $"GitDesk-诊断包-{DateTime.Now:yyyyMMdd-HHmmss}.zip";
            var zipPath = Path.Combine(directory, fileName);
            DiagnosticPackage.Export(zipPath, picked.Select(item => item.Section));

            _logger.Info($"导出诊断包（{picked.Count} 项）：{zipPath}");
            HasDiagnosticsResult = true;
            DiagnosticsResultText = $"已导出 {picked.Count} 项到 {zipPath}";
            StatusMessage = $"已导出诊断包（{picked.Count} 项）";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.Error($"导出诊断包失败：{ex.Message}");
            HasDiagnosticsResult = true;
            DiagnosticsResultText = $"导出失败：{ex.Message}";
        }
    }

    /// <summary>重新采集五段内容；勾选状态按 key 保留，避免刷新后把用户的选择清掉。</summary>
    private void RefreshDiagnostics()
    {
        var selected = DiagnosticsItems.Where(item => item.IsIncluded).Select(item => item.Section.Key).ToHashSet();
        IReadOnlyList<DiagnosticSection> sections;
        try
        {
            sections = _gitService.BuildDiagnosticSections(_repositoryRootPath, _logger);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            _logger.Error($"采集诊断信息失败：{ex.Message}");
            DiagnosticsHint = $"采集诊断信息失败：{ex.Message}";
            return;
        }

        DiagnosticsItems.Clear();
        foreach (var section in sections)
        {
            DiagnosticsItems.Add(new DiagnosticItemViewModel(section)
            {
                IsIncluded = selected.Count == 0 || selected.Contains(section.Key)
            });
        }

        DiagnosticsHint = _repositoryRootPath.Length == 0
            ? "还没打开仓库：包里只有版本、Git 与日志三段，仓库摘要会写“还没有打开仓库”。"
            : $"共 {sections.Count} 项，默认全带；导出前可以逐项取消。凭据、用户名和用户目录会自动脱敏。";
        HasDiagnosticsResult = false;
        DiagnosticsResultText = string.Empty;
    }

    public ObservableCollection<WorkspaceItemViewModel> Workspaces { get; } = [];
    public ObservableCollection<ResourceItemViewModel> GitResources { get; } = [];
    public ObservableCollection<ResourceItemViewModel> DatabaseResources { get; } = [];
    public ObservableCollection<ResourceItemViewModel> SshResources { get; } = [];
    public ObservableCollection<ResourceItemViewModel> DockerResources { get; } = [];

    /// <summary>排序下拉的显示项，与服务端排序白名单一一对应。</summary>
    public IReadOnlyList<string> WorkspaceSortOptions { get; } = ["名称", "创建时间", "最近修改"];
    public IReadOnlyList<string> ResourceSortOptions { get; } = ["名称", "创建时间", "最近修改"];

    private static readonly string[] WorkspaceSortKeys = ["name", "creationTime", "lastModificationTime"];
    private static readonly string[] ResourceSortKeys = ["name", "creationTime", "lastModificationTime"];

    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private int _workspaceTotalCount;
    [ObservableProperty] private string _workspacePageText = string.Empty;
    [ObservableProperty] private bool _canPrevWorkspacePage;
    [ObservableProperty] private bool _canNextWorkspacePage;
    [ObservableProperty] private string _workspaceSummaryText = "正在加载工作区";
    [ObservableProperty] private bool _hasWorkspaces;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _isNoSearchResult;
    [ObservableProperty] private string _emptyStateHint = "先在服务端创建工作区，或确认当前账号能看到对应租户。";
    [ObservableProperty] private string _resourceTagFilter = string.Empty;
    [ObservableProperty] private string _resourceKeyword = string.Empty;
    [ObservableProperty] private string _resourceEmptyTitle = "这个工作区还没有资源";
    [ObservableProperty] private string _resourceEmptyHint = "添加 Git 仓库、数据库、SSH 主机或 Docker 端点，团队即可在同一处查看连接信息。";
    [ObservableProperty] private int _resourceTotalCount;
    [ObservableProperty] private string _resourcePageText = string.Empty;
    [ObservableProperty] private bool _canPrevResourcePage;
    [ObservableProperty] private bool _canNextResourcePage;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private int _workspaceSortIndex;
    [ObservableProperty] private bool _workspaceSortDescending;
    [ObservableProperty] private string _workspaceSortDirectionText = "↑ 升序";
    [ObservableProperty] private int _resourceSortIndex;
    [ObservableProperty] private bool _resourceSortDescending;
    [ObservableProperty] private string _resourceSortDirectionText = "↑ 升序";
    [ObservableProperty] private string _repositoryPath = string.Empty;
    [ObservableProperty] private bool _hasRepository;
    [ObservableProperty] private bool _hasRepositoryError;
    [ObservableProperty] private string _repositoryError = string.Empty;
    [ObservableProperty] private string _repositoryBranchText = string.Empty;
    [ObservableProperty] private string _repositoryStateText = string.Empty;
    [ObservableProperty] private string _repositorySummaryText = string.Empty;
    [ObservableProperty] private string _repositoryRootText = string.Empty;
    [ObservableProperty] private string _repositoryFilesText = string.Empty;
    [ObservableProperty] private bool _hasRepositoryFiles;
    [ObservableProperty] private string _commitMessage = string.Empty;
    [ObservableProperty] private bool _hasCommitMessageStat;
    [ObservableProperty] private string _commitMessageStatText = string.Empty;
    [ObservableProperty] private int _repositoryStagedCount;
    [ObservableProperty] private string _repositoryStagedText = string.Empty;

    /// <summary>
    /// COMMIT-05 提交前校验浮层：hook 输出一行一行往里追加，失败就停在这里等用户重试；
    /// COMMIT-08 提交前检查：冲突 / 合并中 / 已推送 / 只提交已暂存内容的提示；允许空提交单独一个勾选。
    /// </summary>
    [ObservableProperty] private bool _allowEmptyCommit;
    [ObservableProperty] private string _commitPreflightText = string.Empty;
    [ObservableProperty] private bool _commitPreflightHasConflict;
    [ObservableProperty] private bool _isCommitHookOpen;
    [ObservableProperty] private bool _isCommitHookRunning;
    [ObservableProperty] private string _commitHookTitle = "提交前校验";
    [ObservableProperty] private string _commitHookSummary = string.Empty;
    [ObservableProperty] private string _commitHookOutput = string.Empty;
    [ObservableProperty] private string _commitHookLogPath = string.Empty;
    [ObservableProperty] private int _commitHookTimeout = 300;
    private CancellationTokenSource? _commitHookCts;

    /// <summary>COMMIT-09 撤销这次提交：先只读判断是否已推送，再二次确认。</summary>
    [ObservableProperty] private bool _isUndoCommitConfirmOpen;
    [ObservableProperty] private string _undoCommitTitle = "撤销这次提交？";
    [ObservableProperty] private string _undoCommitHint = string.Empty;
    [ObservableProperty] private string _undoCommitActionLabel = "撤销提交";

    public bool HasCommitPreflight => CommitPreflightText.Length > 0;
    public bool HasCommitHookOutput => CommitHookOutput.Length > 0;
    public bool HasCommitHookLogPath => CommitHookLogPath.Length > 0;
    public bool CanCancelCommitHook => IsCommitHookRunning;

    partial void OnCommitPreflightTextChanged(string value) => OnPropertyChanged(nameof(HasCommitPreflight));

    partial void OnCommitHookOutputChanged(string value) => OnPropertyChanged(nameof(HasCommitHookOutput));

    partial void OnCommitHookLogPathChanged(string value) => OnPropertyChanged(nameof(HasCommitHookLogPath));

    partial void OnIsCommitHookRunningChanged(bool value) => OnPropertyChanged(nameof(CanCancelCommitHook));

    /// <summary>打开仓库的异常态：问题原文、可复制的修复命令、只读标记，以及损坏时的诊断浮层。</summary>
    [ObservableProperty] private string _repositoryOpenIssue = string.Empty;
    [ObservableProperty] private string _repositoryOpenIssuePath = string.Empty;
    [ObservableProperty] private string _repositoryFixCommand = string.Empty;
    [ObservableProperty] private bool _isRepositoryReadOnly;
    [ObservableProperty] private bool _isRepositoryDiagnosisOpen;
    [ObservableProperty] private string _repositoryDiagnosisTitle = string.Empty;
    [ObservableProperty] private string _repositoryDiagnosisText = string.Empty;

    public bool HasRepositoryOpenIssue => RepositoryOpenIssue.Length > 0;
    public bool HasRepositoryOpenIssuePath => RepositoryOpenIssuePath.Length > 0;
    public bool HasRepositoryFixCommand => RepositoryFixCommand.Length > 0;
    public bool CanInitHere => _lastDiagnosis?.Kind == LocalGitService.GitOpenFailure.NotRepository;
    public bool CanOpenDiagnosis => _openReadFailed || _lastDiagnosis?.Kind == LocalGitService.GitOpenFailure.Corrupt;

    partial void OnRepositoryOpenIssueChanged(string value)
    {
        OnPropertyChanged(nameof(HasRepositoryOpenIssue));
        OnPropertyChanged(nameof(CanOpenDiagnosis));
    }

    partial void OnRepositoryOpenIssuePathChanged(string value) => OnPropertyChanged(nameof(HasRepositoryOpenIssuePath));

    partial void OnRepositoryFixCommandChanged(string value) => OnPropertyChanged(nameof(HasRepositoryFixCommand));

    /// <summary>诊断结果换了，两个入口的显隐要跟着换；它不是 observable 字段，只能手工通知。</summary>
    private void NotifyDiagnosisChanged()
    {
        OnPropertyChanged(nameof(CanInitHere));
        OnPropertyChanged(nameof(CanOpenDiagnosis));
    }

    /// <summary>从零开始：新建本地仓库 / 克隆远端 / 最近打开，入口都在仓库输入框下方。</summary>
    public ObservableCollection<RecentRepositoryViewModel> RecentRepositories { get; } = [];
    [ObservableProperty] private bool _hasRecentRepositories;
    [ObservableProperty] private bool _isCreatePanelOpen;
    [ObservableProperty] private string _createRepositoryParent = string.Empty;
    [ObservableProperty] private string _createRepositoryName = "new-repo";
    [ObservableProperty] private string _cloneUrl = string.Empty;
    [ObservableProperty] private string _cloneParent = string.Empty;
    [ObservableProperty] private string _cloneFolderName = string.Empty;
    [ObservableProperty] private string _createStatusText = string.Empty;
    [ObservableProperty] private bool _isCreatingRepository;

    /// <summary>改写最后一条提交：确认框 + 按钮文案随“是否填了新信息”变化。</summary>
    [ObservableProperty] private bool _canAmend;
    [ObservableProperty] private bool _isAmendConfirmOpen;
    [ObservableProperty] private string _amendConfirmTitle = string.Empty;
    [ObservableProperty] private string _amendConfirmHint = string.Empty;
    [ObservableProperty] private string _amendLabel = "并入最后一次提交";
    [ObservableProperty] private bool _isCommitting;

    /// <summary>改写中间提交的信息：目标提交、预填信息、浮层与进行中状态。</summary>
    [ObservableProperty] private bool _isRewordOpen;
    [ObservableProperty] private string _rewordTargetHash = string.Empty;
    [ObservableProperty] private string _rewordTargetText = string.Empty;
    [ObservableProperty] private string _rewordMessage = string.Empty;
    [ObservableProperty] private string _rewordHint = string.Empty;
    [ObservableProperty] private string _rewordStatText = string.Empty;
    [ObservableProperty] private bool _canConfirmReword;
    [ObservableProperty] private bool _isRewording;

    /// <summary>合并冲突：现场是否保留、冲突文件行、三方预览与放弃合并的确认框。</summary>
    public ObservableCollection<ConflictFileViewModel> MergeConflicts { get; } = [];
    [ObservableProperty] private bool _hasMergeConflict;
    [ObservableProperty] private string _mergeConflictText = string.Empty;
    [ObservableProperty] private string _mergeTargetText = string.Empty;
    [ObservableProperty] private bool _canCompleteMerge;
    [ObservableProperty] private bool _keepPullConflict;
    [ObservableProperty] private bool _isMergeBusy;
    [ObservableProperty] private bool _isAbortMergeConfirmOpen;
    [ObservableProperty] private bool _isConflictPreviewOpen;
    [ObservableProperty] private string _conflictPreviewTitle = string.Empty;
    [ObservableProperty] private string _conflictPreviewNote = string.Empty;
    [ObservableProperty] private string _conflictOursText = string.Empty;
    [ObservableProperty] private string _conflictBaseText = string.Empty;
    [ObservableProperty] private string _conflictTheirsText = string.Empty;
    [ObservableProperty] private bool _hasConflictBase;
    [ObservableProperty] private string _conflictEditText = string.Empty;
    [ObservableProperty] private string _conflictEditStatText = string.Empty;
    [ObservableProperty] private bool _canSaveConflictEdit;
    [ObservableProperty] private string _conflictEditTargetPath = string.Empty;
    [ObservableProperty] private string _conflictBlockHint = string.Empty;
    [ObservableProperty] private bool _hasConflictBlocks;
    [ObservableProperty] private bool _hasConflictSaveBlocked;
    [ObservableProperty] private string _conflictSaveBlockedText = string.Empty;
    private string _conflictOursRaw = string.Empty;
    private string _conflictTheirsRaw = string.Empty;

    /// <summary>编辑器里认出来的冲突块（逐块选边用），每次正文变化重建。</summary>
    public ObservableCollection<ConflictBlockViewModel> ConflictBlocks { get; } = [];

    /// <summary>本地分支名（下拉用），只在工作区干净时才允许真正切换。</summary>
    public ObservableCollection<string> RepositoryBranches { get; } = [];
    [ObservableProperty] private string _selectedBranch = string.Empty;
    [ObservableProperty] private bool _hasBranchChoices;
    private bool _suppressBranchChange;

    /// <summary>分支面板：本地分支逐行给动作，当前分支只显示"当前"。</summary>
    public ObservableCollection<BranchRowViewModel> BranchRows { get; } = [];
    [ObservableProperty] private bool _isBranchPanelOpen;
    [ObservableProperty] private string _newBranchName = string.Empty;
    [ObservableProperty] private string _branchPanelHint = string.Empty;

    /// <summary>起点留空就从当前 HEAD 起；也可以填提交、标签或远程分支。</summary>
    [ObservableProperty] private string _branchStartPoint = string.Empty;

    /// <summary>起点候选：本地分支在前、远程跟踪分支（origin/main）在后；也允许手填提交或标签。</summary>
    public ObservableCollection<string> BranchStartPointOptions { get; } = [];

    /// <summary>建完是否直接切过去，默认切。</summary>
    [ObservableProperty] private bool _switchToNewBranch = true;

    /// <summary>从远程分支起时顺手把上游设上（--track）。</summary>
    [ObservableProperty] private bool _setUpstreamAfterCreate;

    /// <summary>名字的实时校验结果，空串表示能用。</summary>
    [ObservableProperty] private string _newBranchNameHint = string.Empty;

    /// <summary>切换分支后的子模块状态；仓库没有子模块时为空。</summary>
    [ObservableProperty] private string _submoduleStatusText = string.Empty;

    /// <summary>工作区不干净时怎么办：拒绝 / 带走 / 先暂存。</summary>
    public ObservableCollection<string> DirtyActionOptions { get; } =
        ["拒绝：先提交或撤销", "带上改动一起切", "先暂存，切完再恢复"];

    [ObservableProperty] private string _selectedDirtyAction = "拒绝：先提交或撤销";

    public ObservableCollection<string> MergeStrategyOptions { get; } =
        ["默认（能快进就快进）", "只允许快进", "强制生成合并提交", "压成一个提交"];

    [ObservableProperty] private string _selectedMergeStrategy = "默认（能快进就快进）";
    [ObservableProperty] private string _mergeMessage = string.Empty;
    [ObservableProperty] private string _mergeCandidateName = string.Empty;
    [ObservableProperty] private bool _isMergeConfirmOpen;
    [ObservableProperty] private string _mergePreviewText = string.Empty;

    /// <summary>本地配置里的远端清单；测试连接只读，不改仓库。</summary>
    public ObservableCollection<RemoteViewModel> RepositoryRemotes { get; } = [];
    [ObservableProperty] private bool _hasRemotes;
    [ObservableProperty] private string _repositoryRemotesText = string.Empty;

    /// <summary>推送：上游、领先/落后、确认框与进行中状态。</summary>
    private LocalGitService.GitPushStatus _pushStatus = new(string.Empty, string.Empty, string.Empty, string.Empty, 0, 0);
    [ObservableProperty] private string _pushStatusText = string.Empty;
    [ObservableProperty] private string _pushHintText = string.Empty;
    [ObservableProperty] private bool _canPush;
    [ObservableProperty] private bool _isPushing;
    [ObservableProperty] private bool _isPushConfirmOpen;
    [ObservableProperty] private string _pushConfirmTitle = string.Empty;
    [ObservableProperty] private string _pushConfirmHint = string.Empty;

    public string PushLabel => IsPushing ? "推送中…" : "推送";

    /// <summary>安全强制推送（--force-with-lease）：只在本地与远端分叉、且用户显式确认时才发。</summary>
    [ObservableProperty] private bool _canForcePush;
    [ObservableProperty] private bool _isForcePushConfirmOpen;
    [ObservableProperty] private string _forcePushConfirmTitle = string.Empty;
    [ObservableProperty] private string _forcePushConfirmHint = string.Empty;
    [ObservableProperty] private bool _isForcePushing;

    public string ForcePushLabel => IsForcePushing ? "强制推送中…" : "安全强制推送";

    [ObservableProperty] private bool _canPull;
    [ObservableProperty] private bool _isPulling;
    [ObservableProperty] private bool _isPullConfirmOpen;
    [ObservableProperty] private string _pullConfirmTitle = string.Empty;
    [ObservableProperty] private string _pullConfirmHint = string.Empty;

    public string PullLabel => IsPulling ? "拉取中…" : "拉取";
    [ObservableProperty] private bool _isDiscardConfirmOpen;
    [ObservableProperty] private string _discardTargetPath = string.Empty;
    private string DiscardTargetOriginalPath = string.Empty;
    private bool DiscardTargetIsRename;
    private bool DiscardTargetIsWorktreeRename;
    [ObservableProperty] private string _discardTargetCode = string.Empty;
    [ObservableProperty] private string _discardConfirmText = string.Empty;
    [ObservableProperty] private string _discardConfirmTitle = "撤销改动？";
    [ObservableProperty] private string _discardConfirmHint = "撤销后文件回到上次提交的内容，未提交的修改会丢失，无法恢复。";
    [ObservableProperty] private string _discardConfirmActionLabel = "撤销改动";
    [ObservableProperty] private bool _hasDiscardableFiles;
    [ObservableProperty] private bool _isDiscardAllConfirmOpen;
    [ObservableProperty] private string _discardAllConfirmText = string.Empty;
    [ObservableProperty] private string _discardAllFilesText = string.Empty;
    [ObservableProperty] private bool _isCommitDetailOpen;
    [ObservableProperty] private string _commitDetailTitle = string.Empty;
    [ObservableProperty] private string _commitDetailMeta = string.Empty;
    [ObservableProperty] private string _commitDetailDiffText = string.Empty;
    [ObservableProperty] private bool _hasCommitDetailDiff;
    [ObservableProperty] private bool _hasCommitDetailError;
    [ObservableProperty] private string _commitDetailError = string.Empty;
    [ObservableProperty] private string _commitDetailDiffSummary = string.Empty;
    [ObservableProperty] private bool _showOnlyDiffChanges;
    [ObservableProperty] private bool _hasCommitDetailLines;
    [ObservableProperty] private bool _canCollapseOrExpandHunks;
    [ObservableProperty] private bool _isFileHistoryOpen;
    [ObservableProperty] private string _fileHistoryTitle = string.Empty;
    [ObservableProperty] private string _fileHistoryHint = string.Empty;
    [ObservableProperty] private bool _hasFilePathHistory;
    private string _diffTargetPath = string.Empty;
    public ObservableCollection<GitCommitInfo> FileHistoryItems { get; } = [];

    /// <summary>逐行 blame 浮层：标题、说明、行集合、忙碌/取消、大文件确认、两个忽略开关。</summary>
    [ObservableProperty] private bool _isBlameOpen;
    [ObservableProperty] private string _blameTitle = string.Empty;
    [ObservableProperty] private string _blameNote = string.Empty;
    [ObservableProperty] private string _blameSummary = string.Empty;
    [ObservableProperty] private bool _isBlameBusy;
    [ObservableProperty] private bool _isBlameLargePrompt;
    [ObservableProperty] private string _blameLargePrompt = string.Empty;
    [ObservableProperty] private bool _ignoreBlameWhitespace;
    [ObservableProperty] private bool _ignoreBlameRevs;
    public ObservableCollection<BlameRowViewModel> BlameItems { get; } = [];
    public bool HasBlameRows => BlameItems.Count > 0;
    private CancellationTokenSource? _blameCts;
    private GitBlameResult? _pendingBlame;
    private IReadOnlyList<GitDiffLine> _allDiffLines = [];
    private readonly HashSet<int> _collapsedHunks = [];
    private readonly List<int> _collapsibleHunks = [];
    [ObservableProperty] private int _selectedCommitCount;
    [ObservableProperty] private bool _canCompareCommits;
    [ObservableProperty] private bool _hasCommitSelection;
    [ObservableProperty] private string _compareCommitsLabel = "勾两条提交对比";
    [ObservableProperty] private bool _compareFromMergeBase;
    [ObservableProperty] private string _compareModeHint = "两次快照直接比（A..B）";
    private readonly List<RepositoryCommitViewModel> _commitSelectionOrder = [];

    /// <summary>
    /// HIST-04 提交搜索：条件区一组输入 + 结果计数 + “图已简化”提示 + 忙碌/取消 + 最近 10 条历史。
    /// 过滤后列表只放命中结果，并明确告诉用户版本图已退化成线性列表。
    /// </summary>
    [ObservableProperty] private bool _isCommitFilterOpen;
    [ObservableProperty] private string _commitFilterMessage = string.Empty;
    [ObservableProperty] private string _commitFilterAuthor = string.Empty;
    [ObservableProperty] private string _commitFilterSince = string.Empty;
    [ObservableProperty] private string _commitFilterUntil = string.Empty;
    [ObservableProperty] private string _commitFilterPath = string.Empty;
    [ObservableProperty] private string _commitFilterContent = string.Empty;
    [ObservableProperty] private bool _commitFilterUseRegex;
    [ObservableProperty] private bool _commitFilterPickaxe = true;
    [ObservableProperty] private string _commitFilterResultText = string.Empty;
    [ObservableProperty] private string _commitFilterGraphNote = string.Empty;
    [ObservableProperty] private string _commitFilterError = string.Empty;
    [ObservableProperty] private bool _isCommitFilterBusy;
    [ObservableProperty] private bool _isCommitFilterApplied;
    public ObservableCollection<CommitSearchHistoryRowViewModel> CommitSearchHistory { get; } = [];
    private CancellationTokenSource? _commitFilterCts;
    private readonly CommitSearchHistoryStore _commitSearchHistory;
    private int _commitFilterRestoreCount = 5;

    public bool HasCommitFilterError => CommitFilterError.Length > 0;
    public bool HasCommitSearchHistory => CommitSearchHistory.Count > 0;
    public bool HasCommitFilterResult => CommitFilterResultText.Length > 0;
    public bool HasCommitFilterGraphNote => CommitFilterGraphNote.Length > 0;

    [ObservableProperty] private string _currentLineText = string.Empty;
    [ObservableProperty] private string _jumpLineInput = string.Empty;
    [ObservableProperty] private bool _hasCurrentLine;
    private int _currentLineNumber = -1;
    private HashSet<int>? _lineDragBaseline;

    [ObservableProperty] private int _unpairedReplaceCount;
    [ObservableProperty] private bool _hasUnpairedReplace;
    [ObservableProperty] private string _unpairedReplaceText = string.Empty;
    private readonly List<List<int>> _replaceGroups = [];

    /// <summary>定位到某一行后通知视图把它滚进视口（视图层没有滚动 API，只能由行容器 BringIntoView）。</summary>
    public event EventHandler<DiffRowViewModel>? DiffRowLocated;

    /// <summary>当前浮层展示的是这个文件的“工作区 diff”时才允许逐段暂存；其它来源（提交详情、已暂存、预览）为空。</summary>
    private string _stageableDiffPath = string.Empty;

    /// <summary>当前浮层展示的是“已暂存 diff”时才允许逐段取消暂存；其它来源为空。</summary>
    private string _unstageableDiffPath = string.Empty;

    [ObservableProperty] private int _selectedHunkCount;
    [ObservableProperty] private bool _canApplySelectedHunks;
    [ObservableProperty] private bool _hasStageableDiff;
    [ObservableProperty] private bool _hasUnstageableDiff;
    [ObservableProperty] private bool _hasSelectableHunks;
    [ObservableProperty] private bool _allHunksSelected;
    [ObservableProperty] private string _applySelectedLabel = "暂存选中";
    [ObservableProperty] private string _selectAllLabel = "全选";
    private string _diffBaseSummary = string.Empty;
    private string _repositoryRootPath = string.Empty;

    /// <summary>本地仓库当前工作区里的改动文件（最多 200 条），只读展示。</summary>
    public ObservableCollection<RepositoryFileViewModel> RepositoryFiles { get; } = [];

    /// <summary>最近提交行：自带打开详情的命令，避免模板里跨层取父级 DataContext。</summary>
    public sealed partial class RepositoryCommitViewModel : ObservableObject
    {
        private readonly Action<GitCommitInfo> _open;
        private readonly Action<RepositoryCommitViewModel> _selectionChanged;

        public RepositoryCommitViewModel(GitCommitInfo commit, Action<GitCommitInfo> open, Action<RepositoryCommitViewModel> selectionChanged,
            Action<RepositoryCommitViewModel>? reword = null)
        {
            Commit = commit;
            _open = open;
            _selectionChanged = selectionChanged;
            OpenDetailCommand = new RelayCommand(() => _open(commit));
            CanReword = reword is not null;
            RewordCommand = new RelayCommand(() => reword?.Invoke(this));
        }

        public GitCommitInfo Commit { get; }
        public string ShortHash => Commit.ShortHash;
        public string Subject => Commit.Subject;
        public string AuthorAndDate => Commit.AuthorAndDate;
        public IRelayCommand OpenDetailCommand { get; }

        /// <summary>改写这条提交的信息（只改信息，不动代码）。</summary>
        public bool CanReword { get; }
        public IRelayCommand RewordCommand { get; }

        /// <summary>提交行的勾选状态：勾两条做“提交间比较”。</summary>
        [ObservableProperty] private bool _isSelected;

        partial void OnIsSelectedChanged(bool value) => _selectionChanged(this);
    }

    /// <summary>提交详情里涉及的文件清单。</summary>
    public ObservableCollection<GitFileStatus> CommitDetailFiles { get; } = [];

    /// <summary>提交详情里每个文件的增删行数。</summary>
    public ObservableCollection<GitFileStat> CommitDetailStats { get; } = [];

    /// <summary>当前可见的 diff 行（受“只看改动”开关与 hunk 折叠影响）。</summary>
    public ObservableCollection<DiffRowViewModel> CommitDetailLines { get; } = [];

    /// <summary>本地仓库最近几次提交，只读展示，不参与服务端资源模型。</summary>
    public ObservableCollection<RepositoryCommitViewModel> RepositoryCommits { get; } = [];
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _errorDetail = string.Empty;
    [ObservableProperty] private bool _isForbidden;
    [ObservableProperty] private WorkspaceItemViewModel? _selectedWorkspace;
    [ObservableProperty] private WorkspaceItemViewModel? _detailWorkspace;
    [ObservableProperty] private string _breadcrumb = "团队工作区";

    [ObservableProperty] private bool _isDetailBusy;
    [ObservableProperty] private string _detailName = string.Empty;
    [ObservableProperty] private string _detailDescription = string.Empty;
    [ObservableProperty] private string _detailStatusText = string.Empty;
    [ObservableProperty] private string _detailUpdatedText = string.Empty;
    [ObservableProperty] private string _detailCountText = string.Empty;
    [ObservableProperty] private bool _hasResources;
    [ObservableProperty] private bool _showNoResources;
    [ObservableProperty] private bool _hasDetailError;
    [ObservableProperty] private string _detailErrorMessage = string.Empty;
    [ObservableProperty] private string _detailErrorDetail = string.Empty;
    [ObservableProperty] private ResourceItemViewModel? _selectedResource;
    [ObservableProperty] private bool _hasSelectedResource;

    public IReadOnlyList<string> ResourceTypeOptions { get; } =
        ["Git 仓库", "数据库", "SSH 主机", "Docker 端点"];

    [ObservableProperty] private bool _isWorkspaceEditorOpen;
    [ObservableProperty] private bool _isWorkspaceEditing;
    [ObservableProperty] private bool _isWorkspaceEditorSaving;
    [ObservableProperty] private string _workspaceEditorTitle = "新建工作区";
    [ObservableProperty] private string _workspaceEditorName = string.Empty;
    [ObservableProperty] private string _workspaceEditorDescription = string.Empty;
    [ObservableProperty] private bool _workspaceEditorIsActive = true;
    [ObservableProperty] private string _workspaceEditorError = string.Empty;

    [ObservableProperty] private bool _isResourceEditorOpen;
    [ObservableProperty] private bool _isResourceEditing;
    [ObservableProperty] private bool _isResourceEditorSaving;
    [ObservableProperty] private string _resourceEditorTitle = "添加资源";
    [ObservableProperty] private int _resourceEditorTypeIndex;
    [ObservableProperty] private string _resourceEditorName = string.Empty;
    [ObservableProperty] private string _resourceEditorEndpoint = string.Empty;
    [ObservableProperty] private string _resourceEditorTags = string.Empty;
    [ObservableProperty] private string _resourceEditorMetadataJson = string.Empty;
    [ObservableProperty] private bool _resourceEditorIsEnabled = true;
    [ObservableProperty] private string _resourceEditorError = string.Empty;

    [ObservableProperty] private bool _isDeleteConfirmOpen;
    [ObservableProperty] private bool _isDeleting;
    [ObservableProperty] private string _deleteConfirmTitle = string.Empty;
    [ObservableProperty] private string _deleteConfirmMessage = string.Empty;
    [ObservableProperty] private string _deleteConfirmError = string.Empty;

    [ObservableProperty] private bool _isLoginVisible;
    [ObservableProperty] private bool _isLoggingIn;
    [ObservableProperty] private string _loginUserName;
    [ObservableProperty] private string _loginPassword;
    [ObservableProperty] private string _loginTenantId = string.Empty;
    [ObservableProperty] private string _loginError = string.Empty;
    [ObservableProperty] private string _loginServerText = string.Empty;
    [ObservableProperty] private string _loginActionText = "登录";

    // ---------- M5 远端凭据 ----------

    [ObservableProperty] private bool _isCredentialOpen;
    [ObservableProperty] private string _credentialHost = string.Empty;
    [ObservableProperty] private string _credentialUserName = string.Empty;
    [ObservableProperty] private string _credentialSecret = string.Empty;
    [ObservableProperty] private bool _credentialIsToken = true;
    [ObservableProperty] private string _credentialBackendText = string.Empty;
    [ObservableProperty] private string _credentialHint = string.Empty;
    [ObservableProperty] private string _credentialResultText = string.Empty;
    [ObservableProperty] private bool _hasCredentialResult;
    [ObservableProperty] private bool _isCredentialError;

    /// <summary>开面板：默认带到当前仓库第一个远端的主机，并把已有凭据的用户名带出来（秘密值不回填）。</summary>
    [RelayCommand]
    private void OpenCredentialPanel()
    {
        var host = GitDeskCredentialStore.NormalizeHost(RepositoryRemotes.FirstOrDefault()?.Remote.FetchUrl);
        OpenCredentialFor(host);
    }

    private void OpenCredentialFor(string host)
    {
        CredentialHost = host;
        CredentialBackendText = "凭据存放：" + _credentialStore.BackendText;
        CredentialHint = "口令与令牌只进系统凭据库：不写 git 配置、不写日志、不出现在界面文本里。";
        CredentialResultText = string.Empty;
        HasCredentialResult = false;
        IsCredentialError = false;

        var saved = host.Length == 0 ? null : _credentialStore.Load(host);
        CredentialUserName = saved?.UserName ?? string.Empty;
        CredentialIsToken = saved?.IsToken ?? true;
        CredentialSecret = string.Empty;
        if (saved is not null)
        {
            CredentialResultText = $"这条主机已存过凭据：{saved.Display}。要换就覆盖保存。";
            HasCredentialResult = true;
            IsCredentialError = false;
        }

        IsCredentialOpen = true;
    }

    [RelayCommand]
    private void CloseCredentialPanel()
    {
        IsCredentialOpen = false;
        CredentialSecret = string.Empty;
    }

    [RelayCommand]
    private void SaveCredential()
    {
        var host = GitDeskCredentialStore.NormalizeHost(CredentialHost);
        if (host.Length == 0)
        {
            CredentialResultText = "先填一个主机，例如 github.com。";
            HasCredentialResult = true;
            IsCredentialError = true;
            return;
        }

        if (CredentialUserName.Trim().Length == 0 || CredentialSecret.Length == 0)
        {
            CredentialResultText = "用户名和令牌（或口令）都要填。";
            HasCredentialResult = true;
            IsCredentialError = true;
            return;
        }

        try
        {
            var credential = new GitDeskCredential(
                host,
                CredentialUserName.Trim(),
                CredentialIsToken ? GitDeskCredential.TokenKind : GitDeskCredential.PasswordKind,
                CredentialSecret);
            var backend = _credentialStore.Save(credential);
            _credentialGuard.Reset(host);
            CredentialSecret = string.Empty;
            CredentialHost = host;
            CredentialBackendText = "凭据存放：" + (backend == GitDeskCredentialBackend.WindowsCredentialManager
                ? "Windows 凭据管理器"
                : "本地加密文件（DPAPI）");
            CredentialResultText = $"已保存 {host} 的凭据（{credential.KindText}），失败计数已清零。";
            HasCredentialResult = true;
            IsCredentialError = false;
            _logger.Info($"credential-saved host={host} backend={backend} kind={credential.Kind}");
            StatusMessage = $"已保存 {host} 的凭据";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            CredentialResultText = "保存失败：" + GitDeskRedactor.Redact(ex.Message);
            HasCredentialResult = true;
            IsCredentialError = true;
            _logger.Error("credential-save-failed " + GitDeskRedactor.Redact(ex.Message));
        }
    }

    [RelayCommand]
    private void DeleteCredential()
    {
        var host = GitDeskCredentialStore.NormalizeHost(CredentialHost);
        if (host.Length == 0)
        {
            CredentialResultText = "先填一个主机。";
            HasCredentialResult = true;
            IsCredentialError = true;
            return;
        }

        var removed = _credentialStore.Delete(host);
        _credentialGuard.Reset(host);
        CredentialSecret = string.Empty;
        CredentialResultText = removed ? $"已删除 {host} 的凭据。" : $"{host} 本来就没有存过凭据。";
        HasCredentialResult = true;
        IsCredentialError = false;
        _logger.Info($"credential-deleted host={host} removed={removed}");
        StatusMessage = removed ? $"已删除 {host} 的凭据" : $"{host} 没有存过凭据";
    }

    [ObservableProperty] private int _themeModeIndex = 2;
    [ObservableProperty] private string _connectionText = "未登录";
    [ObservableProperty] private string _statusMessage = "团队工作区与资源管理";
    [ObservableProperty] private string _tenantBadge = "未登录";
    [ObservableProperty] private string _apiBaseText = string.Empty;

    private void UpdateTenantBadge()
    {
        if (!_apiClient.HasToken)
        {
            TenantBadge = "未登录";
            EmptyStateHint = "先在服务端创建工作区，或确认当前账号能看到对应租户。";
            return;
        }

        var tenant = _apiClient.TenantId;
        TenantBadge = string.IsNullOrWhiteSpace(tenant)
            ? "默认租户"
            : (tenant.Length <= 12 ? tenant : tenant[..12] + "…");

        EmptyStateHint = string.IsNullOrWhiteSpace(tenant)
            ? "当前是默认租户：先在服务端创建工作区，或切换到有数据的租户。"
            : $"当前是 {TenantBadge}。若看不到预期工作区，可切换租户，或确认该租户已创建工作区。";
    }

    public async Task InitializeAsync()
    {
        if (_apiClient.HasToken)
        {
            IsLoginVisible = false;
            await LoadWorkspacesAsync();
            return;
        }

        if (!string.IsNullOrWhiteSpace(_options.UserName) &&
            !string.IsNullOrWhiteSpace(_options.Password))
        {
            await LoginAsync();
            return;
        }

        IsLoginVisible = true;
        LoginError = "使用租户账号登录后查看团队工作区。";
    }

    partial void OnSearchTextChanged(string value)
    {
        // 关键字搜索已下推到服务端，输入框只收集关键字；按“搜索”或回车才发请求。
        RefreshState();
    }

    partial void OnWorkspaceSortIndexChanged(int value)
    {
        WorkspaceSortIndex = Math.Clamp(value, 0, WorkspaceSortKeys.Length - 1);
        ReloadWorkspacesForSort();
    }

    partial void OnWorkspaceSortDescendingChanged(bool value)
    {
        WorkspaceSortDirectionText = value ? "↓ 降序" : "↑ 升序";
        ReloadWorkspacesForSort();
    }

    partial void OnResourceSortIndexChanged(int value)
    {
        ResourceSortIndex = Math.Clamp(value, 0, ResourceSortKeys.Length - 1);
        ReloadDetailForSort();
    }

    partial void OnResourceSortDescendingChanged(bool value)
    {
        ResourceSortDirectionText = value ? "↓ 降序" : "↑ 升序";
        ReloadDetailForSort();
    }

    /// <summary>排序变了要回到第 1 页重新取；未登录时只记下选择，等登录后的首次加载使用。</summary>
    private void ReloadWorkspacesForSort()
    {
        if (IsLoginVisible)
        {
            return;
        }

        _workspaceSkip = 0;
        _ = LoadWorkspacesAsync();
    }

    private void ReloadDetailForSort()
    {
        if (DetailWorkspace is null || IsLoginVisible)
        {
            return;
        }

        _resourceSkip = 0;
        _ = LoadDetailAsync(DetailWorkspace, keepHeader: true);
    }

    private string BuildWorkspaceSorting() => BuildSorting(WorkspaceSortKeys, WorkspaceSortIndex, WorkspaceSortDescending);

    private string BuildResourceSorting() => BuildSorting(ResourceSortKeys, ResourceSortIndex, ResourceSortDescending);

    private static string BuildSorting(string[] keys, int index, bool descending)
    {
        var key = keys[Math.Clamp(index, 0, keys.Length - 1)];
        return descending ? $"-{key}" : key;
    }

    [RelayCommand]
    private void ToggleWorkspaceSortDirection()
    {
        WorkspaceSortDescending = !WorkspaceSortDescending;
    }

    [RelayCommand]
    private void ToggleResourceSortDirection()
    {
        ResourceSortDescending = !ResourceSortDescending;
    }

    [RelayCommand]
    private void OpenRepository() => LoadLocalRepository();

    [RelayCommand]
    private void RefreshRepository() => LoadLocalRepository();

    /// <summary>单个文件的暂存/取消暂存：只动索引，成功后立刻重读快照让计数与按钮同步。</summary>
    private void StageRepositoryFile(RepositoryFileViewModel item) => ApplyIndexChange(item, stage: true);

    private void UnstageRepositoryFile(RepositoryFileViewModel item) => ApplyIndexChange(item, stage: false);

    private void ApplyIndexChange(RepositoryFileViewModel item, bool stage)
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        var verb = stage ? "暂存" : "取消暂存";
        try
        {
            if (stage)
            {
                _gitService.StagePath(_repositoryRootPath, item.Path, item.File.OriginalPath);
            }
            else
            {
                _gitService.UnstagePath(_repositoryRootPath, item.Path, item.File.OriginalPath);
            }

            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? $"已{verb} {item.Path}"
                : $"{verb} {item.Path} 后刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"{verb}失败：{ex.Message}";
        }
    }

    /// <summary>全部暂存：git add -A，只动索引，随时可以全部取消暂存撤回。</summary>
    [RelayCommand]
    private void StageAllChanges() => ApplyBatchIndexChange(stage: true);

    /// <summary>全部取消暂存：git restore --staged .，不丢工作区内容。</summary>
    [RelayCommand]
    private void UnstageAllChanges() => ApplyBatchIndexChange(stage: false);

    private void ApplyBatchIndexChange(bool stage)
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        // 冲突文件不能被批量暂存/撤销“顺手”处理：那会把带冲突标记的内容标成已解决。
        if (HasMergeConflict)
        {
            StatusMessage = $"还有 {MergeConflicts.Count} 个冲突文件没解决，先在冲突面板里逐个处理。";
            return;
        }

        var verb = stage ? "全部暂存" : "全部取消暂存";
        try
        {
            if (stage)
            {
                _gitService.StageAll(_repositoryRootPath);
            }
            else
            {
                _gitService.UnstageAll(_repositoryRootPath);
            }

            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? $"{verb}完成，当前已暂存 {RepositoryStagedCount} 个文件"
                : $"{verb}完成，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"{verb}失败：{ex.Message}";
        }
    }

    /// <summary>点“撤销改动”：先弹确认框，不直接执行——这条路径不可恢复。</summary>
    private void RequestDiscard(RepositoryFileViewModel item)
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        DiscardTargetPath = item.Path;
        DiscardTargetOriginalPath = item.File.OriginalPath;
        DiscardTargetCode = item.Code;
        DiscardTargetIsRename = false;
        DiscardTargetIsWorktreeRename = false;
        DiscardConfirmText = $"将丢弃 {item.Path} 在工作区里的未提交改动（{item.Label}），此操作无法恢复。";
        DiscardConfirmTitle = "撤销改动？";
        DiscardConfirmHint = "撤销后文件回到上次提交的内容，未提交的修改会丢失，无法恢复。";
        DiscardConfirmActionLabel = "撤销改动";
        IsDiscardConfirmOpen = true;
    }

    /// <summary>点“还原旧名”：改名都会动工作区文件名，所以先弹确认框，不直接执行。</summary>
    private void RequestRestoreRename(RepositoryFileViewModel item)
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        if (!item.File.CanRestoreRename)
        {
            StatusMessage = "这一行现在不是改名，先刷新仓库。";
            return;
        }

        DiscardTargetPath = item.Path;
        DiscardTargetOriginalPath = item.File.OriginalPath;
        DiscardTargetCode = item.Code;
        DiscardTargetIsRename = !item.File.IsWorktreeRename;
        DiscardTargetIsWorktreeRename = item.File.IsWorktreeRename;
        if (item.File.IsWorktreeRename)
        {
            DiscardConfirmText = item.File.RenameSimilarity > 0
                ? $"将把 {item.Path} 改回 {item.File.OriginalPath}（内容也改过，旧新相似度 {item.File.RenameSimilarity}%；这次改名还没进索引，索引不会动）。"
                : $"将把 {item.Path} 改回 {item.File.OriginalPath}（这次改名还没进索引，索引不会动，文件内容也不动）。";
            DiscardConfirmHint = "只把文件名改回去，内容跟着文件走；还原后这一行会消失。";
        }
        else
        {
            DiscardConfirmText =
                $"将把 {item.Path} 改回 {item.File.OriginalPath}，并把索引里的改名一起撤掉（文件内容不动，仓库回到改名前的状态）。";
            DiscardConfirmHint = "只把文件名改回去并撤掉索引里的改名，文件内容不动；还原后这一行会消失。";
        }

        DiscardConfirmTitle = "还原旧名？";
        DiscardConfirmActionLabel = "还原旧名";
        IsDiscardConfirmOpen = true;
    }

    /// <summary>确认撤销：git restore -- &lt;path&gt; 丢弃工作区改动，成功后重读并关闭确认框。</summary>
    [RelayCommand]
    private void ConfirmDiscard()
    {
        if (!IsDiscardConfirmOpen || _repositoryRootPath.Length == 0 || DiscardTargetPath.Length == 0)
        {
            IsDiscardConfirmOpen = false;
            return;
        }

        var path = DiscardTargetPath;
        var isRename = DiscardTargetIsRename;
        var isWorktreeRename = DiscardTargetIsWorktreeRename;
        var originalPath = DiscardTargetOriginalPath;
        try
        {
            if (isWorktreeRename)
            {
                _gitService.RestoreWorktreeRename(_repositoryRootPath, path, originalPath);
            }
            else if (isRename)
            {
                _gitService.RestoreRename(_repositoryRootPath, path, originalPath);
            }
            else
            {
                _gitService.DiscardPath(_repositoryRootPath, path, originalPath);
            }

            IsDiscardConfirmOpen = false;
            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = isWorktreeRename
                ? (refreshed ? $"已把 {path} 改回 {originalPath}（这次改名还没进索引，索引没动）" : $"已还原 {originalPath}，但刷新仓库失败")
                : isRename
                    ? (refreshed ? $"已把 {path} 改回 {originalPath}" : $"已还原 {originalPath}，但刷新仓库失败")
                    : (refreshed ? $"已撤销 {path} 的工作区改动" : $"已撤销 {path}，但刷新仓库失败");
        }
        catch (Exception ex)
        {
            IsDiscardConfirmOpen = false;
            StatusMessage = isWorktreeRename || isRename ? $"还原旧名失败：{ex.Message}" : $"撤销失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void CancelDiscard()
    {
        IsDiscardConfirmOpen = false;
        StatusMessage = "已取消撤销，改动保留";
    }

    /// <summary>
    /// 点“全部撤销”：先把这次会受影响的文件逐条列进确认框，不直接执行。
    /// 批量破坏性操作，用户必须看到范围再决定。
    /// </summary>
    [RelayCommand]
    private void RequestDiscardAll()
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        if (HasMergeConflict)
        {
            StatusMessage = $"还有 {MergeConflicts.Count} 个冲突文件没解决，先在冲突面板里逐个处理。";
            return;
        }

        var targets = RepositoryFiles.Where(file => file.ShowDiscard).ToList();
        if (targets.Count == 0)
        {
            StatusMessage = "没有可撤销的工作区改动。";
            return;
        }

        DiscardAllConfirmText =
            $"将丢弃这 {targets.Count} 个文件在工作区里的未提交改动，此操作无法恢复。";
        DiscardAllFilesText = BuildFileListText(targets.Select(file => file.Path).ToList());
        IsDiscardAllConfirmOpen = true;
    }

    /// <summary>确认全部撤销：git restore . 把工作区退回索引内容，已暂存的部分不动。</summary>
    [RelayCommand]
    private void ConfirmDiscardAll()
    {
        if (!IsDiscardAllConfirmOpen || _repositoryRootPath.Length == 0)
        {
            IsDiscardAllConfirmOpen = false;
            return;
        }

        var count = RepositoryFiles.Count(file => file.ShowDiscard);
        try
        {
            _gitService.DiscardAll(_repositoryRootPath);
            IsDiscardAllConfirmOpen = false;
            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? $"已撤销 {count} 个文件的工作区改动"
                : $"已撤销 {count} 个文件，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            IsDiscardAllConfirmOpen = false;
            StatusMessage = $"全部撤销失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void CancelDiscardAll()
    {
        IsDiscardAllConfirmOpen = false;
        StatusMessage = "已取消全部撤销，改动保留";
    }

    /// <summary>确认框里的文件清单：最多列 10 条，其余收成一行总数，避免撑破浮层。</summary>
    private static string BuildFileListText(IReadOnlyList<string> paths)
    {
        const int maxListed = 10;
        if (paths.Count <= maxListed)
        {
            return string.Join(Environment.NewLine, paths);
        }

        var listed = string.Join(Environment.NewLine, paths.Take(maxListed));
        return listed + Environment.NewLine + $"…等共 {paths.Count} 个文件";
    }

    /// <summary>
    /// 点改动清单里的文件名：只读打开这个文件的差异。
    /// 未跟踪文件给内容预览；只有索引改动（已暂存）的文件读 `git diff --cached`；其余读工作区 diff。
    /// </summary>
    private void OpenWorkingDiff(RepositoryFileViewModel file)
    {
        if (file is null)
        {
            return;
        }

        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        var path = file.Path;
        var untracked = string.Equals(file.Code, "??", StringComparison.Ordinal);
        var stagedOnly = !file.CanStage && file.CanUnstage;

        try
        {
            var rename = file.File.IsRename;
            var diff = _gitService.ReadWorkingDiff(root, path, stagedOnly, untracked, file.File.OriginalPath);

            CloseCommitDetail();
            // 重命名只做整文件操作：diff 里没有可比对的内容时，逐段/逐行入口也没有意义。
            _stageableDiffPath = !untracked && !stagedOnly && !rename ? path : string.Empty;
            _unstageableDiffPath = !untracked && stagedOnly && !rename ? path : string.Empty;
            _diffTargetPath = untracked ? string.Empty : path;
            HasFilePathHistory = _diffTargetPath.Length > 0;
            HasStageableDiff = _stageableDiffPath.Length > 0;
            HasUnstageableDiff = _unstageableDiffPath.Length > 0;
            CommitDetailTitle = file.File.PathText;
            CommitDetailMeta = untracked
                ? "未跟踪的新文件 · 内容预览"
                : rename ? "重命名（索引里已改名，新旧路径一起显示）"
                : stagedOnly ? "已暂存改动（索引 vs HEAD）" : "工作区未暂存改动（工作区 vs 索引）";
            IsCommitDetailOpen = true;

            var statText = $"+{diff.AddedLines} −{diff.RemovedLines}";
            CommitDetailFiles.Add(new GitFileStatus(file.Code, file.Label, path) { StatText = statText });
            CommitDetailStats.Add(new GitFileStat(path, diff.AddedLines, diff.RemovedLines));

            _allDiffLines = diff.Lines;
            CommitDetailDiffText = diff.DiffText;
            HasCommitDetailDiff = diff.Lines.Count > 0;
            _diffBaseSummary = "1 个文件 · " + statText
                + (untracked ? " · 预览" : string.Empty)
                + (diff.Truncated ? " · 已截断" : string.Empty);
            ApplyDiffFilter();

            if (!HasCommitDetailDiff)
            {
                CommitDetailDiffText = "这个文件现在没有差异（可能已被暂存或已被还原）。";
            }

            StatusMessage = $"已打开 {path} 的差异";
        }
        catch (Exception ex)
        {
            CloseCommitDetail();
            StatusMessage = "读取文件差异失败：" + ex.Message;
        }
    }

    /// <summary>
    /// “暂存此段”：只把这一处 hunk 放进索引（git apply --cached），工作区内容不动。
    /// 成功后重读仓库并把浮层换到最新的工作区 diff：已进索引的段会从正文里消失。
    /// </summary>
    private void StageWorkingHunk(DiffRowViewModel row)
    {
        if (row is null || _stageableDiffPath.Length == 0 || _repositoryRootPath.Length == 0)
        {
            return;
        }

        var path = _stageableDiffPath;
        try
        {
            _gitService.StageHunk(_repositoryRootPath, path, row.HunkIndex);
            LoadLocalRepository(_repositoryRootPath);
            ReopenWorkingDiffAfterHunkEdit(path, $"已暂存 {path} 的第 {row.HunkIndex + 1} 段改动");
        }
        catch (Exception ex)
        {
            StatusMessage = $"暂存这一段失败：{ex.Message}";
        }
    }

    /// <summary>
    /// “取消此段”：只把索引里这一处 hunk 反向撤回工作区一侧（git apply --cached --reverse），
    /// 工作区文件不动。成功后重读仓库并按最新状态重开浮层。
    /// </summary>
    private void UnstageWorkingHunk(DiffRowViewModel row)
    {
        if (row is null || _unstageableDiffPath.Length == 0 || _repositoryRootPath.Length == 0)
        {
            return;
        }

        var path = _unstageableDiffPath;
        try
        {
            _gitService.UnstageHunk(_repositoryRootPath, path, row.HunkIndex);
            LoadLocalRepository(_repositoryRootPath);
            ReopenWorkingDiffAfterHunkEdit(path, $"已从索引撤回 {path} 的第 {row.HunkIndex + 1} 段改动");
        }
        catch (Exception ex)
        {
            StatusMessage = $"取消暂存这一段失败：{ex.Message}";
        }
    }

    /// <summary>把勾选的改动落盘：行级选择优先，段级选择展开成它包含的所有变化行，合成一份 -U0 补丁一次应用。</summary>
    /// <remarks>
    /// 行与段混选时不再分别调用 git：一次 `git apply` 是原子的，要么全落、要么全不落，
    /// 也不会出现“先落一段导致后面行号整体偏移”的问题。
    /// </remarks>
    [RelayCommand]
    private void ApplySelectedHunks()
    {
        var staging = _stageableDiffPath.Length > 0;
        var path = staging ? _stageableDiffPath : _unstageableDiffPath;
        if (path.Length == 0 || _repositoryRootPath.Length == 0)
        {
            return;
        }

        var targets = CollectSelectedLines();
        if (targets.Count == 0)
        {
            return;
        }

        var verb = staging ? "已暂存" : "已从索引撤回";
        try
        {
            _gitService.ApplyLines(_repositoryRootPath, path, targets, !staging);
            LoadLocalRepository(_repositoryRootPath);
            ReopenWorkingDiffAfterHunkEdit(path, $"{verb} {path} 的 {targets.Count} 行改动");
        }
        catch (Exception ex)
        {
            StatusMessage = (staging ? "暂存选中行失败：" : "取消暂存选中行失败：") + ex.Message;
        }
    }

    /// <summary>
    /// 汇总当前选中要落盘的变化行：行级勾选直接取行号；段级勾选把它下面的所有新增/删除行都算上。
    /// 行号用绝对值（旧文件行号 / 新文件行号），服务端按 -U0 原文重新拼补丁。
    /// </summary>
    private List<GitDiffSelection> CollectSelectedLines()
    {
        var result = new List<GitDiffSelection>();
        foreach (var row in CommitDetailLines)
        {
            if (!row.CanSelectLine || !row.IsLineSelected)
            {
                continue;
            }

            if (row.Line.IsRemoved && row.OldNumber is int oldNumber)
            {
                result.Add(new GitDiffSelection(true, oldNumber));
            }
            else if (row.Line.IsAdded && row.NewNumber is int newNumber)
            {
                result.Add(new GitDiffSelection(false, newNumber));
            }
        }

        var selectedHunks = CommitDetailLines
            .Where(l => l.CanSelectHunk && l.IsSelected)
            .Select(l => l.HunkIndex)
            .ToHashSet();
        if (selectedHunks.Count > 0)
        {
            var hunkIndex = -1;
            foreach (var line in _allDiffLines)
            {
                if (line.IsHunk)
                {
                    hunkIndex++;
                    continue;
                }

                if (!selectedHunks.Contains(hunkIndex))
                {
                    continue;
                }

                if (line.IsRemoved && line.OldNumber is int oldInHunk)
                {
                    result.Add(new GitDiffSelection(true, oldInHunk));
                }
                else if (line.IsAdded && line.NewNumber is int newInHunk)
                {
                    result.Add(new GitDiffSelection(false, newInHunk));
                }
            }
        }

        return result.Distinct().ToList();
    }

    /// <summary>逐段操作后按最新仓库状态重开浮层；文件整份进/出索引导致行消失时自动收起。</summary>
    private void ReopenWorkingDiffAfterHunkEdit(string path, string status)
    {
        var file = RepositoryFiles.FirstOrDefault(f =>
            string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
        if (file is null)
        {
            CloseCommitDetail();
            StatusMessage = status;
            return;
        }

        OpenWorkingDiff(file);
        // OpenWorkingDiff 会把状态栏改成“已打开…的差异”，这里再写回操作结果。
        StatusMessage = status;
    }

    private void OnDiffRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiffRowViewModel.IsSelected)
            || e.PropertyName == nameof(DiffRowViewModel.IsLineSelected))
        {
            RefreshHunkSelection();
        }
    }

    private void RefreshReplaceGroups()
    {
        _replaceGroups.Clear();
        var i = 0;
        while (i < _allDiffLines.Count)
        {
            if (!_allDiffLines[i].IsRemoved)
            {
                i++;
                continue;
            }

            var group = new List<int>();
            while (i < _allDiffLines.Count && _allDiffLines[i].IsRemoved)
            {
                group.Add(_allDiffLines[i].Number);
                i++;
            }

            var probe = i;
            while (probe < _allDiffLines.Count && _allDiffLines[probe].IsMeta)
            {
                probe++;
            }

            var added = 0;
            while (probe < _allDiffLines.Count && _allDiffLines[probe].IsAdded)
            {
                group.Add(_allDiffLines[probe].Number);
                added++;
                probe++;
            }

            if (added > 0)
            {
                _replaceGroups.Add(group);
                i = probe;
            }
        }
        var partial = 0;
        foreach (var group in _replaceGroups)
        {
            var rows = CommitDetailLines.Where(r => group.Contains(r.Line.Number)).ToList();
            if (rows.Count < 2)
            {
                continue;
            }

            var selected = rows.Count(r => r.IsLineSelected);
            if (selected > 0 && selected < rows.Count)
            {
                partial++;
            }
        }

        UnpairedReplaceCount = partial;
        HasUnpairedReplace = partial > 0;
        UnpairedReplaceText = partial > 0 ? $"{partial} 处替换只勾了一部分" : string.Empty;
    }

    /// <summary>“勾齐成组”：所有只勾了一部分的替换组，组内两侧行一次勾满，落盘仍走原来的行级通道。</summary>
    [RelayCommand]
    private void PairWholeReplace()
    {
        var paired = 0;
        // 勾选会触发 RefreshReplaceGroups 重建分组，先拍快照，避免枚举期间集合被改。
        var groups = _replaceGroups.Select(g => g.ToArray()).ToArray();
        foreach (var group in groups)
        {
            var rows = CommitDetailLines.Where(r => group.Contains(r.Line.Number)).ToList();
            if (rows.Count < 2)
            {
                continue;
            }

            var selected = rows.Count(r => r.IsLineSelected);
            if (selected == 0 || selected == rows.Count)
            {
                continue;
            }

            foreach (var row in rows)
            {
                row.IsLineSelected = true;
            }

            paired++;
        }

        if (paired == 0)
        {
            StatusMessage = "没有需要补齐的替换组";
            return;
        }

        RefreshHunkSelection();
        StatusMessage = $"已按组补齐 {paired} 处替换";
    }

    /// <summary>
    /// 勾选数变了就更新按钮文案与可用性。行级勾选优先显示成“N 行”，
    /// 只有段级勾选时才显示“N 段”；没有勾选框时按钮保持禁用。
    /// </summary>
    private void RefreshHunkSelection()
    {
        var selectableHunks = CommitDetailLines.Where(l => l.CanSelectHunk).ToList();
        var selectableLines = CommitDetailLines.Where(l => l.CanSelectLine).ToList();
        var selectedHunks = selectableHunks.Count(l => l.IsSelected);
        var selectedLines = selectableLines.Count(l => l.IsLineSelected);
        var staging = _stageableDiffPath.Length > 0;
        var verb = staging ? "暂存选中" : "取消暂存选中";

        if (selectedLines > 0)
        {
            var total = CollectSelectedLines().Count;
            SelectedHunkCount = total;
            ApplySelectedLabel = $"{verb} {total} 行";
        }
        else
        {
            SelectedHunkCount = selectedHunks;
            ApplySelectedLabel = selectedHunks > 0 ? $"{verb} {selectedHunks} 段" : verb;
        }

        CanApplySelectedHunks = SelectedHunkCount > 0;
        HasSelectableHunks = selectableHunks.Count > 0 || selectableLines.Count > 0;
        AllHunksSelected = selectableHunks.Count > 0 && selectedHunks == selectableHunks.Count;
        RefreshReplaceGroups();
        SelectAllLabel = AllHunksSelected ? "清空选择" : "全选";
        if (!HasSelectableHunks)
        {
            AllHunksSelected = false;
            SelectAllLabel = "全选";
        }
    }

    /// <summary>全选/清空：一次勾上所有可操作的 hunk 头，或把它们全部取消勾选；全选时清掉行级勾选以免两种粒度混在一起。</summary>
    [RelayCommand]
    private void ToggleSelectAllHunks()
    {
        var selectableHunks = CommitDetailLines.Where(l => l.CanSelectHunk).ToList();
        if (selectableHunks.Count == 0)
        {
            return;
        }

        var select = !AllHunksSelected;
        foreach (var row in selectableHunks)
        {
            row.IsSelected = select;
        }

        if (select)
        {
            foreach (var row in CommitDetailLines.Where(l => l.CanSelectLine))
            {
                row.IsLineSelected = false;
            }
        }

        RefreshHunkSelection();
    }

    /// <summary>点最近提交里的某一条，打开只读详情浮层（文件清单 + diff）。</summary>
    private void OpenCommitDetail(GitCommitInfo commit)
    {
        if (commit is null)
        {
            return;
        }

        CloseCommitDetail();
        CommitDetailTitle = $"{commit.ShortHash} {commit.Subject}".Trim();
        CommitDetailMeta = commit.AuthorAndDate;
        IsCommitDetailOpen = true;

        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        try
        {
            var detail = _gitService.ReadCommit(root, commit.ShortHash);
            CommitDetailMeta = detail.AuthorAndDate.Length > 0 ? detail.AuthorAndDate : commit.AuthorAndDate;
            CommitDetailTitle = $"{detail.ShortHash} {detail.Subject}".Trim();
            ApplyCommitDetail(detail);
            StatusMessage = $"已打开提交 {detail.ShortHash} 的差异";
        }
        catch (Exception ex)
        {
            ShowCommitDetailError(ex);
            StatusMessage = "提交详情读取失败";
        }
    }

    /// <summary>对比模式切换（两点 / 从共同祖先起）只改下一次点击的口径，不动已打开的浮层。</summary>
    partial void OnCompareFromMergeBaseChanged(bool value) =>
        CompareModeHint = value ? "从共同祖先起（merge-base → 新）" : "两次快照直接比（A..B）";

    /// <summary>对比两条提交：方向固定为“较旧 → 较新”，与单条提交共用同一个只读浮层。</summary>
    private void OpenCommitComparison(RepositoryCommitViewModel older, RepositoryCommitViewModel newer)
    {
        CloseCommitDetail();
        var fromMergeBase = CompareFromMergeBase;
        CommitDetailTitle = fromMergeBase
            ? $"对比 {older.ShortHash}…{newer.ShortHash}（从共同祖先起）"
            : $"对比 {older.ShortHash} → {newer.ShortHash}";
        CommitDetailMeta = fromMergeBase ? "从共同祖先起的差异（merge-base → 新）" : "两次提交之间的差异（旧 → 新）";
        IsCommitDetailOpen = true;

        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        try
        {
            var detail = _gitService.ReadComparison(root, older.ShortHash, newer.ShortHash, fromMergeBase);
            ApplyCommitDetail(detail);
            CommitDetailMeta = detail.AuthorAndDate;
            StatusMessage = fromMergeBase
                ? $"已按共同祖先对比 {older.ShortHash}…{newer.ShortHash}"
                : $"已对比 {older.ShortHash} → {newer.ShortHash}";
        }
        catch (Exception ex)
        {
            ShowCommitDetailError(ex);
            StatusMessage = "提交对比失败";
        }
    }

    /// <summary>把一次读取结果灌进浮层：文件清单 + 逐文件统计 + diff 行（含截断提示）。</summary>
    private void ApplyCommitDetail(GitCommitDetail detail)
    {
        foreach (var file in detail.Files)
        {
            var stat = detail.FileStats.FirstOrDefault(s =>
                string.Equals(s.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            var statText = stat is null ? string.Empty : $"+{stat.Added} −{stat.Removed}";
            CommitDetailFiles.Add(file with { StatText = statText });
        }

        foreach (var stat in detail.FileStats)
        {
            CommitDetailStats.Add(stat);
        }

        if (detail.Lines.Count == 0)
        {
            CommitDetailDiffText = "这段范围没有可比对的差异（例如同一提交或空提交）。";
            HasCommitDetailDiff = false;
            CommitDetailDiffSummary = string.Empty;
            return;
        }

        _allDiffLines = detail.Lines;
        CommitDetailDiffText = detail.DiffText;
        HasCommitDetailDiff = true;
        CommitDetailDiffSummary =
            $"{detail.FileStats.Count} 个文件 · +{detail.AddedLines} −{detail.RemovedLines}"
            + (detail.Truncated ? " · 已截断" : string.Empty);
        _diffBaseSummary = CommitDetailDiffSummary;
        ApplyDiffFilter();
    }

    /// <summary>提交详情/对比读取失败时的统一收尾。</summary>
    private void ShowCommitDetailError(Exception ex)
    {
        HasCommitDetailError = true;
        CommitDetailError = ex.Message;
        CommitDetailDiffText = string.Empty;
        HasCommitDetailDiff = false;
        CommitDetailDiffSummary = string.Empty;
    }

    /// <summary>提交行的勾选变化：最多两条，第三条会把最早勾的那条自动取消。</summary>
    private void OnCommitSelectionChanged(RepositoryCommitViewModel row)
    {
        _commitSelectionOrder.Remove(row);
        if (row.IsSelected)
        {
            _commitSelectionOrder.Add(row);
        }

        while (_commitSelectionOrder.Count > 2)
        {
            var oldest = _commitSelectionOrder[0];
            _commitSelectionOrder.RemoveAt(0);
            oldest.IsSelected = false;
        }

        RefreshCommitSelectionState();
    }

    /// <summary>勾选数量 → 按钮可用性与文案。列表不足两条时按钮不出现。</summary>
    private void RefreshCommitSelectionState()
    {        SelectedCommitCount = _commitSelectionOrder.Count;
        CanCompareCommits = SelectedCommitCount == 2;
        HasCommitSelection = RepositoryCommits.Count >= 2;
        CompareCommitsLabel = SelectedCommitCount switch
        {
            0 => "勾两条提交对比",
            1 => "还需勾 1 条",
            _ => "对比选中 2 条"
        };
    }

    /// <summary>执行对比：列表是新→旧，靠后的那条更旧，方向固定为“旧 → 新”。</summary>
    [RelayCommand]
    private void CompareCommits()
    {
        if (_commitSelectionOrder.Count != 2)
        {
            return;
        }

        var first = _commitSelectionOrder[0];
        var second = _commitSelectionOrder[1];
        var newer = RepositoryCommits.IndexOf(first) < RepositoryCommits.IndexOf(second) ? first : second;
        var older = ReferenceEquals(newer, first) ? second : first;
        OpenCommitComparison(older, newer);
    }


    /// <summary>把某一行设为“当前行”：只做界面高亮与文案，不改仓库；行集合重建后按行号恢位。</summary>
    private void SelectDiffRow(DiffRowViewModel row)
    {
        foreach (var other in CommitDetailLines)
        {
            if (!ReferenceEquals(other, row) && other.IsCurrent)
            {
                other.IsCurrent = false;
            }
        }

        row.IsCurrent = true;
        _currentLineNumber = row.Line.Number;
        HasCurrentLine = true;
        CurrentLineText = DescribeLine(row.Line);
        var number = row.NewNumber ?? row.OldNumber;
        if (number is int value && value > 0)
        {
            JumpLineInput = value.ToString(CultureInfo.InvariantCulture);
        }

        DiffRowLocated?.Invoke(this, row);
    }

    /// <summary>跳转到某一行：优先按新文件行号匹配，其次旧行号；被折叠或被“只看改动”挡住的先恢复可见。</summary>
    [RelayCommand]
    private void JumpToLine()
    {
        var text = (JumpLineInput ?? string.Empty).Trim();
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number <= 0)
        {
            StatusMessage = "行号要填正整数";
            return;
        }

        var row = FindVisibleLine(number);
        if (row is null && ShowOnlyDiffChanges && ContainsLine(number))
        {
            // 上下文行被“只看改动”过滤掉了，先关掉过滤再找。
            ShowOnlyDiffChanges = false;
            row = FindVisibleLine(number);
        }

        if (row is null && ExpandHunkContaining(number))
        {
            row = FindVisibleLine(number);
        }

        if (row is null)
        {
            StatusMessage = $"第 {number} 行不在这段差异里";
            return;
        }

        SelectDiffRow(row);
        StatusMessage = $"已定位到第 {number} 行";
    }

    /// <summary>开始一次行拖拽：记下拖拽前的勾选基线，之后每移动一次都按“基线 + 当前区间”重算，回缩能取消。</summary>
    public void BeginLineDrag()
    {
        _lineDragBaseline = CommitDetailLines
            .Where(r => r.IsLineSelected)
            .Select(r => r.Line.Number)
            .ToHashSet();
    }

    public void EndLineDrag() => _lineDragBaseline = null;

    /// <summary>把锚点到当前行之间的可勾选行一次性勾上；区间外恢复拖拽前的状态，不对齐到行就什么都不做。</summary>
    public void ApplyLineDragRange(DiffRowViewModel from, DiffRowViewModel to)
    {
        if (_lineDragBaseline is null)
        {
            return;
        }

        var anchor = CommitDetailLines.IndexOf(from);
        var current = CommitDetailLines.IndexOf(to);
        if (anchor < 0 || current < 0)
        {
            return;
        }

        var low = Math.Min(anchor, current);
        var high = Math.Max(anchor, current);
        var changed = false;
        for (var i = 0; i < CommitDetailLines.Count; i++)
        {
            var row = CommitDetailLines[i];
            if (!row.CanSelectLine)
            {
                continue;
            }

            // 拖过的区间一律勾上（不改已勾的），区间外回到基线；只有值真变了才赋值，避免空转通知。
            var wanted = (i >= low && i <= high) || _lineDragBaseline.Contains(row.Line.Number);
            if (row.IsLineSelected != wanted)
            {
                row.IsLineSelected = wanted;
                changed = true;
            }
        }

        if (changed)
        {
            StatusMessage = $"拖拽选中 {CommitDetailLines.Count(r => r.IsLineSelected)} 行";
        }
    }

    /// <summary>取消当前行高亮（不关浮层、不动差异内容）。</summary>
    [RelayCommand]
    private void ClearCurrentLine()
    {
        foreach (var row in CommitDetailLines)
        {
            row.IsCurrent = false;
        }

        _currentLineNumber = -1;
        HasCurrentLine = false;
        CurrentLineText = string.Empty;
    }

    private DiffRowViewModel? FindVisibleLine(int number)
        => CommitDetailLines.FirstOrDefault(r => r.NewNumber == number)
           ?? CommitDetailLines.FirstOrDefault(r => r.OldNumber == number);

    private bool ContainsLine(int number)
        => _allDiffLines.Any(l => l.NewNumber == number || l.OldNumber == number);

    /// <summary>目标行在折叠的 hunk 里时先展开这一段，让它在可见集合里出现。</summary>
    private bool ExpandHunkContaining(int number)
    {
        var index = -1;
        for (var i = 0; i < _allDiffLines.Count; i++)
        {
            if (_allDiffLines[i].NewNumber == number || _allDiffLines[i].OldNumber == number)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return false;
        }

        var hunk = -1;
        for (var i = 0; i <= index; i++)
        {
            if (_allDiffLines[i].IsHunk)
            {
                hunk++;
            }
        }

        if (hunk < 0 || !_collapsedHunks.Remove(hunk))
        {
            return false;
        }

        ApplyDiffFilter();
        return true;
    }

    private static string DescribeLine(GitDiffLine line)
    {
        if (line.NewNumber is int newNumber && line.OldNumber is int oldNumber)
        {
            return $"当前 新第 {newNumber} 行（旧 {oldNumber}）";
        }

        if (line.NewNumber is int onlyNew)
        {
            return $"当前 新第 {onlyNew} 行";
        }

        if (line.OldNumber is int onlyOld)
        {
            return $"当前 旧第 {onlyOld} 行";
        }

        return "当前行";
    }

    private void ApplyDiffFilter()
    {
        CommitDetailLines.Clear();

        // 先算每个 hunk 有多少行正文，折叠时才能在表头上写清隐藏了几行。
        // 表头自己也记成所属 hunk（不是 -1），否则折叠时取不到这个 hunk 的正文条数。
        var hunkOfLine = new int[_allDiffLines.Count];
        var hunkBodies = new Dictionary<int, int>();
        var hunkIndex = -1;
        for (var i = 0; i < _allDiffLines.Count; i++)
        {
            if (_allDiffLines[i].IsHunk)
            {
                hunkIndex++;
                hunkBodies[hunkIndex] = 0;
                hunkOfLine[i] = hunkIndex;
                continue;
            }

            hunkOfLine[i] = hunkIndex;
            if (hunkIndex >= 0)
            {
                // 行号不占正文，`\ No newline` 这类标记要算进正文，因为它同样会被折起来。
                hunkBodies[hunkIndex]++;
            }
        }

        for (var i = 0; i < _allDiffLines.Count; i++)
        {
            var line = _allDiffLines[i];
            var owner = hunkOfLine[i];
            // 只有“工作区 diff”才给逐段暂存入口，“已暂存差异”只给逐段撤回；其余来源都不给。
            var stageAction = _stageableDiffPath.Length > 0
                ? (Action<DiffRowViewModel>)StageWorkingHunk
                : null;
            var unstageAction = _unstageableDiffPath.Length > 0
                ? (Action<DiffRowViewModel>)UnstageWorkingHunk
                : null;

            if (ShowOnlyDiffChanges && line.Kind == GitDiffLineKind.Context)
            {
                continue;
            }

            // 折叠时跳过该 hunk 的正文，只留 hunk 头，并在表头上标出隐藏行数。
            if (line.IsHunk && _collapsedHunks.Contains(owner))
            {
                var row = new DiffRowViewModel(line, owner, ToggleHunk, stageAction, unstageAction, SelectDiffRow)
                {
                    CanToggle = hunkBodies.TryGetValue(owner, out var body) && body > 0,
                    IsCollapsed = true,
                    HiddenText = $"…已折叠 {hunkBodies.GetValueOrDefault(owner)} 行"
                };
                CommitDetailLines.Add(row);
                continue;
            }

            if (!line.IsHunk && owner >= 0 && _collapsedHunks.Contains(owner))
            {
                continue;
            }

            CommitDetailLines.Add(new DiffRowViewModel(line, owner, ToggleHunk, stageAction, unstageAction, SelectDiffRow)
            {
                CanToggle = line.IsHunk && hunkBodies.TryGetValue(owner, out var body2) && body2 > 0
            });
        }

        foreach (var row in CommitDetailLines)
        {
            if (row.CanSelectHunk || row.CanSelectLine)
            {
                row.PropertyChanged += OnDiffRowPropertyChanged;
            }
        }

        RefreshHunkSelection();

        // 行集合是重建的：按行号把“当前行”恢位；原来那行已不在（例如换文件）就当清除。
        HasCurrentLine = false;
        CurrentLineText = string.Empty;
        if (_currentLineNumber >= 0)
        {
            var current = CommitDetailLines.FirstOrDefault(r => r.Line.Number == _currentLineNumber);
            if (current is null)
            {
                _currentLineNumber = -1;
            }
            else
            {
                current.IsCurrent = true;
                HasCurrentLine = true;
                CurrentLineText = DescribeLine(current.Line);
            }
        }

        HasCommitDetailLines = CommitDetailLines.Count > 0;
        _collapsibleHunks.Clear();
        _collapsibleHunks.AddRange(hunkBodies.Where(kv => kv.Value > 0).Select(kv => kv.Key).Order());
        CanCollapseOrExpandHunks = _collapsibleHunks.Count > 0;
        CommitDetailDiffSummary = HasCommitDetailDiff
            ? _diffBaseSummary
              + (ShowOnlyDiffChanges ? $" · 只看改动（{CommitDetailLines.Count} 行）" : string.Empty)
              + (_collapsedHunks.Count > 0 ? $" · 折叠 {_collapsedHunks.Count} 段" : string.Empty)
            : string.Empty;
    }

    /// <summary>点 hunk 头的折叠按钮：同一 hunk 内切换，状态保留到关闭浮层。</summary>
    private void ToggleHunk(DiffRowViewModel row)
    {
        if (!row.CanToggle)
        {
            return;
        }

        if (!_collapsedHunks.Add(row.HunkIndex))
        {
            _collapsedHunks.Remove(row.HunkIndex);
        }

        ApplyDiffFilter();
    }

    partial void OnShowOnlyDiffChangesChanged(bool value) => ApplyDiffFilter();

    /// <summary>一次折起所有有正文的 hunk；已经没有可折叠的段时不动。</summary>
    [RelayCommand]
    private void CollapseAllHunks()
    {
        if (_collapsibleHunks.Count == 0 || _collapsibleHunks.All(_collapsedHunks.Contains))
        {
            return;
        }

        _collapsedHunks.Clear();
        foreach (var index in _collapsibleHunks)
        {
            _collapsedHunks.Add(index);
        }

        ApplyDiffFilter();
    }

    /// <summary>把折叠状态全部撤销，回到完整 diff。</summary>
    [RelayCommand]
    private void ExpandAllHunks()
    {
        if (_collapsedHunks.Count == 0)
        {
            return;
        }

        _collapsedHunks.Clear();
        ApplyDiffFilter();
    }

    [RelayCommand]
    private void CloseCommitDetail()
    {
        IsCommitDetailOpen = false;
        CommitDetailTitle = string.Empty;
        CommitDetailMeta = string.Empty;
        CommitDetailDiffText = string.Empty;
        HasCommitDetailDiff = false;
        HasCommitDetailError = false;
        CommitDetailError = string.Empty;
        CommitDetailFiles.Clear();
        CommitDetailStats.Clear();
        CommitDetailLines.Clear();
        CommitDetailDiffSummary = string.Empty;
        HasCommitDetailLines = false;
        _allDiffLines = [];
        _collapsedHunks.Clear();
        _collapsibleHunks.Clear();
        _stageableDiffPath = string.Empty;
        _unstageableDiffPath = string.Empty;
        HasStageableDiff = false;
        HasUnstageableDiff = false;
        HasSelectableHunks = false;
        AllHunksSelected = false;
        SelectAllLabel = "全选";
        SelectedHunkCount = 0;
        CanApplySelectedHunks = false;
        ApplySelectedLabel = "暂存选中";
        CanCollapseOrExpandHunks = false;
        _diffBaseSummary = string.Empty;
        ShowOnlyDiffChanges = false;
        _currentLineNumber = -1;
        HasCurrentLine = false;
        CurrentLineText = string.Empty;
        JumpLineInput = string.Empty;
        _lineDragBaseline = null;
        _replaceGroups.Clear();
        _diffTargetPath = string.Empty;
        HasFilePathHistory = false;
        HasUnpairedReplace = false;
        UnpairedReplaceText = string.Empty;
    }

    /// <summary>
    /// 看当前文件的历史：`git log --follow`，只读。改名前的提交也会列出来，
    /// 所以浮层副标题写清“已跟随改名”。
    /// </summary>
    [RelayCommand]
    private void ShowFileHistory()
    {
        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        if (root.Length == 0 || _diffTargetPath.Length == 0)
        {
            StatusMessage = "先点开某个文件的差异，再看它的历史";
            return;
        }

        try
        {
            var commits = _gitService.ReadFileHistory(root, _diffTargetPath);
            FileHistoryItems.Clear();
            foreach (var commit in commits)
            {
                FileHistoryItems.Add(commit);
            }

            FileHistoryTitle = _diffTargetPath;
            FileHistoryHint = commits.Count == 0
                ? "这个文件还没有提交记录（可能是新文件）。"
                : $"{commits.Count} 条提交 · 已跟随改名往前追 · 只读";
            IsFileHistoryOpen = true;
            StatusMessage = $"已读取 {_diffTargetPath} 的历史（{commits.Count} 条）";
        }
        catch (Exception ex)
        {
            StatusMessage = "读取文件历史失败：" + ex.Message;
        }
    }

    [RelayCommand]
    private void CloseFileHistory()
    {
        IsFileHistoryOpen = false;
        StatusMessage = "已关闭文件历史";
    }

    /// <summary>
    /// 逐行 blame：后台跑，界面不冻；点“停止”就丢弃结果，别让回来晚的旧结果盖住新条件。
    /// 大文件先问一次，问过再算（confirmLarge）。
    /// </summary>
    [RelayCommand]
    private async Task ShowBlame()
    {
        await LoadBlameAsync(confirmLarge: false);
    }

    [RelayCommand]
    private async Task ConfirmBlameLarge()
    {
        IsBlameLargePrompt = false;
        await LoadBlameAsync(confirmLarge: true);
    }

    [RelayCommand]
    private void CancelBlame()
    {
        _blameCts?.Cancel();
        IsBlameBusy = false;
        StatusMessage = "已停止 blame";
    }

    /// <summary>展开/收起提交搜索条件区。收起不动已经生效的过滤结果。</summary>
    [RelayCommand]
    private void ToggleCommitFilter()
    {
        IsCommitFilterOpen = !IsCommitFilterOpen;
        if (IsCommitFilterOpen)
        {
            FillCommitSearchHistory();
            StatusMessage = "填条件后点“搜索提交历史”";
        }
    }

    /// <summary>
    /// HIST-04：按条件过滤提交历史。查询在后台线程跑，点“停止”就取消并丢掉这次结果；
    /// 过滤生效后版本图退化为线性列表，界面必须提示“图已简化”。
    /// </summary>
    [RelayCommand]
    private async Task RunCommitFilter()
    {
        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        if (root.Length == 0)
        {
            CommitFilterError = "先打开一个仓库再搜提交历史。";
            return;
        }

        var query = BuildCommitFilterQuery();
        CommitFilterError = string.Empty;
        if (query.IsEmpty)
        {
            CommitFilterError = "至少填一项条件（信息 / 作者 / 日期 / 路径 / 内容）。";
            CommitFilterResultText = string.Empty;
            return;
        }

        _commitFilterCts?.Cancel();
        var cts = new CancellationTokenSource();
        _commitFilterCts = cts;
        IsCommitFilterBusy = true;

        GitCommitQueryResult result;
        try
        {
            result = await Task.Run(() => _gitService.QueryCommits(root, query, 200, cts.Token), cts.Token);
        }
        catch (OperationCanceledException)
        {
            result = GitCommitQueryResult.Fail("搜索已取消。");
        }
        catch (Exception ex)
        {
            result = GitCommitQueryResult.Fail(ex.Message);
        }

        // 回来晚的旧结果不许盖住新条件。
        if (!ReferenceEquals(_commitFilterCts, cts))
        {
            return;
        }

        IsCommitFilterBusy = false;

        if (!result.Ok)
        {
            CommitFilterError = result.Message;
            StatusMessage = result.Message;
            return;
        }

        ApplyCommitFilterResult(result, query);
    }

    [RelayCommand]
    private void CancelCommitFilter()
    {
        _commitFilterCts?.Cancel();
        IsCommitFilterBusy = false;
        StatusMessage = "已停止搜索提交历史";
    }

    /// <summary>清空条件并回到过滤前的最近提交列表。</summary>
    [RelayCommand]
    private void ClearCommitFilter()
    {
        CommitFilterMessage = string.Empty;
        CommitFilterAuthor = string.Empty;
        CommitFilterSince = string.Empty;
        CommitFilterUntil = string.Empty;
        CommitFilterPath = string.Empty;
        CommitFilterContent = string.Empty;
        CommitFilterUseRegex = false;
        CommitFilterPickaxe = true;
        CommitFilterError = string.Empty;
        CommitFilterResultText = string.Empty;
        CommitFilterGraphNote = string.Empty;
        IsCommitFilterApplied = false;

        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        if (root.Length == 0)
        {
            return;
        }

        try
        {
            var snapshot = _gitService.Read(root, _commitFilterRestoreCount);
            ReplaceCommitRows(snapshot.Commits, _pushStatus.HasUpstream ? _pushStatus.Ahead : 0);
            StatusMessage = "已清除搜索条件，回到最近提交";
        }
        catch (Exception ex)
        {
            StatusMessage = "恢复提交列表失败：" + ex.Message;
        }
    }

    /// <summary>点历史里的一条：把当时存下的条件填回输入框，条件补齐后再点搜索。</summary>
    private void UseCommitHistory(string entry)
    {
        CommitFilterMessage = string.Empty;
        CommitFilterAuthor = string.Empty;
        CommitFilterSince = string.Empty;
        CommitFilterUntil = string.Empty;
        CommitFilterPath = string.Empty;
        CommitFilterContent = string.Empty;

        foreach (var part in (entry ?? string.Empty).Split('·'))
        {
            var text = part.Trim();
            var separator = text.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = text[..separator];
            var value = text[(separator + 1)..];
            switch (key)
            {
                case "信息": CommitFilterMessage = value; break;
                case "作者": CommitFilterAuthor = value; break;
                case "自": CommitFilterSince = value; break;
                case "至": CommitFilterUntil = value; break;
                case "路径": CommitFilterPath = value; break;
                case "pickaxe":
                case "grep":
                    CommitFilterPickaxe = key == "pickaxe";
                    CommitFilterUseRegex = value.StartsWith("正则:", StringComparison.Ordinal);
                    CommitFilterContent = value.Replace("正则:", string.Empty);
                    break;
                default:
                    break;
            }
        }

        StatusMessage = "已把历史条件填回输入框，点“搜索提交历史”执行";
    }

    private GitCommitQuery BuildCommitFilterQuery() => new(
        CommitFilterMessage.Trim(),
        CommitFilterAuthor.Trim(),
        CommitFilterSince.Trim(),
        CommitFilterUntil.Trim(),
        CommitFilterPath.Trim(),
        CommitFilterContent.Trim(),
        CommitFilterUseRegex,
        CommitFilterPickaxe);

    /// <summary>把一次成功的结果套到列表上：线性平铺、给计数、给“图已简化”提示、记一条历史。</summary>
    private void ApplyCommitFilterResult(GitCommitQueryResult result, GitCommitQuery query)
    {
        if (!IsCommitFilterApplied)
        {
            _commitFilterRestoreCount = RepositoryCommits.Count > 0 ? RepositoryCommits.Count : 5;
        }

        // 过滤结果里不给“改信息”入口：挑中的未必是未推送的那几条。
        ReplaceCommitRows(result.Commits, 0);
        IsCommitFilterApplied = true;
        CommitFilterResultText = result.Message;
        CommitFilterGraphNote = "图已简化：结果按线性顺序平铺，不画分支连线。";
        _commitSearchHistory.Add(query.Describe());
        FillCommitSearchHistory();
        StatusMessage = result.Message;
    }

    /// <summary>按快照里的提交重建列表（清条件、搜索命中都走这里，避免两套写法）。</summary>
    private void ReplaceCommitRows(IReadOnlyList<GitCommitInfo> commits, int rewordableCount)
    {
        _commitSelectionOrder.Clear();
        RepositoryCommits.Clear();
        for (var index = 0; index < commits.Count; index++)
        {
            var reword = index < rewordableCount ? new Action<RepositoryCommitViewModel>(OpenReword) : null;
            RepositoryCommits.Add(new RepositoryCommitViewModel(commits[index], OpenCommitDetail, OnCommitSelectionChanged, reword));
        }

        RefreshCommitSelectionState();
        CanAmend = RepositoryCommits.Count > 0;
    }

    /// <summary>把“最近 10 条”灌进可点的历史行。</summary>
    private void FillCommitSearchHistory()
    {
        CommitSearchHistory.Clear();
        foreach (var entry in _commitSearchHistory.Items)
        {
            CommitSearchHistory.Add(new CommitSearchHistoryRowViewModel(entry, UseCommitHistory));
        }

        OnPropertyChanged(nameof(HasCommitSearchHistory));
    }

    /// <summary>自检用：同步跑一次搜索并套用结果，不经过后台线程。</summary>
    public GitCommitQueryResult LoadCommitFilterSync()
    {
        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        var query = BuildCommitFilterQuery();
        var result = _gitService.QueryCommits(root, query, 200);
        CommitFilterError = result.Ok ? string.Empty : result.Message;
        if (!result.Ok)
        {
            return result;
        }

        ApplyCommitFilterResult(result, query);
        return result;
    }

    private async Task LoadBlameAsync(bool confirmLarge)
    {
        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        if (root.Length == 0 || _diffTargetPath.Length == 0)
        {
            StatusMessage = "先点开某个文件的差异，再看逐行 blame";
            return;
        }

        _blameCts?.Cancel();
        var cts = new CancellationTokenSource();
        _blameCts = cts;
        IsBlameOpen = true;
        BlameTitle = _diffTargetPath;
        IsBlameBusy = true;
        IsBlameLargePrompt = false;
        BlameNote = DescribeBlameScope(root, _diffTargetPath);
        StatusMessage = "正在算逐行 blame…";

        var path = _diffTargetPath;
        var ignoreWhitespace = IgnoreBlameWhitespace;
        var ignoreRevs = IgnoreBlameRevs;
        GitBlameResult result;
        try
        {
            result = await Task.Run(
                () => _gitService.ReadBlame(root, path, ignoreWhitespace, ignoreRevs, confirmLarge),
                cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
            {
                IsBlameBusy = false;
                BlameItems.Clear();
                OnPropertyChanged(nameof(HasBlameRows));
                BlameSummary = "算不出来";
                BlameNote = ex.Message;
                StatusMessage = "blame 失败：" + ex.Message;
            }

            return;
        }

        // 用户已经点了停止，或者又发了一次新请求：这份结果作废。
        if (cts.IsCancellationRequested || !ReferenceEquals(_blameCts, cts))
        {
            return;
        }

        IsBlameBusy = false;
        if (result.NeedsConfirm)
        {
            _pendingBlame = result;
            IsBlameLargePrompt = true;
            BlameLargePrompt = result.Message;
            BlameSummary = "等你确认";
            StatusMessage = result.Message;
            return;
        }

        ApplyBlameResult(result);
    }

    /// <summary>同步版：给自检用（异步回填需要消息泵，自检里没有可靠的消息泵）。</summary>
    public void LoadBlameSync(bool confirmLarge = false)
    {
        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        if (root.Length == 0 || _diffTargetPath.Length == 0)
        {
            return;
        }

        IsBlameOpen = true;
        BlameTitle = _diffTargetPath;
        BlameNote = DescribeBlameScope(root, _diffTargetPath);
        var result = _gitService.ReadBlame(root, _diffTargetPath, IgnoreBlameWhitespace, IgnoreBlameRevs, confirmLarge);
        if (result.NeedsConfirm)
        {
            _pendingBlame = result;
            IsBlameLargePrompt = true;
            BlameLargePrompt = result.Message;
            BlameSummary = "等你确认";
            return;
        }

        ApplyBlameResult(result);
    }

    private void ApplyBlameResult(GitBlameResult result)
    {
        BlameItems.Clear();
        if (!result.Ok)
        {
            BlameSummary = "没有结果";
            BlameNote = result.Message;
            OnPropertyChanged(nameof(HasBlameRows));
            return;
        }

        var previousHash = string.Empty;
        foreach (var line in result.Lines)
        {
            var same = line.ShortHash == previousHash;
            BlameItems.Add(new BlameRowViewModel(
                line.LineNumber,
                line.ShortHash,
                line.Author,
                line.Date,
                line.Summary,
                line.Content,
                same,
                OpenBlameCommit));
            previousHash = line.ShortHash;
        }

        BlameSummary = result.Message;
        OnPropertyChanged(nameof(HasBlameRows));
        StatusMessage = $"已算出 {result.Lines.Count} 行 blame";
    }

    /// <summary>blame 只看 HEAD：工作区还有没提交的改动时，把这件事写在浮层上，别让人以为最后一行是自己刚改的。</summary>
    private string DescribeBlameScope(string root, string relativePath)
    {
        var notes = new List<string> { "按最后一次提交算（HEAD）；未提交的改动不在里面。" };
        try
        {
            var status = _gitService.Read(root, maxCommits: 1);
            var path = relativePath.Replace('\\', '/');
            var dirty = status.Files.Any(file =>
                (file.Path ?? string.Empty).Replace('\\', '/').EndsWith(path, StringComparison.OrdinalIgnoreCase));
            if (dirty)
            {
                notes.Add("这个文件在工作区有未提交改动：最后几行可能和你眼前看到的不一样。");
            }
        }
        catch (Exception)
        {
            // 查不到就当没改动，不要把说明本身变成错误。
        }

        if (IgnoreBlameWhitespace)
        {
            notes.Add("已忽略只改空白的提交（-w）。");
        }

        if (IgnoreBlameRevs)
        {
            notes.Add("已按 .git-blame-ignore-revs 跳过整批格式提交。");
        }

        return string.Join(" ", notes);
    }

    [RelayCommand]
    private void CloseBlame()
    {
        _blameCts?.Cancel();
        _blameCts = null;
        IsBlameOpen = false;
        IsBlameBusy = false;
        IsBlameLargePrompt = false;
        StatusMessage = "已关闭 blame";
    }

    /// <summary>点某一行去那条提交：关掉 blame，直接开这条提交的只读详情（`git show` 的同一个浮层）。</summary>
    private void OpenBlameCommit(string shortHash)
    {
        CloseBlame();
        var root = _repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim();
        if (root.Length == 0 || shortHash.Length == 0)
        {
            return;
        }

        try
        {
            var detail = _gitService.ReadCommit(root, shortHash);
            CloseCommitDetail();
            CommitDetailTitle = $"{detail.ShortHash} {detail.Subject}".Trim();
            CommitDetailMeta = detail.AuthorAndDate;
            IsCommitDetailOpen = true;
            ApplyCommitDetail(detail);
            StatusMessage = $"已从 blame 跳到提交 {detail.ShortHash}";
        }
        catch (Exception ex)
        {
            ShowCommitDetailError(ex);
            StatusMessage = "提交详情读取失败";
        }
    }

    partial void OnCommitFilterErrorChanged(string value) => OnPropertyChanged(nameof(HasCommitFilterError));

    partial void OnCommitFilterResultTextChanged(string value) => OnPropertyChanged(nameof(HasCommitFilterResult));

    partial void OnCommitFilterGraphNoteChanged(string value) => OnPropertyChanged(nameof(HasCommitFilterGraphNote));

    partial void OnIgnoreBlameWhitespaceChanged(bool value)
    {
        if (!IsBlameOpen)
        {
            return;
        }

        BlameNote = DescribeBlameScope(_repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim(), _diffTargetPath);
        LoadBlameSync();
    }

    partial void OnIgnoreBlameRevsChanged(bool value)
    {
        if (!IsBlameOpen)
        {
            return;
        }

        BlameNote = DescribeBlameScope(_repositoryRootPath.Length > 0 ? _repositoryRootPath : RepositoryPath.Trim(), _diffTargetPath);
        LoadBlameSync();
    }

    /// <summary>提交索引里已暂存的内容：不带 -a；成功后清空输入并重读仓库。</summary>
    [RelayCommand]
    private void CommitStaged()
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        if (IsCommitting)
        {
            return;
        }

        IsCommitting = true;
        try
        {
            var hash = _gitService.CommitStaged(_repositoryRootPath, CommitMessage);
            CommitMessage = string.Empty;
            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? $"已提交 {hash}，仓库已刷新"
                : "已提交，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"提交失败：{ex.Message}";
        }
        finally
        {
            IsCommitting = false;
        }
    }

    /// <summary>刷新提交区的一行检查结果（冲突 / 合并中 / 已推送 / 未暂存提示），失败静默。</summary>
    [RelayCommand]
    private void RefreshCommitPreflight()
    {
        if (_repositoryRootPath.Length == 0)
        {
            CommitPreflightText = string.Empty;
            CommitPreflightHasConflict = false;
            return;
        }

        try
        {
            var preflight = _gitService.ReadCommitPreflight(_repositoryRootPath);
            CommitPreflightText = preflight.StatusText;
            CommitPreflightHasConflict = preflight.HasConflicts;
        }
        catch (Exception)
        {
            CommitPreflightText = string.Empty;
            CommitPreflightHasConflict = false;
        }
    }

    /// <summary>
    /// 提交按钮 / Ctrl+Enter 的真正入口：先跑 COMMIT-08 检查，再跑 COMMIT-05 的三个 hook，
    /// 全过才提交（带 --no-verify，避免 hook 被 git 再跑一遍）。任何一步失败都保留暂存区与提交信息。
    /// </summary>
    [RelayCommand]
    private async Task CommitWithChecksAsync()
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        if (IsCommitting || IsCommitHookRunning)
        {
            return;
        }

        var root = _repositoryRootPath;
        var message = CommitMessage ?? string.Empty;

        GitCommitPreflight preflight;
        try
        {
            preflight = _gitService.ReadCommitPreflight(root);
        }
        catch (Exception ex)
        {
            StatusMessage = $"提交前检查失败：{ex.Message}";
            return;
        }

        CommitPreflightText = preflight.StatusText;
        CommitPreflightHasConflict = preflight.HasConflicts;
        if (preflight.HasConflicts)
        {
            StatusMessage = $"还有 {preflight.ConflictPaths.Count} 个冲突文件没解决，先到冲突面板逐个选边";
            return;
        }

        if (message.Trim().Length == 0)
        {
            StatusMessage = "填写提交信息后再提交。";
            return;
        }

        if (preflight.StagedCount == 0 && !AllowEmptyCommit && !preflight.MergeInProgress)
        {
            StatusMessage = "没有已暂存的文件，先点“暂存”再提交；确实要留一条空提交就勾上“允许空提交”";
            return;
        }

        var passed = await RunCommitHooksCoreAsync(root, message);
        if (!passed)
        {
            return;
        }

        IsCommitting = true;
        try
        {
            var hash = _gitService.CommitStaged(root, message, false, AllowEmptyCommit, skipHooks: true);
            CommitMessage = string.Empty;
            AppendCommitHookLine($"已提交 {hash}");
            CommitHookSummary = $"已提交 {hash}";
            var refreshed = LoadLocalRepository(root);
            StatusMessage = refreshed ? $"已提交 {hash}（提交前校验通过）" : "已提交，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"提交失败：{ex.Message}";
            AppendCommitHookLine($"提交失败：{ex.Message}");
        }
        finally
        {
            IsCommitting = false;
        }
    }

    /// <summary>只跑 hook、不提交：改完信息想先看看校验结果时用。</summary>
    [RelayCommand]
    private async Task RunCommitHooksAsync()
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        await RunCommitHooksCoreAsync(_repositoryRootPath, CommitMessage ?? string.Empty);
    }

    /// <summary>跑三个 hook 并把输出一行行推到浮层；返回是否全过。</summary>
    private async Task<bool> RunCommitHooksCoreAsync(string root, string message)
    {
        if (IsCommitHookRunning)
        {
            return false;
        }

        _commitHookCts?.Dispose();
        _commitHookCts = new CancellationTokenSource();
        var token = _commitHookCts.Token;

        IsCommitHookOpen = true;
        IsCommitHookRunning = true;
        CommitHookOutput = string.Empty;
        CommitHookLogPath = string.Empty;
        CommitHookSummary = $"正在跑提交前校验（超时上限 {CommitHookTimeout} 秒）…";
        StatusMessage = "正在跑提交前校验…";

        GitHookRunResult result;
        try
        {
            result = await Task.Run(
                () => _gitService.RunCommitHooks(root, message, CommitHookTimeout, AppendCommitHookLine, token),
                token);
        }
        catch (OperationCanceledException)
        {
            CommitHookSummary = "校验已终止，暂存区和提交信息都还在。";
            StatusMessage = "校验已终止";
            IsCommitHookRunning = false;
            return false;
        }
        catch (Exception ex)
        {
            CommitHookSummary = $"校验跑不起来：{ex.Message}";
            StatusMessage = $"校验失败：{ex.Message}";
            IsCommitHookRunning = false;
            return false;
        }

        IsCommitHookRunning = false;
        CommitHookLogPath = result.LogPath;
        CommitHookSummary = result.Ok
            ? $"校验通过（{result.Steps.Count} 个 hook，超时上限 {result.TimeoutSeconds} 秒）"
            : result.FailureText.Length > 0 ? result.FailureText : "校验没通过。";
        StatusMessage = result.Ok ? "提交前校验通过" : "提交前校验没通过，提交被拦下";
        return result.Ok;
    }

    /// <summary>hook 输出回调可能在后台线程，统一挪回界面线程再改绑定属性。</summary>
    private void AppendCommitHookLine(string line)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            AppendCommitHookLineCore(line);
            return;
        }

        Dispatcher.UIThread.Post(() => AppendCommitHookLineCore(line));
    }

    private void AppendCommitHookLineCore(string line)
    {
        CommitHookOutput = CommitHookOutput.Length == 0 ? line : CommitHookOutput + "\n" + line;
    }

    [RelayCommand]
    private void CancelCommitHooks()
    {
        _commitHookCts?.Cancel();
        StatusMessage = "正在终止校验…";
    }

    [RelayCommand]
    private void CloseCommitHook()
    {
        if (IsCommitHookRunning)
        {
            _commitHookCts?.Cancel();
        }

        IsCommitHookOpen = false;
    }

    [RelayCommand]
    private async Task CopyCommitHookLogAsync()
    {
        var text = CommitHookOutput;
        if (text.Length == 0)
        {
            return;
        }

        var clipboard = Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow?.Clipboard
            : null;
        if (clipboard is null)
        {
            StatusMessage = "剪贴板拿不到，日志已显示在浮层里，手动复制即可";
            return;
        }

        await clipboard.SetTextAsync(text);
        StatusMessage = "校验日志已复制";
    }

    /// <summary>COMMIT-09 点“撤销这次提交”：先只读判断是否已推送，已推送要二次确认。</summary>
    [RelayCommand]
    private void RequestUndoCommit()
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        GitUndoCommitResult info;
        try
        {
            info = _gitService.ReadUndoCommit(_repositoryRootPath);
        }
        catch (Exception ex)
        {
            StatusMessage = $"撤销前检查失败：{ex.Message}";
            return;
        }

        if (!info.Ok)
        {
            StatusMessage = info.Message;
            return;
        }

        UndoCommitTitle = info.WasPushed ? "撤销已推送的提交？" : "撤销这次提交？";
        UndoCommitActionLabel = info.WasPushed ? "仍然撤销" : "撤销提交";
        UndoCommitHint = info.WasPushed
            ? $"{info.Subject} 已经在 {info.UpstreamName} 上；撤销只改本地，远端那条还在，下次推送会被远端拒绝。确实要撤销就再点一次。等效命令：{info.Command}"
            : $"{info.Subject} → 改动全部退回暂存区，工作区不动。等效命令：{info.Command}";
        IsUndoCommitConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelUndoCommit() => IsUndoCommitConfirmOpen = false;

    [RelayCommand]
    private void ConfirmUndoCommit()
    {
        IsUndoCommitConfirmOpen = false;
        if (_repositoryRootPath.Length == 0)
        {
            return;
        }

        try
        {
            var result = _gitService.UndoLastCommit(_repositoryRootPath);
            StatusMessage = result.Ok ? result.Message : $"撤销失败：{result.Message}";
            if (result.Ok)
            {
                LoadLocalRepository(_repositoryRootPath);
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"撤销失败：{ex.Message}";
        }
    }

    /// <summary>输入框变化：按钮文案跟着变（填了信息是“改写”，空着是“并入”），并给出标题/正文行数。</summary>
    partial void OnCommitMessageChanged(string value)
    {
        var text = (value ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var trimmed = text.TrimEnd('\n');
        HasCommitMessageStat = trimmed.Length > 0;
        AmendLabel = trimmed.Length > 0 ? "改写最后一条提交" : "并入最后一次提交";
        if (!HasCommitMessageStat)
        {
            CommitMessageStatText = string.Empty;
            return;
        }

        var lines = trimmed.Split('\n');
        var subject = lines[0].Trim();
        var bodyLines = lines.Skip(1).SkipWhile(line => line.Trim().Length == 0).ToArray();
        CommitMessageStatText = subject.Length == 0
            ? $"{lines.Length} 行 · 第一行为空，提交会被拒绝"
            : bodyLines.Length == 0
                ? $"标题 {subject.Length} 字 · 单行提交"
                : $"标题 {subject.Length} 字 · 正文 {bodyLines.Length} 行 · 共 {trimmed.Length} 字";
    }

    /// <summary>点“并入/改写最后一条提交”：先做只读检查（有 HEAD、没推向远端），再弹确认框。</summary>
    [RelayCommand]
    private void RequestAmend()
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        var block = _gitService.ReadAmendBlock(_repositoryRootPath);
        if (block.Length > 0)
        {
            StatusMessage = $"不能改写：{block}";
            return;
        }

        var hasMessage = (CommitMessage ?? string.Empty).Trim().Length > 0;
        if (!hasMessage && RepositoryStagedCount == 0)
        {
            StatusMessage = "没有已暂存的文件，也没有新的提交信息：先暂存改动，或在输入框里写新信息。";
            return;
        }

        var last = RepositoryCommits.Count > 0 ? $"{RepositoryCommits[0].ShortHash} {RepositoryCommits[0].Subject}" : "最后一条提交";
        AmendConfirmTitle = hasMessage ? "改写最后一条提交？" : "并入最后一次提交？";
        AmendConfirmHint = hasMessage
            ? $"将用输入框里的信息替换 {last} 的提交信息，并把已暂存内容一并写进这条提交。这会改写本地历史（提交数量不变）。"
            : $"将把已暂存内容并入 {last}，保留原提交信息不变。这会改写本地历史（提交数量不变）。";
        IsAmendConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelAmend() => IsAmendConfirmOpen = false;

    /// <summary>点提交行的「改信息」：读完整提交信息预填，浮层里改完再执行。</summary>
    internal void OpenReword(RepositoryCommitViewModel row)
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        try
        {
            var message = _gitService.ReadCommitMessage(_repositoryRootPath, row.ShortHash);
            RewordTargetHash = row.ShortHash;
            RewordTargetText = $"{row.ShortHash} {row.Subject}";
            RewordMessage = message;
            var position = RepositoryCommits.IndexOf(row) + 1;
            RewordHint = position > 1
                ? $"这是从最新往前的第 {position} 条提交，改完后面的 {position - 1} 条会被重放到改写后的提交上。只改信息，代码内容不动；只允许未推送到上游的提交。"
                : "这是最新一条提交；只改信息，代码内容不动。只允许未推送到上游的提交。";
            IsRewordOpen = true;
            StatusMessage = $"准备改写 {row.ShortHash} 的提交信息";
        }
        catch (Exception ex)
        {
            StatusMessage = $"读取提交信息失败：{ex.Message}";
        }
    }

    partial void OnRewordMessageChanged(string value)
    {
        var text = value ?? string.Empty;
        var lines = text.Length == 0 ? 0 : text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Length;
        var firstLine = text.Replace("\r\n", "\n").Split('\n')[0];
        RewordStatText = $"{lines} 行 · {text.Length} 字";
        CanConfirmReword = !IsRewording && text.Trim().Length > 0 && firstLine.Trim().Length > 0;
    }

    [RelayCommand]
    private void CancelReword()
    {
        IsRewordOpen = false;
        RewordMessage = string.Empty;
        RewordTargetHash = string.Empty;
        RewordTargetText = string.Empty;
        RewordHint = string.Empty;
        RewordStatText = string.Empty;
        CanConfirmReword = false;
    }

    /// <summary>执行改写：只改信息、不动代码；失败由服务层 rebase --abort 回滚。</summary>
    [RelayCommand]
    private void ConfirmReword()
    {
        if (_repositoryRootPath.Length == 0 || RewordTargetHash.Length == 0 || IsRewording || !CanConfirmReword)
        {
            return;
        }

        IsRewording = true;
        CanConfirmReword = false;
        try
        {
            var result = _gitService.RewordCommit(_repositoryRootPath, RewordTargetHash, RewordMessage);
            IsRewordOpen = false;
            RewordMessage = string.Empty;
            RewordTargetHash = string.Empty;
            RewordTargetText = string.Empty;
            RewordHint = string.Empty;
            LoadLocalRepository(_repositoryRootPath);
            StatusMessage = result.Message;
        }
        catch (Exception ex)
        {
            StatusMessage = $"改写提交失败：{ex.Message}";
            RewordHint = ex.Message;
        }
        finally
        {
            IsRewording = false;
            OnRewordMessageChanged(RewordMessage);
        }
    }

    /// <summary>确认改写：信息为空走 --no-edit 保留原文案，有信息则替换。</summary>
    [RelayCommand]
    private void ConfirmAmend()
    {
        IsAmendConfirmOpen = false;
        AmendLastCommit();
    }

    internal void AmendLastCommit()
    {
        if (_repositoryRootPath.Length == 0)
        {
            StatusMessage = "先打开一个本地仓库。";
            return;
        }

        if (IsCommitting)
        {
            return;
        }

        var replaceMessage = (CommitMessage ?? string.Empty).Trim().Length > 0;
        var before = RepositoryCommits.Count > 0 ? RepositoryCommits[0].ShortHash : string.Empty;
        IsCommitting = true;
        try
        {
            var hash = _gitService.CommitStaged(_repositoryRootPath, replaceMessage ? CommitMessage : string.Empty, true);
            if (replaceMessage)
            {
                CommitMessage = string.Empty;
            }

            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? replaceMessage
                    ? $"已改写提交 {before} → {hash}（信息已替换，数量不变）"
                    : $"已并入最后一次提交：{before} → {hash}（原信息不变）"
                : "已改写提交，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"改写失败：{ex.Message}";
        }
        finally
        {
            IsCommitting = false;
        }
    }

    /// <summary>重读合并现场：有 MERGE_HEAD 才显示冲突面板；冲突清零后“完成合并”才可点。</summary>
    private void RefreshMergeState()
    {
        MergeConflicts.Clear();
        if (_repositoryRootPath.Length == 0)
        {
            HasMergeConflict = false;
            CanCompleteMerge = false;
            MergeConflictText = string.Empty;
            MergeTargetText = string.Empty;
            return;
        }

        LocalGitService.GitMergeState state;
        try
        {
            state = _gitService.ReadMergeState(_repositoryRootPath);
        }
        catch (Exception ex)
        {
            HasMergeConflict = false;
            CanCompleteMerge = false;
            MergeConflictText = string.Empty;
            MergeTargetText = string.Empty;
            RepositoryStateText = ex.Message;
            return;
        }

        HasMergeConflict = state.InProgress;
        CanCompleteMerge = state.InProgress && state.Conflicts.Count == 0;
        if (!state.InProgress)
        {
            MergeConflictText = string.Empty;
            MergeTargetText = string.Empty;
            return;
        }

        MergeConflictText = state.Conflicts.Count == 0
            ? "合并进行中 · 冲突已全部解决"
            : $"合并进行中 · {state.Conflicts.Count} 个冲突文件";
        MergeTargetText = $"被合入 {state.MergeHeadShort} · 解决完后点“完成合并”";
        foreach (var file in state.Conflicts)
        {
            MergeConflicts.Add(new ConflictFileViewModel(file, PreviewConflict, ResolveConflict));
        }
    }

    /// <summary>看冲突：只读展示 base / 我的 / 对方的整份内容，不做自动合并猜测。</summary>
    private void PreviewConflict(ConflictFileViewModel row)
    {
        if (_repositoryRootPath.Length == 0)
        {
            return;
        }

        try
        {
            var preview = _gitService.ReadConflictPreview(_repositoryRootPath, row.Path);
            ConflictPreviewTitle = $"冲突 {preview.Path}";
            ConflictOursText = preview.Ours.Length == 0 ? "（这一侧没有内容）" : preview.Ours;
            ConflictBaseText = preview.Base.Length == 0 ? "（没有共同祖先版本，通常是两端各自新增）" : preview.Base;
            ConflictTheirsText = preview.Theirs.Length == 0 ? "（这一侧没有内容）" : preview.Theirs;
            HasConflictBase = preview.HasBase;
            _conflictOursRaw = preview.Ours;
            _conflictTheirsRaw = preview.Theirs;
            ConflictEditTargetPath = preview.Path;

            // 默认拿工作区里带标记的合并文件：这才是真正要处理的内容，逐块选边也才有对象。
            var noteText = preview.Truncated ? "三方内容过长，已截断显示。" : string.Empty;
            var merged = string.Empty;
            try
            {
                var mergedFile = _gitService.ReadConflictMerged(_repositoryRootPath, row.Path);
                merged = mergedFile.Text;
                if (mergedFile.Truncated)
                {
                    noteText += "合并文件过长，编辑器只载入前半部分。";
                }
            }
            catch (Exception mergeEx)
            {
                noteText += $"取合并文件失败（{mergeEx.Message}），先按“我的”整份载入。";
            }

            ConflictPreviewNote = noteText;
            ConflictEditText = merged.Contains("<<<<<<<", StringComparison.Ordinal) ? merged : preview.Ours;
            CanSaveConflictEdit = true;
            HasConflictSaveBlocked = false;
            ConflictSaveBlockedText = string.Empty;
            IsConflictPreviewOpen = true;
            StatusMessage = $"已打开冲突 {preview.Path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"读取冲突失败：{ex.Message}";
        }
    }

    /// <summary>正文里是否还残留 Git 冲突标记（三个标记符号任一即可）。</summary>
    private static bool HasConflictMarkerText(string text) =>
        text.Contains("<<<<<<<", StringComparison.Ordinal)
        || text.Contains("=======", StringComparison.Ordinal)
        || text.Contains(">>>>>>>", StringComparison.Ordinal);

    /// <summary>编辑器统计：行数 + 字符数 + 残留标记状态；有标记时保存会被拦下（不是只提示）。</summary>
    partial void OnConflictEditTextChanged(string value)
    {
        var text = value ?? string.Empty;
        var lines = text.Length == 0 ? 0 : text.TrimEnd('\n').Split('\n').Length;
        var blocks = LocalGitService.ParseConflictBlocks(text);
        ConflictEditStatText = blocks.Count > 0
            ? $"{lines} 行 · {text.Length} 字 · 还残留 {blocks.Count} 处冲突标记，保存会被拦下"
            : HasConflictMarkerText(text)
                ? $"{lines} 行 · {text.Length} 字 · 还残留冲突标记（认不出完整块），保存会被拦下"
                : $"{lines} 行 · {text.Length} 字";
        if (blocks.Count == 0 && !HasConflictMarkerText(text))
        {
            HasConflictSaveBlocked = false;
            ConflictSaveBlockedText = string.Empty;
        }

        RefreshConflictBlocks(text, blocks);
    }

    /// <summary>从正文里重新认冲突块；块数变化会顺带更新统计行上方的提示。</summary>
    private void RefreshConflictBlocks(string text, IReadOnlyList<LocalGitService.GitConflictBlock> blocks)
    {
        ConflictBlocks.Clear();
        foreach (var block in blocks)
        {
            ConflictBlocks.Add(new ConflictBlockViewModel(block.Index, block.Ours, block.Theirs, ApplyConflictBlock));
        }

        ConflictBlockHint = ConflictBlocks.Count > 0
            ? $"还有 {ConflictBlocks.Count} 处要选边（选完才没有标记）"
            : HasConflictMarkerText(text)
                ? "有冲突标记但认不出完整块（标记被改坏了？）"
                : "正文里已经没有冲突标记了";
        HasConflictBlocks = ConflictBlocks.Count > 0;
    }

    /// <summary>把某一处冲突块替换成选中的那一侧；坐标按当前正文重新解析，避免手改后错位。</summary>
    private void ApplyConflictBlock(ConflictBlockViewModel block, bool useOurs)
    {
        var text = ConflictEditText ?? string.Empty;
        var target = LocalGitService.ParseConflictBlocks(text)
            .FirstOrDefault(item => item.Index == block.Index);
        if (target is null)
        {
            StatusMessage = "这处冲突块已经不在正文里了，先刷新预览";
            return;
        }

        var replacement = (useOurs ? target.Ours : target.Theirs) + "\n";
        ConflictEditText = string.Concat(text.AsSpan(0, target.Start), replacement, text.AsSpan(target.Start + target.Length));
        StatusMessage = $"第 {target.Index} 处已选“{(useOurs ? "我的" : "对方的")}”";
    }

    /// <summary>所有冲突块一次全选同一侧：只替换标记区，块外的公共内容原样保留。</summary>
    private void ApplyAllConflictBlocks(bool useOurs)
    {
        var text = ConflictEditText ?? string.Empty;
        var blocks = LocalGitService.ParseConflictBlocks(text);
        if (blocks.Count == 0)
        {
            StatusMessage = "正文里没有冲突块可以选边";
            return;
        }

        var builder = new StringBuilder(text.Length);
        var cursor = 0;
        foreach (var block in blocks)
        {
            builder.Append(text, cursor, block.Start - cursor);
            builder.Append(useOurs ? block.Ours : block.Theirs);
            builder.Append('\n');
            cursor = block.Start + block.Length;
        }

        builder.Append(text, cursor, text.Length - cursor);
        ConflictEditText = builder.ToString();
        StatusMessage = $"已把 {blocks.Count} 处冲突块全部选为“{(useOurs ? "我的" : "对方的")}”（块外内容原样保留）";
    }

    [RelayCommand]
    private void ConflictBlocksAllOurs() => ApplyAllConflictBlocks(true);

    [RelayCommand]
    private void ConflictBlocksAllTheirs() => ApplyAllConflictBlocks(false);

    [RelayCommand]
    private void FillConflictOurs()
    {
        ConflictEditText = _conflictOursRaw;
        StatusMessage = "已把“我的”内容填进解决结果";
    }

    [RelayCommand]
    private void FillConflictTheirs()
    {
        ConflictEditText = _conflictTheirsRaw;
        StatusMessage = "已把“对方的”内容填进解决结果";
    }

    /// <summary>保存解决结果：写文件 + git add 标记已解决，然后关掉预览、刷新冲突清单。</summary>
    [RelayCommand]
    private void SaveConflictEdit()
    {
        if (_repositoryRootPath.Length == 0 || ConflictEditTargetPath.Length == 0)
        {
            return;
        }

        try
        {
            // 保存前硬拦：正文里还有冲突标记就绝不写盘，否则会把标记 add 进索引、当成“已解决”。
            var pending = ConflictEditText ?? string.Empty;
            var pendingBlocks = LocalGitService.ParseConflictBlocks(pending);
            if (pendingBlocks.Count > 0 || HasConflictMarkerText(pending))
            {
                ConflictSaveBlockedText = pendingBlocks.Count > 0
                    ? $"还有 {pendingBlocks.Count} 处冲突块没选边（正文里残留冲突标记），先选完或手动删掉标记再保存"
                    : "正文里残留冲突标记但认不出完整块，先手动删掉标记再保存";
                HasConflictSaveBlocked = true;
                StatusMessage = ConflictSaveBlockedText;
                return;
            }

            _gitService.ResolveConflictWithContent(_repositoryRootPath, ConflictEditTargetPath, ConflictEditText);
            var path = ConflictEditTargetPath;
            var lines = ConflictEditText.Length == 0 ? 0 : ConflictEditText.TrimEnd('\n').Split('\n').Length;
            IsConflictPreviewOpen = false;
            ConflictBlocks.Clear();
            ConflictBlockHint = string.Empty;
            HasConflictBlocks = false;
            HasConflictSaveBlocked = false;
            ConflictSaveBlockedText = string.Empty;
            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? $"已用编辑后的内容解决 {path}（{lines} 行）"
                : $"已解决 {path}，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存冲突解决失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void CloseConflictPreview()
    {
        IsConflictPreviewOpen = false;
        CanSaveConflictEdit = false;
        ConflictEditText = string.Empty;
        ConflictEditTargetPath = string.Empty;
        ConflictBlocks.Clear();
        ConflictBlockHint = string.Empty;
        HasConflictBlocks = false;
        HasConflictSaveBlocked = false;
        ConflictSaveBlockedText = string.Empty;
    }

    /// <summary>整份文件用某一侧解决：覆盖工作区 + 标记已解决，然后重读冲突清单。</summary>
    private void ResolveConflict(ConflictFileViewModel row, bool useOurs)
    {
        if (_repositoryRootPath.Length == 0 || IsMergeBusy)
        {
            return;
        }

        IsMergeBusy = true;
        try
        {
            _gitService.ResolveConflictWithSide(_repositoryRootPath, row.Path, useOurs);
            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? $"已用{(useOurs ? "本地" : "远端")}内容解决 {row.Path}"
                : $"已解决 {row.Path}，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"解决冲突失败：{ex.Message}";
        }
        finally
        {
            IsMergeBusy = false;
        }
    }

    /// <summary>完成合并：只在冲突清零后可用，提交信息沿用 git 预置的合并信息。</summary>
    [RelayCommand]
    private void CompleteMergeNow()
    {
        if (_repositoryRootPath.Length == 0 || !CanCompleteMerge || IsMergeBusy)
        {
            return;
        }

        IsMergeBusy = true;
        try
        {
            var hash = _gitService.CompleteMerge(_repositoryRootPath);
            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? $"已完成合并 {hash}，仓库已刷新"
                : "已完成合并，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"完成合并失败：{ex.Message}";
        }
        finally
        {
            IsMergeBusy = false;
        }
    }

    /// <summary>放弃合并是破坏性的：先弹确认框，确认后才 merge --abort。</summary>
    [RelayCommand]
    private void RequestAbortMerge()
    {
        if (!HasMergeConflict)
        {
            return;
        }

        IsAbortMergeConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelAbortMerge() => IsAbortMergeConfirmOpen = false;

    [RelayCommand]
    private void ConfirmAbortMerge()
    {
        IsAbortMergeConfirmOpen = false;
        if (_repositoryRootPath.Length == 0)
        {
            return;
        }

        try
        {
            _gitService.AbortMerge(_repositoryRootPath);
            var refreshed = LoadLocalRepository(_repositoryRootPath);
            StatusMessage = refreshed
                ? "已放弃合并，仓库回到拉取前"
                : "已放弃合并，但刷新仓库失败";
        }
        catch (Exception ex)
        {
            StatusMessage = $"放弃合并失败：{ex.Message}";
        }
    }

    // ── 从零开始：新建本地仓库 / 克隆远端 / 最近打开 ──

    /// <summary>入口按钮文案：面板收起时是“新建 / 克隆”，展开后变成“收起”。</summary>
    public string CreateToggleLabel => IsCreatePanelOpen ? "收起" : "新建 / 克隆";

    partial void OnIsCreatePanelOpenChanged(bool value) => OnPropertyChanged(nameof(CreateToggleLabel));

    /// <summary>展开或收起“从零开始”面板；展开时补齐默认目录，不覆盖用户已经填过的值。</summary>
    [RelayCommand]
    private void InitHere()
    {
        // 「不是仓库，是否在此初始化」：把当前填的路径拆成 父目录 + 目录名，直接铺进新建区，不让人再抄一遍。
        var target = _lastDiagnosis?.RealPath ?? RepositoryPath.Trim();
        if (target.Length == 0)
        {
            return;
        }

        var full = target.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var parent = Path.GetDirectoryName(full);
        var name = Path.GetFileName(full);
        if (!string.IsNullOrEmpty(parent))
        {
            CreateRepositoryParent = parent;
        }

        if (!string.IsNullOrEmpty(name))
        {
            CreateRepositoryName = name;
        }

        IsCreatePanelOpen = true;
        CreateStatusText = $"就在这里新建：{target}。git init 只写 .git，不动已有文件。";
    }

    /// <summary>维修命令要让用户整条复制走，所以只放剪贴板，不在界面上做二次解释。</summary>
    [RelayCommand]
    private async Task CopyFixCommandAsync()
    {
        if (RepositoryFixCommand.Length == 0)
        {
            return;
        }

        var clipboard = Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow?.Clipboard
            : null;
        if (clipboard is null)
        {
            StatusMessage = "剪贴板拿不到，命令已显示在下面，手动复制即可";
            return;
        }

        await clipboard.SetTextAsync(RepositoryFixCommand);
        StatusMessage = "修复命令已复制，粘到终端执行即可";
    }

    [RelayCommand]
    private void OpenRepositoryDiagnosis()
    {
        var root = _lastDiagnosis?.RealPath ?? RepositoryPath.Trim();
        RepositoryDiagnosisTitle = "仓库诊断";
        try
        {
            RepositoryDiagnosisText = _gitService.SummarizeCorruption(root);
        }
        catch (Exception ex)
        {
            RepositoryDiagnosisText = $"连诊断都跑不起来：{ex.Message}";
        }

        IsRepositoryDiagnosisOpen = true;
    }

    [RelayCommand]
    private void CloseRepositoryDiagnosis() => IsRepositoryDiagnosisOpen = false;

    [RelayCommand]
    private void ToggleCreatePanel()
    {
        IsCreatePanelOpen = !IsCreatePanelOpen;
        if (!IsCreatePanelOpen)
        {
            return;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (CreateRepositoryParent.Trim().Length == 0)
        {
            CreateRepositoryParent = Path.Combine(home, "source");
        }

        if (CloneParent.Trim().Length == 0)
        {
            CloneParent = CreateRepositoryParent;
        }

        if (CreateStatusText.Length == 0)
        {
            CreateStatusText = "新建只跑 git init；克隆只拉这一份，失败不动本机已有仓库。";
        }
    }

    [RelayCommand]
    private async Task CreateRepositoryAsync()
    {
        if (IsCreatingRepository)
        {
            return;
        }

        var parent = CreateRepositoryParent.Trim();
        var name = CreateRepositoryName.Trim();
        if (parent.Length == 0)
        {
            CreateStatusText = "先填放在哪个目录。";
            return;
        }

        if (name.Length == 0)
        {
            CreateStatusText = "先填仓库目录名。";
            return;
        }

        IsCreatingRepository = true;
        CreateStatusText = "正在 git init…";
        try
        {
            var target = Path.Combine(parent, name);
            var root = await Task.Run(() => _gitService.Init(target));
            CreateStatusText = $"已初始化 {root}";
            OpenRepositoryFromPath(root);
            IsCreatePanelOpen = false;
        }
        catch (Exception ex)
        {
            CreateStatusText = ex.Message;
        }
        finally
        {
            IsCreatingRepository = false;
        }
    }

    [RelayCommand]
    private async Task CloneRepositoryAsync()
    {
        if (IsCreatingRepository)
        {
            return;
        }

        var parent = CloneParent.Trim();
        var url = CloneUrl.Trim();
        if (parent.Length == 0)
        {
            CreateStatusText = "先填克隆到哪个目录。";
            return;
        }

        if (url.Length == 0)
        {
            CreateStatusText = "先填仓库地址。";
            return;
        }

        IsCreatingRepository = true;
        CreateStatusText = "正在克隆，远端握手可能要几十秒…";
        try
        {
            var folder = CloneFolderName.Trim();
            var root = await Task.Run(() => _gitService.Clone(parent, url, folder));
            CreateStatusText = $"已克隆到 {root}";
            CloneFolderName = string.Empty;
            OpenRepositoryFromPath(root);
            IsCreatePanelOpen = false;
        }
        catch (Exception ex)
        {
            CreateStatusText = ex.Message;
        }
        finally
        {
            IsCreatingRepository = false;
        }
    }

    /// <summary>打开一个已知路径（新建 / 克隆 / 最近仓库共用）：填进输入框，再走同一套只读读取。</summary>
    public bool OpenRepositoryFromPath(string path)
    {
        RepositoryPath = path;
        return LoadLocalRepository(path);
    }

    /// <summary>从最近清单里删掉一条；文件本身不动。</summary>
    public void ForgetRecent(string path) => ApplyRecent(_recentStore.Remove(path));

    /// <summary>
    /// 路径失效后重新定位：先记住这条旧记录，等用户把上面的路径改成新位置并打开成功，
    /// 就用新路径替换掉旧条目，而不是又添一条——清单里不该留一个永远打不开的死条目。
    /// </summary>
    public void RelinkRecent(string path)
    {
        _pendingRelinkPath = path;
        RepositoryPath = path;
        StatusMessage = $"把这个仓库指到新位置：上面改成新路径后点「打开」，会替换这条记录";
    }

    private void RememberRepository(string rootPath)
    {
        if (_pendingRelinkPath.Length > 0)
        {
            var from = _pendingRelinkPath;
            _pendingRelinkPath = string.Empty;
            ApplyRecent(_recentStore.Replace(from, rootPath));
            StatusMessage = $"已把旧记录指到 {rootPath}";
            return;
        }

        ApplyRecent(_recentStore.Add(rootPath));
    }

    private void ApplyRecent(IReadOnlyList<RecentRepositoryRecord> records)
    {
        RecentRepositories.Clear();
        foreach (var record in records)
        {
            RecentRepositories.Add(new RecentRepositoryViewModel(
                record.Path,
                record.LastOpenedAt,
                candidate => OpenRepositoryFromPath(candidate),
                candidate => ForgetRecent(candidate),
                candidate => RelinkRecent(candidate)));
        }

        HasRecentRepositories = RecentRepositories.Count > 0;
        FillRecentStatuses();
    }

    /// <summary>
    /// 分支与同步状态在线程池里慢慢补：清单先出来，状态到了再逐行回写。
    /// 读不出来就写"状态未知"，绝不让它挡住清单显示。
    /// </summary>
    private void FillRecentStatuses()
    {
        var token = ++_recentStatusToken;
        var targets = RecentRepositories.Where(row => !row.IsMissing).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                foreach (var row in targets)
                {
                    var text = DescribeRecentRepository(row.Path);
                    if (token != _recentStatusToken)
                    {
                        return;
                    }

                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (token == _recentStatusToken)
                        {
                            row.StatusText = text;
                        }
                    });
                }
            }
            catch (Exception)
            {
                // 后台补状态失败不影响清单本身；行上保留"读状态中…/状态未知"。
            }
        });
    }

    private string DescribeRecentRepository(string path)
    {
        try
        {
            var snapshot = _gitService.Read(path, 1);
            var push = _gitService.ReadPushStatus(path);
            var sync = push.HasUpstream ? $"领先 {push.Ahead} · 落后 {push.Behind}" : "没有上游";
            var changes = snapshot.ChangedCount + snapshot.UntrackedCount;
            return $"{snapshot.Branch} · {sync} · {(changes == 0 ? "没有改动" : $"{changes} 处改动")}";
        }
        catch (Exception ex)
        {
            return $"状态未知：{ex.Message}";
        }
    }

    /// <summary>同步把最近清单的状态刷一遍；正常加载走后台版本，这里给刷新动作和自检用。</summary>
    public void RefreshRecentStatuses()
    {
        foreach (var row in RecentRepositories.Where(row => !row.IsMissing))
        {
            row.StatusText = DescribeRecentRepository(row.Path);
        }
    }

    /// <summary>
    /// 打开/刷新本地仓库：只读读分支、HEAD、工作区改动与最近提交，失败时把 git 的原文显示在卡片里。
    /// 这一步不依赖服务端，未登录也能用。返回是否刷新成功；pathOverride 用于暂存后按同一仓库刷新。
    /// </summary>
    private bool LoadLocalRepository(string? pathOverride = null)
    {
        HasRepository = false;
        HasRepositoryError = false;
        RepositoryError = string.Empty;
        RepositoryBranchText = string.Empty;
        RepositoryStateText = string.Empty;
        RepositorySummaryText = string.Empty;
        RepositoryRootText = string.Empty;
        RepositoryFilesText = string.Empty;
        HasRepositoryFiles = false;
        RepositoryStagedCount = 0;
        RepositoryStagedText = string.Empty;
        IsDiscardConfirmOpen = false;
        DiscardTargetPath = string.Empty;
        DiscardTargetCode = string.Empty;
        DiscardTargetIsRename = false;
        DiscardTargetIsWorktreeRename = false;
        DiscardConfirmText = string.Empty;
        IsDiscardAllConfirmOpen = false;
        DiscardAllConfirmText = string.Empty;
        DiscardAllFilesText = string.Empty;
        HasDiscardableFiles = false;
        _repositoryRootPath = string.Empty;
        _suppressBranchChange = true;
        RepositoryBranches.Clear();
        SelectedBranch = string.Empty;
        HasBranchChoices = false;
        _suppressBranchChange = false;
        RepositoryRemotes.Clear();
        HasRemotes = false;
        RepositoryRemotesText = string.Empty;
        _pushStatus = new LocalGitService.GitPushStatus(string.Empty, string.Empty, string.Empty, string.Empty, 0, 0);
        PushStatusText = string.Empty;
        PushHintText = string.Empty;
        CanPush = false;
        IsPushConfirmOpen = false;
        CanForcePush = false;
        IsForcePushConfirmOpen = false;
        CanPull = false;
        IsPullConfirmOpen = false;
        CanAmend = false;
        IsAmendConfirmOpen = false;
        CommitPreflightText = string.Empty;
        CommitPreflightHasConflict = false;
        IsRewordOpen = false;
        CanConfirmReword = false;
        HasMergeConflict = false;
        CanCompleteMerge = false;
        MergeConflictText = string.Empty;
        MergeTargetText = string.Empty;
        MergeConflicts.Clear();
        IsConflictPreviewOpen = false;
        IsAbortMergeConfirmOpen = false;
        CanSaveConflictEdit = false;
        ConflictEditText = string.Empty;
        ConflictEditTargetPath = string.Empty;
        ConflictEditStatText = string.Empty;
        ConflictBlocks.Clear();
        ConflictBlockHint = string.Empty;
        HasConflictBlocks = false;
        CloseCommitDetail();
        RepositoryFiles.Clear();
        RepositoryCommits.Clear();

        var path = (pathOverride ?? RepositoryPath).Trim();
        _lastDiagnosis = null;
        NotifyDiagnosisChanged();
        _openReadFailed = false;
        RepositoryOpenIssue = string.Empty;
        RepositoryOpenIssuePath = string.Empty;
        RepositoryFixCommand = string.Empty;
        IsRepositoryReadOnly = false;
        IsRepositoryDiagnosisOpen = false;

        // 先体检再读：路径形态、在不在、是不是仓库、git 认不认，各有各的说法，不能一律「打开失败」。
        var diagnosis = _gitService.Diagnose(path);
        _lastDiagnosis = diagnosis;
        NotifyDiagnosisChanged();
        if (!diagnosis.Ok)
        {
            HasRepositoryError = true;
            RepositoryError = diagnosis.Message;
            RepositoryOpenIssue = diagnosis.Message;
            RepositoryOpenIssuePath = diagnosis.RealPath.Length > 0 ? diagnosis.RealPath : diagnosis.InputPath;
            RepositoryFixCommand = diagnosis.FixCommand;
            IsRepositoryReadOnly = diagnosis.ReadOnly;
            StatusMessage = diagnosis.Kind switch
            {
                LocalGitService.GitOpenFailure.EmptyPath => "还没填仓库路径",
                LocalGitService.GitOpenFailure.RelativePath => "只能打开绝对路径",
                LocalGitService.GitOpenFailure.NotFound => "这个路径不存在",
                LocalGitService.GitOpenFailure.NotRepository => "这里不是仓库",
                LocalGitService.GitOpenFailure.PermissionDenied => "没有权限读这个目录",
                LocalGitService.GitOpenFailure.UnsafeDirectory => "git 因仓库归属拒绝打开",
                LocalGitService.GitOpenFailure.Corrupt => "仓库数据损坏，已进诊断入口",
                _ => "本地仓库打开失败"
            };
            return false;
        }

        // 能打开但写不进去：照常读，同时把只读原因挂在仓库卡上，别让人以为改了。
        if (diagnosis.ReadOnly)
        {
            RepositoryOpenIssue = diagnosis.Message;
            RepositoryOpenIssuePath = diagnosis.RealPath.Length > 0 ? diagnosis.RealPath : diagnosis.InputPath;
        }

        try
        {
            var snapshot = _gitService.Read(path, 5);

            RepositoryBranchText = snapshot.IsDetached
                ? $"游离 HEAD · {snapshot.HeadShortHash}"
                : snapshot.Branch;
            RepositoryStateText = snapshot.ChangedCount == 0 && snapshot.UntrackedCount == 0
                ? "工作区干净"
                : $"{snapshot.ChangedCount} 处改动 · {snapshot.UntrackedCount} 个未跟踪";
            RepositorySummaryText = snapshot.Commits.Count == 0
                ? "仓库还没有提交"
                : $"HEAD {snapshot.HeadShortHash} · 最近 {snapshot.Commits.Count} 次提交";
            RepositoryRootText = $"仓库根 {snapshot.RootPath}";
            _repositoryRootPath = snapshot.RootPath;
            _logger.Info(
                $"打开仓库 {snapshot.RootPath}（分支 {snapshot.Branch}，HEAD {snapshot.HeadShortHash}，改动 {snapshot.ChangedCount}，未跟踪 {snapshot.UntrackedCount}）");
            RepositoryStagedCount = snapshot.StagedCount;
            RepositoryStagedText = snapshot.StagedCount == 0
                ? "没有已暂存的文件"
                : $"已暂存 {snapshot.StagedCount} 个文件，可提交";
            RefreshCommitPreflight();
            RefreshRebaseState();

            try
            {
                var branches = _gitService.ReadBranches(snapshot.RootPath);
                _suppressBranchChange = true;
                RepositoryBranches.Clear();
                foreach (var branch in branches)
                {
                    RepositoryBranches.Add(branch);
                }

                SelectedBranch = branches.Contains(snapshot.Branch, StringComparer.Ordinal) ? snapshot.Branch : string.Empty;
                HasBranchChoices = branches.Count > 1 && !snapshot.IsDetached;
                _suppressBranchChange = false;
            }
            catch (Exception ex)
            {
                _suppressBranchChange = false;
                HasBranchChoices = false;
                RepositoryError = $"读取分支列表失败：{ex.Message}";
            }

            try
            {
                var remotes = _gitService.ReadRemotes(snapshot.RootPath);
                RepositoryRemotes.Clear();
                foreach (var remote in remotes)
                {
                    RepositoryRemotes.Add(new RemoteViewModel(remote, ProbeRemote, FetchRemote, OpenCredentialsForRemote, RetryFetch, OpenDiagnosticsForRemote));
                }

                HasRemotes = remotes.Count > 0;
                RepositoryRemotesText = remotes.Count == 0
                    ? "本地配置里还没有远端 · git remote add origin <url>"
                    : $"远端 {remotes.Count} 个 · 测试连接只读，不改仓库";
            }
            catch (Exception ex)
            {
                HasRemotes = false;
                RepositoryRemotesText = $"读取远端失败：{ex.Message}";
            }
            try
            {
                _pushStatus = _gitService.ReadPushStatus(snapshot.RootPath);
                PushStatusText = _pushStatus.HasUpstream
                    ? $"{_pushStatus.Upstream} · 领先 {_pushStatus.Ahead} · 落后 {_pushStatus.Behind}"
                    : "当前分支没有上游分支";
                PushHintText = DescribePushHint();
                CanPush = _pushStatus.CanPush && !IsPushing;
                CanForcePush = _pushStatus.CanForcePush && !IsPushing && !IsForcePushing;
                CanPull = _pushStatus.HasUpstream && _pushStatus.Behind > 0 && !IsPulling;
            }
            catch (Exception ex)
            {
                PushStatusText = $"读取上游失败：{ex.Message}";
                PushHintText = string.Empty;
                _pushStatus = new LocalGitService.GitPushStatus(string.Empty, string.Empty, string.Empty, string.Empty, 0, 0);
                CanPush = false;
                CanForcePush = false;
            }

            RepositoryFilesText = snapshot.Files.Count == 0
                ? string.Empty
                : $"改动文件 {snapshot.Files.Count} 个 · 点文件名看差异";
            foreach (var file in snapshot.Files)
            {
                RepositoryFiles.Add(new RepositoryFileViewModel(
                    file, OpenWorkingDiff, StageRepositoryFile, UnstageRepositoryFile, RequestDiscard, RequestRestoreRename));
            }

            HasRepositoryFiles = snapshot.Files.Count > 0;
            HasDiscardableFiles = RepositoryFiles.Any(file => file.ShowDiscard);

            _commitSelectionOrder.Clear();

            // 只有还没推送到上游的提交才给「改信息」入口；没上游时一条都不给（改写会重写已发布的历史）。
            var rewordableCount = _pushStatus.HasUpstream ? _pushStatus.Ahead : 0;
            for (var commitIndex = 0; commitIndex < snapshot.Commits.Count; commitIndex++)
            {
                var commit = snapshot.Commits[commitIndex];
                var reword = commitIndex < rewordableCount ? new Action<RepositoryCommitViewModel>(OpenReword) : null;
                RepositoryCommits.Add(new RepositoryCommitViewModel(commit, OpenCommitDetail, OnCommitSelectionChanged, reword));
            }
            RefreshCommitSelectionState();
            CanAmend = RepositoryCommits.Count > 0;
            RefreshMergeState();

            HasRepository = true;
            RememberRepository(snapshot.RootPath);
            StatusMessage = $"已打开本地仓库 {snapshot.Branch}";
            return true;
        }
        catch (Exception ex)
        {
            HasRepositoryError = true;
            RepositoryError = ex.Message;
            _openReadFailed = true;
            RepositoryOpenIssue = $"体检过了，但真读这个仓库时失败：{ex.Message}";
            RepositoryOpenIssuePath = _lastDiagnosis?.RealPath ?? path;
            StatusMessage = "本地仓库打开失败";
            return false;
        }
    }

    /// <summary>测试远端连接：只读 `ls-remote`，放到线程池跑，握手慢也不卡界面。</summary>
    private void ProbeRemote(RemoteViewModel row)
    {
        if (_repositoryRootPath.Length == 0 || row.IsProbing)
        {
            return;
        }

        _ = ProbeRemoteAsync(row);
    }

    public async Task<LocalGitService.GitRemoteProbe> ProbeRemoteAsync(RemoteViewModel row)
    {
        row.IsProbing = true;
        try
        {
            var root = _repositoryRootPath;
            var probe = await Task.Run(() => _gitService.TestRemote(root, row.Name));
            ApplyRemoteProbe(row, probe);
            return probe;
        }
        catch (Exception ex)
        {
            var probe = new LocalGitService.GitRemoteProbe(false, 0, $"探测失败：{ex.Message}");
            ApplyRemoteProbe(row, probe);
            return probe;
        }
        finally
        {
            row.IsProbing = false;
        }
    }

    /// <summary>同步版：自检直接在渲染线程调用；本地 bare 仓库握手是毫秒级，不会卡住。</summary>
    public LocalGitService.GitRemoteProbe ProbeRemoteNow(RemoteViewModel row)
    {
        LocalGitService.GitRemoteProbe probe;
        try
        {
            probe = _gitService.TestRemote(_repositoryRootPath, row.Name);
        }
        catch (Exception ex)
        {
            probe = new LocalGitService.GitRemoteProbe(false, 0, $"探测失败：{ex.Message}");
        }

        ApplyRemoteProbe(row, probe);
        return probe;
    }

    /// <summary>抓取远端：只更新远端跟踪分支，不动本地分支与工作区。</summary>
    private void FetchRemote(RemoteViewModel row)
    {
        if (_repositoryRootPath.Length == 0 || row.IsBusy)
        {
            return;
        }

        _ = FetchRemoteAsync(row);
    }

    public async Task<LocalGitService.GitFetchResult> FetchRemoteAsync(RemoteViewModel row)
    {
        row.IsFetching = true;
        try
        {
            var root = _repositoryRootPath;
            var result = await Task.Run(() => _gitService.FetchRemote(root, row.Name));
            ApplyRemoteFetch(row, result);
            return result;
        }
        catch (Exception ex)
        {
            var result = new LocalGitService.GitFetchResult(false, 0, $"抓取失败：{ex.Message}");
            ApplyRemoteFetch(row, result);
            return result;
        }
        finally
        {
            row.IsFetching = false;
        }
    }

    /// <summary>同步版：自检用，本地 bare 仓库毫秒级。</summary>
    public LocalGitService.GitFetchResult FetchRemoteNow(RemoteViewModel row)
    {
        LocalGitService.GitFetchResult result;
        try
        {
            result = _gitService.FetchRemote(_repositoryRootPath, row.Name);
        }
        catch (Exception ex)
        {
            result = new LocalGitService.GitFetchResult(false, 0, $"抓取失败：{ex.Message}");
        }

        ApplyRemoteFetch(row, result);
        return result;
    }

    private string DescribePushHint()
    {
        if (!_pushStatus.HasUpstream)
        {
            return $"先建立跟踪：git push -u <remote> {_pushStatus.Branch}";
        }

        if (_pushStatus.Behind > 0)
        {
            return _pushStatus.Ahead > 0
                ? $"分叉：领先 {_pushStatus.Ahead} · 落后 {_pushStatus.Behind}，普通推送会被拒；改写过度时可用“安全强制推送”"
                : $"落后 {_pushStatus.Behind} 个，先抓取并合并";
        }

        return _pushStatus.Ahead == 0 ? "没有待推送的提交" : $"将推送 {_pushStatus.Ahead} 个提交 · 不 force";
    }

    /// <summary>点“推送”：先弹确认框，确认后才真正发。</summary>
    [RelayCommand]
    private void RequestPush()
    {
        if (!CanPush || IsPushing)
        {
            return;
        }

        PushConfirmTitle = $"推送到 {_pushStatus.Upstream}？";
        PushConfirmHint = $"将把 {_pushStatus.Ahead} 个提交推上去。推送会改动远端，本工具不会 force，失败即停。";
        IsPushConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelPush() => IsPushConfirmOpen = false;

    [RelayCommand]
    private void ConfirmPush()
    {
        IsPushConfirmOpen = false;
        _ = PushRepositoryAsync();
    }

    /// <summary>真正推送：后台线程跑，成功后重读仓库把“领先”归零。</summary>
    public async Task<LocalGitService.GitPushResult> PushRepositoryAsync()
    {
        IsPushing = true;
        try
        {
            var root = _repositoryRootPath;
            var result = await Task.Run(() => _gitService.Push(root));
            if (result.Ok)
            {
                LoadLocalRepository();
                StatusMessage = result.Message;
            }
            else
            {
                PushHintText = result.Message;
                StatusMessage = result.Message;
            }

            return result;
        }
        catch (Exception ex)
        {
            PushHintText = $"推送失败：{ex.Message}";
            StatusMessage = $"推送失败：{ex.Message}";
            return new LocalGitService.GitPushResult(false, 0, PushHintText);
        }
        finally
        {
            IsPushing = false;
            CanPush = _pushStatus.CanPush;
        }
    }

    /// <summary>同步版：自检用，本地 bare 仓库毫秒级。</summary>
    public LocalGitService.GitPushResult PushNow()
    {
        LocalGitService.GitPushResult result;
        try
        {
            result = _gitService.Push(_repositoryRootPath);
        }
        catch (Exception ex)
        {
            result = new LocalGitService.GitPushResult(false, 0, $"推送失败：{ex.Message}");
        }

        if (result.Ok)
        {
            LoadLocalRepository();
            StatusMessage = result.Message;
        }
        else
        {
            PushHintText = result.Message;
            StatusMessage = result.Message;
        }

        return result;
    }

    /// <summary>点“安全强制推送”：分叉且用户显式确认时才发，绝不发裸 --force。</summary>
    [RelayCommand]
    private void RequestForcePush()
    {
        if (!CanForcePush || IsForcePushing)
        {
            return;
        }

        ForcePushConfirmTitle = $"安全强制覆盖 {_pushStatus.Upstream}？";
        ForcePushConfirmHint = $"本地领先 {_pushStatus.Ahead}、落后 {_pushStatus.Behind}：会用本地历史覆盖远端那 {_pushStatus.Behind} 个提交。"
            + "只走 --force-with-lease（期望值＝上次抓取时的远端状态），别人在那之后推的提交会被拦下；不抓取、不重写本地历史。";
        IsForcePushConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelForcePush() => IsForcePushConfirmOpen = false;

    [RelayCommand]
    private void ConfirmForcePush()
    {
        IsForcePushConfirmOpen = false;
        _ = ForcePushRepositoryAsync();
    }

    public async Task<LocalGitService.GitPushResult> ForcePushRepositoryAsync()
    {
        IsForcePushing = true;
        try
        {
            var root = _repositoryRootPath;
            var result = await Task.Run(() => _gitService.ForcePush(root));
            if (result.Ok)
            {
                LoadLocalRepository();
            }

            PushHintText = result.Message;
            StatusMessage = result.Message;
            return result;
        }
        catch (Exception ex)
        {
            PushHintText = $"强制推送失败：{ex.Message}";
            StatusMessage = PushHintText;
            return new LocalGitService.GitPushResult(false, 0, PushHintText);
        }
        finally
        {
            IsForcePushing = false;
        }
    }

    /// <summary>同步版：自检用。</summary>
    public LocalGitService.GitPushResult ForcePushNow()
    {
        LocalGitService.GitPushResult result;
        try
        {
            result = _gitService.ForcePush(_repositoryRootPath);
        }
        catch (Exception ex)
        {
            result = new LocalGitService.GitPushResult(false, 0, $"强制推送失败：{ex.Message}");
        }

        if (result.Ok)
        {
            LoadLocalRepository();
        }

        PushHintText = result.Message;
        StatusMessage = result.Message;
        return result;
    }

    /// <summary>点“拉取”：先弹确认框，确认后才 fetch + merge。</summary>
    [RelayCommand]
    private void RequestPull()
    {
        if (!CanPull || IsPulling)
        {
            return;
        }

        PullConfirmTitle = $"从 {_pushStatus.Upstream} 拉取？";
        PullConfirmHint = $"远端有 {_pushStatus.Behind} 个本地没有的提交，将合入 {_pushStatus.Branch}。工作区必须干净；勾了保留现场就停在冲突里等你解决，没勾则冲突自动回退。";
        IsPullConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelPull() => IsPullConfirmOpen = false;

    [RelayCommand]
    private void ConfirmPull()
    {
        IsPullConfirmOpen = false;
        _ = PullRepositoryAsync();
    }

    /// <summary>fetch + merge（从不 rebase）；冲突时按“是否保留现场”由服务层 abort 或留待解决。</summary>
    public async Task<LocalGitService.GitPullResult> PullRepositoryAsync()
    {
        IsPulling = true;
        try
        {
            var root = _repositoryRootPath;
            var keep = KeepPullConflict;
            var result = await Task.Run(() => _gitService.Pull(root, keep));
            ApplyPullResult(result);
            return result;
        }
        catch (Exception ex)
        {
            var result = new LocalGitService.GitPullResult(false, 0, $"拉取失败：{ex.Message}");
            ApplyPullResult(result);
            return result;
        }
        finally
        {
            IsPulling = false;
            CanPull = _pushStatus.HasUpstream && _pushStatus.Behind > 0;
        }
    }

    /// <summary>同步版：自检用，本地 bare 仓库毫秒级。</summary>
    public LocalGitService.GitPullResult PullNow()
    {
        LocalGitService.GitPullResult result;
        try
        {
            result = _gitService.Pull(_repositoryRootPath, KeepPullConflict);
        }
        catch (Exception ex)
        {
            result = new LocalGitService.GitPullResult(false, 0, $"拉取失败：{ex.Message}");
        }

        ApplyPullResult(result);
        return result;
    }

    private void ApplyPullResult(LocalGitService.GitPullResult result)
    {
        if (result.Ok || result.ConflictKept)
        {
            LoadLocalRepository();
        }

        StatusMessage = result.Message;
    }

    partial void OnIsPullingChanged(bool value)
    {
        OnPropertyChanged(nameof(PullLabel));
        CanPull = _pushStatus.HasUpstream && _pushStatus.Behind > 0 && !value;
    }

    partial void OnIsPushingChanged(bool value)
    {
        OnPropertyChanged(nameof(PushLabel));
        OnPropertyChanged(nameof(ForcePushLabel));
        CanPush = _pushStatus.CanPush && !value;
        CanForcePush = _pushStatus.CanForcePush && !value && !IsForcePushing;
    }

    partial void OnIsForcePushingChanged(bool value)
    {
        OnPropertyChanged(nameof(ForcePushLabel));
        CanForcePush = _pushStatus.CanForcePush && !value && !IsPushing;
    }
    private void ApplyRemoteFetch(RemoteViewModel row, LocalGitService.GitFetchResult result)
    {
        row.ApplyFetch(result);
        var host = GitDeskCredentialStore.NormalizeHost(row.Remote.FetchUrl);
        if (result.Ok)
        {
            if (host.Length > 0)
            {
                _credentialGuard.RecordSuccess(host);
            }

            StatusMessage = $"远端 {row.Name}：{result.Message}";
            return;
        }

        var diagnosis = result.Diagnosis ?? GitDeskRemoteDiagnosis.None;
        // 只有“凭据/权限”类失败才算这条凭据失败一次；网络抖动不该把账号计成坏凭据。
        if (diagnosis.IsCredentialProblem && host.Length > 0)
        {
            var count = _credentialGuard.RecordFailure(host);
            row.ApplyCredentialGuardHint(_credentialGuard.Describe(host), count);
            _logger.Warn($"credential-failure host={host} kind={diagnosis.Kind} count={count}");
        }
        else if (host.Length > 0)
        {
            _credentialGuard.RecordSuccess(host);
        }

        var locks = GitDeskRemoteDiagnoser.FindLeftoverLocks(_repositoryRootPath);
        if (locks.Count > 0)
        {
            row.ApplyLockWarning($"{locks.Count} 个锁文件没清掉（{string.Join("、", locks)}）；不会自动删，确认没有 git 进程在跑再手工删。");
            _logger.Warn("remote-leftover-locks " + string.Join(",", locks));
        }

        StatusMessage = $"远端 {row.Name} {result.Message}";
    }

    /// <summary>后台重试：只重试可重试的类别，认证类一次就停（避免刷锁）。</summary>
    private void RetryFetch(RemoteViewModel row)
    {
        if (_repositoryRootPath.Length == 0 || row.IsBusy)
        {
            return;
        }

        _ = RetryFetchAsync(row);
    }

    public async Task<LocalGitService.GitFetchResult> RetryFetchAsync(RemoteViewModel row)
    {
        row.IsRetrying = true;
        row.IsFetching = true;
        try
        {
            var root = _repositoryRootPath;
            var retry = await Task.Run(() => _gitService.FetchRemoteWithRetry(root, row.Name, 3, 400));
            row.ApplyRetry(retry);
            ApplyRemoteFetch(row, retry.Last);
            StatusMessage = retry.Ok
                ? $"远端 {row.Name}：第 {retry.Attempts} 次重试成功"
                : $"远端 {row.Name}：重试 {retry.Attempts} 次仍失败";
            return retry.Last;
        }
        catch (Exception ex)
        {
            var result = new LocalGitService.GitFetchResult(false, 0, $"重试失败：{ex.Message}");
            ApplyRemoteFetch(row, result);
            return result;
        }
        finally
        {
            row.IsRetrying = false;
            row.IsFetching = false;
        }
    }

    /// <summary>面板里的一行结果：成功走常规色，失败走红色（两条文本各自控可见性，避免样式覆盖）。</summary>
    public bool ShowCredentialOk => HasCredentialResult && !IsCredentialError;

    public bool ShowCredentialError => HasCredentialResult && IsCredentialError;

    partial void OnHasCredentialResultChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCredentialOk));
        OnPropertyChanged(nameof(ShowCredentialError));
    }

    partial void OnIsCredentialErrorChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowCredentialOk));
        OnPropertyChanged(nameof(ShowCredentialError));
    }

    /// <summary>从某条远端直接开凭据面板：主机取它的拉取地址。</summary>
    private void OpenCredentialsForRemote(RemoteViewModel row)
    {
        OpenCredentialFor(GitDeskCredentialStore.NormalizeHost(row.Remote.FetchUrl));
    }

    /// <summary>连续失败时把诊断包入口直接给到远端行，不用用户自己去工具栏找。</summary>
    private void OpenDiagnosticsForRemote(RemoteViewModel row)
    {
        RefreshDiagnostics();
        IsDiagnosticsOpen = true;
        StatusMessage = $"为远端 {row.Name} 打开诊断包";
    }

    private void ApplyRemoteProbe(RemoteViewModel row, LocalGitService.GitRemoteProbe probe)
    {
        row.ApplyProbe(probe);
        var host = GitDeskCredentialStore.NormalizeHost(row.Remote.FetchUrl);
        if (!probe.Ok && probe.Diagnosis is { IsCredentialProblem: true } && host.Length > 0)
        {
            var count = _credentialGuard.RecordFailure(host);
            row.ApplyCredentialGuardHint(_credentialGuard.Describe(host), count);
        }
        else if (probe.Ok && host.Length > 0)
        {
            _credentialGuard.RecordSuccess(host);
        }

        StatusMessage = probe.Ok
            ? $"远端 {row.Name}：{probe.Message}"
            : $"远端 {row.Name} 连不上：{probe.Message}";
    }

    /// <summary>分支面板开关：打开时按当前分支快照重建行，不额外跑 git。</summary>
    [RelayCommand]
    private void ToggleBranchPanel()
    {
        IsBranchPanelOpen = !IsBranchPanelOpen;
        if (!IsBranchPanelOpen)
        {
            return;
        }

        if (_repositoryRootPath.Length == 0)
        {
            BranchRows.Clear();
            BranchPanelHint = "先打开一个本地仓库。";
            return;
        }

        ReloadBranchList();
        RefreshBranchRows();
        ReloadBranchStartPoints();
    }

    /// <summary>起点候选：本地分支 + 远程跟踪分支。远程的排后面，名字带斜杠一眼能分出来。</summary>
    private void ReloadBranchStartPoints()
    {
        BranchStartPointOptions.Clear();
        foreach (var name in RepositoryBranches)
        {
            BranchStartPointOptions.Add(name);
        }

        try
        {
            foreach (var name in _gitService.ReadRemoteBranchRefs(_repositoryRootPath))
            {
                BranchStartPointOptions.Add(name);
            }
        }
        catch (Exception)
        {
            // 没有远端、或远端 ref 读不出来时不打断面板：起点还可以手填。
        }
    }

    /// <summary>
    /// 面板打开时重读分支清单：仓库卡上的下拉可能停在很久以前的快照上，
    /// 别让"已经删掉的分支"还挂在面板里。
    /// </summary>
    private void ReloadBranchList()
    {
        try
        {
            var branches = _gitService.ReadBranches(_repositoryRootPath);
            _suppressBranchChange = true;
            RepositoryBranches.Clear();
            foreach (var name in branches)
            {
                RepositoryBranches.Add(name);
            }

            _suppressBranchChange = false;
        }
        catch (Exception ex)
        {
            _suppressBranchChange = false;
            BranchPanelHint = $"读取分支失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void CloseBranchPanel()
    {
        IsBranchPanelOpen = false;
    }

    /// <summary>新建分支并切过去：名字校验、起点、脏工作区策略都在服务层，这里只翻译结果。</summary>
    [RelayCommand]
    private void CreateBranch()
    {
        if (_repositoryRootPath.Length == 0)
        {
            BranchPanelHint = "先打开一个本地仓库。";
            return;
        }

        var name = NewBranchName.Trim();
        var dirtyAction = SelectedDirtyAction switch
        {
            "带上改动一起切" => LocalGitService.DirtyWorktreeAction.Carry,
            "先暂存，切完再恢复" => LocalGitService.DirtyWorktreeAction.Stash,
            _ => LocalGitService.DirtyWorktreeAction.Refuse
        };

        try
        {
            var created = _gitService.CreateBranch(
                _repositoryRootPath,
                name,
                BranchStartPoint.Trim(),
                SwitchToNewBranch,
                dirtyAction,
                setUpstream: SetUpstreamAfterCreate);
            NewBranchName = string.Empty;
            BranchStartPoint = string.Empty;
            NewBranchNameHint = string.Empty;
            ReloadAfterBranchChange(created.Message);
            ReloadBranchStartPoints();
        }
        catch (Exception ex)
        {
            BranchPanelHint = ex.Message;
            StatusMessage = $"新建分支失败：{ex.Message}";
        }
    }

    /// <summary>边打边校验：名字不合规或已存在就地提示，不用等点了按钮才知道。</summary>
    partial void OnNewBranchNameChanged(string value)
    {
        NewBranchNameHint = _repositoryRootPath.Length == 0
            ? string.Empty
            : _gitService.CheckBranchName(_repositoryRootPath, value);
    }

    private void RefreshBranchRows()
    {
        BranchRows.Clear();
        foreach (var name in RepositoryBranches)
        {
            var isCurrent = string.Equals(name, RepositoryBranchText, StringComparison.Ordinal);
            BranchRows.Add(new BranchRowViewModel(
                name,
                isCurrent,
                SwitchBranchFromPanel,
                PreviewMergeBranch,
                DeleteBranchFromPanel,
                ForceDeleteBranchFromPanel));
        }

        BranchPanelHint = BranchRows.Count == 0
            ? "这个仓库还没有分支（一个提交都没有）。"
            : $"本地 {BranchRows.Count} 个分支 · 合并只动本地，不推不改写远端";
    }

    private void SwitchBranchFromPanel(string name)
    {
        try
        {
            _gitService.SwitchBranch(_repositoryRootPath, name);
            ReloadAfterBranchChange($"已切到分支 {name}");
        }
        catch (Exception ex)
        {
            BranchPanelHint = ex.Message;
            StatusMessage = $"切换分支失败：{ex.Message}";
        }
    }

    /// <summary>合并第一步：只读预演，把"能不能快进 / 多少提交 / 哪些冲突"摊开给人看。</summary>
    private void PreviewMergeBranch(string name)
    {
        try
        {
            var preview = _gitService.PreviewMerge(_repositoryRootPath, name);
            MergeCandidateName = name;
            MergePreviewText = preview.Message
                + (preview.Conflicts.Count > 0 ? $"：{string.Join("、", preview.Conflicts)}" : string.Empty);
            IsMergeConfirmOpen = true;
            BranchPanelHint = MergePreviewText;
        }
        catch (Exception ex)
        {
            BranchPanelHint = ex.Message;
            StatusMessage = $"合并预演失败：{ex.Message}";
        }
    }

    /// <summary>合并第二步：按选中的策略真合并。</summary>
    [RelayCommand]
    private void ConfirmMerge()
    {
        if (MergeCandidateName.Length == 0)
        {
            IsMergeConfirmOpen = false;
            return;
        }

        var strategy = SelectedMergeStrategy switch
        {
            "只允许快进" => LocalGitService.GitMergeStrategy.FfOnly,
            "强制生成合并提交" => LocalGitService.GitMergeStrategy.NoFf,
            "压成一个提交" => LocalGitService.GitMergeStrategy.Squash,
            _ => LocalGitService.GitMergeStrategy.Default
        };

        var name = MergeCandidateName;
        IsMergeConfirmOpen = false;
        try
        {
            var result = _gitService.MergeBranch(_repositoryRootPath, name, strategy, MergeMessage);
            MergeCandidateName = string.Empty;
            ReloadAfterBranchChange(result.Message);
            if (result.Conflicted)
            {
                BranchPanelHint = $"冲突 {result.ConflictedFiles.Count} 个：{string.Join("、", result.ConflictedFiles)}";
            }
            else
            {
                BranchPanelHint = $"{result.Message} 已经合进来了，不想要这个分支的话可以在下面删掉 {name}。";
            }
        }
        catch (Exception ex)
        {
            BranchPanelHint = ex.Message;
            StatusMessage = $"合并失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void CancelMerge()
    {
        IsMergeConfirmOpen = false;
        MergeCandidateName = string.Empty;
        BranchPanelHint = "已取消这次合并，仓库没有改动。";
    }

    /// <summary>变基与重置：都会动历史，所以放在同一块面板里，后果先说清楚再动手。</summary>
    public ObservableCollection<string> RebaseTargetOptions { get; } = [];
    [ObservableProperty] private bool _isRebasePanelOpen;
    [ObservableProperty] private string _rebaseTarget = string.Empty;
    [ObservableProperty] private string _rebaseHint = string.Empty;
    [ObservableProperty] private string _rebaseStateText = string.Empty;
    [ObservableProperty] private string _rebaseConflictText = string.Empty;
    [ObservableProperty] private bool _hasRebaseConflict;
    [ObservableProperty] private bool _isRebasing;

    public ObservableCollection<string> ResetModeOptions { get; } =
        ["Soft：改动留在暂存区", "Mixed：改动留在工作区", "Hard：工作区和暂存区都覆盖"];

    [ObservableProperty] private string _selectedResetMode = "Soft：改动留在暂存区";
    [ObservableProperty] private string _resetPreviewText = string.Empty;
    [ObservableProperty] private bool _isResetConfirmOpen;
    [ObservableProperty] private string _resetConfirmTitle = string.Empty;
    [ObservableProperty] private string _resetConfirmHint = string.Empty;

    /// <summary>操作前自动打下的备份点（refs/gitdesk/backup/…），用来“回到重置前”。</summary>
    public ObservableCollection<LocalGitService.GitBackupRef> BackupRows { get; } = [];
    [ObservableProperty] private LocalGitService.GitBackupRef? _selectedBackup;
    [ObservableProperty] private bool _hasBackupRefs;

    [RelayCommand]
    private void ToggleRebasePanel()
    {
        IsRebasePanelOpen = !IsRebasePanelOpen;
        if (!IsRebasePanelOpen)
        {
            return;
        }

        if (_repositoryRootPath.Length == 0)
        {
            RebaseHint = "先打开一个本地仓库。";
            RebaseStateText = string.Empty;
            return;
        }

        ReloadRebaseTargets();
        RefreshRebaseState();
        ReloadBackupRefs();
        if (RebaseTarget.Length == 0)
        {
            var other = RepositoryBranches.FirstOrDefault(name => !string.Equals(name, RepositoryBranchText, StringComparison.Ordinal));
            RebaseTarget = other ?? "HEAD~1";
        }

        if (RebaseHint.Length == 0)
        {
            RebaseHint = "填目标分支或提交，先点“预演”看清要重放几个提交。";
        }
    }

    [RelayCommand]
    private void CloseRebasePanel()
    {
        IsRebasePanelOpen = false;
    }

    private void ReloadRebaseTargets()
    {
        RebaseTargetOptions.Clear();
        foreach (var name in RepositoryBranches)
        {
            RebaseTargetOptions.Add(name);
        }

        try
        {
            foreach (var name in _gitService.ReadRemoteBranchRefs(_repositoryRootPath))
            {
                RebaseTargetOptions.Add(name);
            }
        }
        catch (Exception)
        {
            // 没有远端就只给本地分支，目标仍然可以手填。
        }
    }

    /// <summary>重读变基现场：停在第几步、哪些文件冲突、备份点在哪。</summary>
    private void RefreshRebaseState()
    {
        if (_repositoryRootPath.Length == 0)
        {
            RebaseStateText = string.Empty;
            RebaseConflictText = string.Empty;
            HasRebaseConflict = false;
            IsRebasing = false;
            return;
        }

        try
        {
            var state = _gitService.ReadRebaseState(_repositoryRootPath);
            IsRebasing = state.InProgress;
            HasRebaseConflict = state.HasConflict;
            RebaseStateText = state.InProgress
                ? state.ProgressText
                    + (state.CurrentCommit.Length > 0 ? $" · 卡在 {state.CurrentCommit}" : string.Empty)
                    + (state.BackupRef.Length > 0 ? $" · 备份点 {ShortBackupName(state.BackupRef)}" : string.Empty)
                : "当前没有进行中的变基";
            RebaseConflictText = state.HasConflict
                ? $"冲突文件 {state.ConflictedFiles.Count} 个：{string.Join("、", state.ConflictedFiles.Take(5))}"
                    + (state.ConflictedFiles.Count > 5 ? " 等" : string.Empty)
                : string.Empty;
        }
        catch (Exception ex)
        {
            IsRebasing = false;
            HasRebaseConflict = false;
            RebaseStateText = $"读取变基状态失败：{ex.Message}";
            RebaseConflictText = string.Empty;
        }
    }

    private static string ShortBackupName(string refName)
    {
        const string prefix = "refs/gitdesk/backup/";
        return refName.StartsWith(prefix, StringComparison.Ordinal) ? refName[prefix.Length..] : refName;
    }

    /// <summary>变基预演：只读体检，把要重放的提交数和“推过就得强推”讲清楚。</summary>
    [RelayCommand]
    private void PreviewRebase()
    {
        if (_repositoryRootPath.Length == 0)
        {
            RebaseHint = "先打开一个本地仓库。";
            return;
        }

        try
        {
            var preflight = _gitService.ReadRebasePreflight(_repositoryRootPath, RebaseTarget);
            RebaseTarget = preflight.Target;
            RebaseHint = preflight.Text;
            StatusMessage = $"变基预演：{preflight.CommitCount} 个提交";
        }
        catch (Exception ex)
        {
            RebaseHint = ex.Message;
        }
    }

    [RelayCommand]
    private void StartRebase()
    {
        if (_repositoryRootPath.Length == 0 || IsRebasing)
        {
            return;
        }

        try
        {
            ApplyRebaseResult(_gitService.StartRebase(_repositoryRootPath, RebaseTarget));
        }
        catch (Exception ex)
        {
            RebaseHint = ex.Message;
            StatusMessage = $"变基没开始：{ex.Message}";
        }
    }

    [RelayCommand]
    private void ContinueRebase()
    {
        RunRebaseStep(path => _gitService.ContinueRebase(path));
    }

    [RelayCommand]
    private void SkipRebaseCommit()
    {
        RunRebaseStep(path => _gitService.SkipRebaseCommit(path));
    }

    [RelayCommand]
    private void AbortRebase()
    {
        RunRebaseStep(path => _gitService.AbortRebase(path));
    }

    private void RunRebaseStep(Func<string, LocalGitService.GitRebaseResult> action)
    {
        if (_repositoryRootPath.Length == 0 || !IsRebasing)
        {
            return;
        }

        try
        {
            ApplyRebaseResult(action(_repositoryRootPath));
        }
        catch (Exception ex)
        {
            RebaseHint = ex.Message;
            StatusMessage = $"变基操作失败：{ex.Message}";
        }
    }

    private void ApplyRebaseResult(LocalGitService.GitRebaseResult result)
    {
        RebaseHint = result.Message;
        ReloadAfterBranchChange(result.Message);
        RefreshRebaseState();
        ReloadBackupRefs();
    }

    private LocalGitService.GitResetMode SelectedResetModeValue => SelectedResetMode.StartsWith("Hard", StringComparison.Ordinal)
        ? LocalGitService.GitResetMode.Hard
        : SelectedResetMode.StartsWith("Mixed", StringComparison.Ordinal)
            ? LocalGitService.GitResetMode.Mixed
            : LocalGitService.GitResetMode.Soft;

    /// <summary>Reset 预演：丢几个提交、动哪些文件，全摊开。</summary>
    [RelayCommand]
    private void PreviewReset()
    {
        if (_repositoryRootPath.Length == 0)
        {
            ResetPreviewText = "先打开一个本地仓库。";
            return;
        }

        try
        {
            var preflight = _gitService.ReadResetPreflight(_repositoryRootPath, RebaseTarget, SelectedResetModeValue);
            RebaseTarget = preflight.Target;
            ResetPreviewText = preflight.Text
                + (preflight.CommitsLost > 0 && preflight.LostCommits.Count > 0
                    ? $" 会丢：{string.Join("、", preflight.LostCommits.Take(3))}{(preflight.LostCommits.Count > 3 ? " 等" : string.Empty)}"
                    : string.Empty);
            RebaseHint = ResetPreviewText;
            StatusMessage = $"重置预演：{preflight.CommitsLost} 个提交";
        }
        catch (Exception ex)
        {
            ResetPreviewText = ex.Message;
            RebaseHint = ex.Message;
        }
    }

    /// <summary>Reset 真正执行：Hard 或已推送过必须先过确认框；其余直接做，但都留备份点。</summary>
    [RelayCommand]
    private void RequestReset()
    {
        if (_repositoryRootPath.Length == 0)
        {
            return;
        }

        LocalGitService.GitResetPreflight preflight;
        try
        {
            preflight = _gitService.ReadResetPreflight(_repositoryRootPath, RebaseTarget, SelectedResetModeValue);
        }
        catch (Exception ex)
        {
            ResetPreviewText = ex.Message;
            RebaseHint = ex.Message;
            return;
        }

        RebaseTarget = preflight.Target;
        ResetPreviewText = preflight.Text;
        if (preflight.CommitsLost == 0)
        {
            RebaseHint = "当前分支已经在目标上，没有提交要回退。";
            StatusMessage = "重置：没有需要回退的提交";
            return;
        }

        if (preflight.Mode == LocalGitService.GitResetMode.Hard || preflight.Pushed)
        {
            ResetConfirmTitle = preflight.Mode == LocalGitService.GitResetMode.Hard
                ? $"硬重置到 {preflight.TargetShort}？"
                : $"重置已推送的分支到 {preflight.TargetShort}？";
            ResetConfirmHint = preflight.Text + $" 执行前会先打备份点（{preflight.BackupRef}），做完可以用“回到重置前”退回来。";
            IsResetConfirmOpen = true;
            return;
        }

        ExecuteReset();
    }

    [RelayCommand]
    private void ConfirmReset()
    {
        IsResetConfirmOpen = false;
        ExecuteReset();
    }

    [RelayCommand]
    private void CancelReset()
    {
        IsResetConfirmOpen = false;
        RebaseHint = "已取消这次重置，仓库没有改动。";
        StatusMessage = "已取消重置";
    }

    private void ExecuteReset()
    {
        try
        {
            var result = _gitService.ResetToCommit(_repositoryRootPath, RebaseTarget, SelectedResetModeValue);
            RebaseHint = result.Message;
            ResetPreviewText = string.Empty;
            ReloadAfterBranchChange(result.Message);
            RefreshRebaseState();
            ReloadBackupRefs();
        }
        catch (Exception ex)
        {
            RebaseHint = ex.Message;
            StatusMessage = $"重置失败：{ex.Message}";
        }
    }

    /// <summary>放弃这次重置：硬回到备份点，索引和工作区一起还原。</summary>
    [RelayCommand]
    private void ResetBackToBackup()
    {
        if (_repositoryRootPath.Length == 0 || SelectedBackup is null)
        {
            RebaseHint = "先在备份点清单里选一个。";
            return;
        }

        try
        {
            var result = _gitService.ResetBackToBackup(_repositoryRootPath, SelectedBackup.RefName);
            RebaseHint = result.Message;
            ReloadAfterBranchChange(result.Message);
            RefreshRebaseState();
            ReloadBackupRefs();
        }
        catch (Exception ex)
        {
            RebaseHint = ex.Message;
            StatusMessage = $"回到备份点失败：{ex.Message}";
        }
    }

    private void ReloadBackupRefs()
    {
        BackupRows.Clear();
        SelectedBackup = null;
        if (_repositoryRootPath.Length == 0)
        {
            HasBackupRefs = false;
            return;
        }

        try
        {
            foreach (var item in _gitService.ReadBackupRefs(_repositoryRootPath))
            {
                BackupRows.Add(item);
            }
        }
        catch (Exception)
        {
            // 备份点读不出来不影响主流程。
        }

        HasBackupRefs = BackupRows.Count > 0;
        SelectedBackup = BackupRows.FirstOrDefault();
    }

    private void DeleteBranchFromPanel(string name) => DeleteBranchCore(name, false);

    private void ForceDeleteBranchFromPanel(string name) => DeleteBranchCore(name, true);

    private void DeleteBranchCore(string name, bool force)
    {
        try
        {
            _gitService.DeleteBranch(_repositoryRootPath, name, force);
            ReloadAfterBranchChange(force
                ? $"已强制删除分支 {name}（它上面没合进来的提交一起没了）"
                : $"已删除分支 {name}");
        }
        catch (Exception ex)
        {
            BranchPanelHint = ex.Message;
            StatusMessage = $"删除分支失败：{ex.Message}";
        }
    }

    /// <summary>stash 面板：存、看差异、应用、弹出、删除。</summary>
    public ObservableCollection<StashRowViewModel> StashRows { get; } = [];
    [ObservableProperty] private bool _isStashPanelOpen;
    [ObservableProperty] private string _stashMessage = string.Empty;
    [ObservableProperty] private bool _stashIncludeUntracked;
    [ObservableProperty] private string _stashHint = string.Empty;
    [ObservableProperty] private string _stashPreviewText = string.Empty;
    [ObservableProperty] private bool _hasStashPreview;

    [RelayCommand]
    private void ToggleStashPanel()
    {
        IsStashPanelOpen = !IsStashPanelOpen;
        if (!IsStashPanelOpen)
        {
            return;
        }

        StashPreviewText = string.Empty;
        HasStashPreview = false;
        RefreshStashRows();
    }

    [RelayCommand]
    private void CloseStashPanel()
    {
        IsStashPanelOpen = false;
    }

    private void RefreshStashRows()
    {
        StashRows.Clear();
        if (_repositoryRootPath.Length == 0)
        {
            StashHint = "先打开一个本地仓库。";
            return;
        }

        try
        {
            foreach (var entry in _gitService.ReadStashes(_repositoryRootPath))
            {
                StashRows.Add(new StashRowViewModel(
                    entry.Index,
                    entry.Ref,
                    entry.Message,
                    PreviewStash,
                    ApplyStashRow,
                    PopStashRow,
                    DropStashRow));
            }

            StashHint = StashRows.Count == 0
                ? "这个仓库还没有 stash。stash 不是备份，重要的改动还是提交或另存一份。"
                : $"共 {StashRows.Count} 条 · stash 不是备份，重要的改动还是建议提交或另存";
        }
        catch (Exception ex)
        {
            StashHint = $"读取 stash 失败：{ex.Message}";
        }
    }

    [RelayCommand]
    private void SaveStash()
    {
        if (_repositoryRootPath.Length == 0)
        {
            StashHint = "先打开一个本地仓库。";
            return;
        }

        try
        {
            var entry = _gitService.SaveStash(_repositoryRootPath, StashMessage, StashIncludeUntracked);
            StashMessage = string.Empty;
            LoadLocalRepository(_repositoryRootPath);
            RefreshStashRows();
            var withUntracked = entry.UntrackedCount > 0
                ? $"，连带 {entry.UntrackedCount} 个未跟踪文件"
                : string.Empty;
            StashHint = $"已存成 {entry.Ref}：{entry.Message}（工作区已经干净了{withUntracked}）";
            StatusMessage = $"已暂存改动到 {entry.Ref}";
        }
        catch (Exception ex)
        {
            StashHint = ex.Message;
            StatusMessage = $"暂存改动失败：{ex.Message}";
        }
    }

    private void PreviewStash(int index)
    {
        try
        {
            StashPreviewText = _gitService.ReadStashDiff(_repositoryRootPath, index);
            HasStashPreview = true;
        }
        catch (Exception ex)
        {
            StashPreviewText = ex.Message;
            HasStashPreview = true;
        }
    }

    private void ApplyStashRow(int index) => ApplyStashCore(index, false);

    private void PopStashRow(int index) => ApplyStashCore(index, true);

    private void ApplyStashCore(int index, bool pop)
    {
        try
        {
            var result = _gitService.ApplyStash(_repositoryRootPath, index, pop);
            LoadLocalRepository(_repositoryRootPath);
            RefreshStashRows();
            StashHint = result.Message;
            StatusMessage = result.Message;
        }
        catch (Exception ex)
        {
            StashHint = ex.Message;
            StatusMessage = (pop ? "弹出 stash 失败：" : "应用 stash 失败：") + ex.Message;
        }
    }

    private void DropStashRow(int index)
    {
        try
        {
            _gitService.DropStash(_repositoryRootPath, index);
            if (HasStashPreview)
            {
                StashPreviewText = string.Empty;
                HasStashPreview = false;
            }

            RefreshStashRows();
            StashHint = $"已删掉 stash@{{{index}}}，删了就找不回来。";
            StatusMessage = $"已删除 stash@{{{index}}}";
        }
        catch (Exception ex)
        {
            StashHint = ex.Message;
            StatusMessage = $"删除 stash 失败：{ex.Message}";
        }
    }

    /// <summary>分支动作之后统一重读仓库：刷新卡片、分支下拉、清单与提交历史。</summary>
    private void ReloadAfterBranchChange(string message)
    {
        LoadLocalRepository(_repositoryRootPath);
        if (IsBranchPanelOpen)
        {
            RefreshBranchRows();
        }

        BranchPanelHint = message;
        StatusMessage = message;

        // 切完分支顺手看一眼子模块：有没跟上的就写在面板里，不静默。
        try
        {
            var subs = _gitService.ReadSubmoduleStatus(_repositoryRootPath);
            SubmoduleStatusText = subs.Count == 0
                ? string.Empty
                : $"子模块 {subs.Count} 个：" + string.Join("；", subs).Replace('\t', ' ');
        }
        catch (Exception)
        {
            SubmoduleStatusText = string.Empty;
        }
    }

    /// <summary>下拉换分支：脏工作区直接拒绝并回退显示，不把未提交改动带去另一条分支。</summary>
    partial void OnSelectedBranchChanged(string value)
    {
        if (_suppressBranchChange || value.Length == 0 || _repositoryRootPath.Length == 0)
        {
            return;
        }

        if (string.Equals(value, RepositoryBranchText, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            _gitService.SwitchBranch(_repositoryRootPath, value);
            LoadLocalRepository(_repositoryRootPath);
            StatusMessage = $"已切到分支 {value}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"切换分支失败：{ex.Message}";
            _suppressBranchChange = true;
            SelectedBranch = RepositoryBranchText;
            _suppressBranchChange = false;
        }
    }

    partial void OnSelectedWorkspaceChanged(WorkspaceItemViewModel? value)
    {
        if (_isApplyingFilter)
        {
            return;
        }

        Breadcrumb = value is null ? "团队工作区" : $"团队工作区 / {value.Name}";
        ResourceTagFilter = string.Empty;
        ResourceKeyword = string.Empty;
        _resourceSkip = 0;
        if (value is null)
        {
            DetailWorkspace = null;
            ClearDetail();
            return;
        }

        DetailWorkspace = value;
        _ = LoadDetailAsync(value);
    }

    public void SelectResourceItem(ResourceItemViewModel? item)
    {
        ApplySelection(item);
    }

    partial void OnSelectedResourceChanged(ResourceItemViewModel? value)
    {
        HasSelectedResource = value is not null;
    }

    partial void OnThemeModeIndexChanged(int value)
    {
        if (Application.Current is null)
        {
            return;
        }

        Application.Current.RequestedThemeVariant = value switch
        {
            0 => ThemeVariant.Light,
            1 => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        if (IsLoggingIn)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(LoginUserName) || string.IsNullOrWhiteSpace(LoginPassword))
        {
            LoginError = "填写用户名和密码后再登录。";
            return;
        }

        IsLoggingIn = true;
        LoginError = string.Empty;

        try
        {
            await _apiClient.LoginAsync(LoginUserName, LoginPassword, LoginTenantId, CancellationToken.None);
            IsLoginVisible = false;
            LoginActionText = "登录";
            ConnectionText = "已连接";
            UpdateTenantBadge();
            await LoadWorkspacesAsync();
        }
        catch (ApiException ex)
        {
            LoginError = string.IsNullOrWhiteSpace(ex.Detail)
                ? ex.Message
                : $"{ex.Message} {ex.Detail}";
            ConnectionText = "未登录";
        }
        catch (Exception ex)
        {
            LoginError = $"无法连接服务：{ex.Message}";
            ConnectionText = "未登录";
        }
        finally
        {
            IsLoggingIn = false;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!_apiClient.HasToken)
        {
            IsLoginVisible = true;
            LoginError = "登录已过期，请重新登录。";
            return;
        }

        await LoadWorkspacesAsync();
    }

    [RelayCommand]
    private async Task ApplyWorkspaceFilterAsync()
    {
        // 搜索条件变了就回到第 1 页，避免停留在越界的 skip 上。
        _workspaceSkip = 0;
        await LoadWorkspacesAsync();
    }

    [RelayCommand]
    private async Task ClearWorkspaceFilterAsync()
    {
        if (string.IsNullOrEmpty(SearchText))
        {
            return;
        }

        SearchText = string.Empty;
        _workspaceSkip = 0;
        await LoadWorkspacesAsync();
    }

    [RelayCommand]
    private async Task PreviousWorkspacePageAsync()
    {
        if (!CanPrevWorkspacePage)
        {
            return;
        }

        _workspaceSkip = Math.Max(0, _workspaceSkip - WorkspacePageSize);
        await LoadWorkspacesAsync();
    }

    [RelayCommand]
    private async Task NextWorkspacePageAsync()
    {
        if (!CanNextWorkspacePage)
        {
            return;
        }

        _workspaceSkip += WorkspacePageSize;
        await LoadWorkspacesAsync();
    }

    [RelayCommand]
    private async Task ApplyResourceTagFilterAsync()
    {
        var workspace = DetailWorkspace ?? SelectedWorkspace;
        if (workspace is null)
        {
            return;
        }

        _resourceSkip = 0;
        await LoadDetailAsync(workspace);
    }

    [RelayCommand]
    private async Task ClearResourceTagFilterAsync()
    {
        if (string.IsNullOrEmpty(ResourceTagFilter))
        {
            return;
        }

        ResourceTagFilter = string.Empty;
        _resourceSkip = 0;
        var workspace = DetailWorkspace ?? SelectedWorkspace;
        if (workspace is not null)
        {
            await LoadDetailAsync(workspace);
        }
    }

    [RelayCommand]
    private async Task ApplyResourceFilterAsync()
    {
        var workspace = DetailWorkspace ?? SelectedWorkspace;
        if (workspace is null)
        {
            return;
        }

        _resourceSkip = 0;
        await LoadDetailAsync(workspace);
    }

    [RelayCommand]
    private async Task ClearResourceFilterAsync()
    {
        if (string.IsNullOrEmpty(ResourceKeyword) && string.IsNullOrEmpty(ResourceTagFilter))
        {
            return;
        }

        ResourceKeyword = string.Empty;
        ResourceTagFilter = string.Empty;
        _resourceSkip = 0;
        var workspace = DetailWorkspace ?? SelectedWorkspace;
        if (workspace is not null)
        {
            await LoadDetailAsync(workspace);
        }
    }

    [RelayCommand]
    private async Task PreviousResourcePageAsync()
    {
        if (!CanPrevResourcePage)
        {
            return;
        }

        var workspace = DetailWorkspace ?? SelectedWorkspace;
        if (workspace is null)
        {
            return;
        }

        _resourceSkip = Math.Max(0, _resourceSkip - ResourcePageSize);
        await LoadDetailAsync(workspace, keepHeader: true);
    }

    [RelayCommand]
    private async Task NextResourcePageAsync()
    {
        if (!CanNextResourcePage)
        {
            return;
        }

        var workspace = DetailWorkspace ?? SelectedWorkspace;
        if (workspace is null)
        {
            return;
        }

        _resourceSkip += ResourcePageSize;
        await LoadDetailAsync(workspace, keepHeader: true);
    }

    [RelayCommand]
    private void SwitchTenant()
    {
        if (!_apiClient.HasToken)
        {
            IsLoginVisible = true;
            LoginActionText = "登录";
            LoginError = "登录后再切换租户。";
            return;
        }

        LoginTenantId = _apiClient.TenantId ?? string.Empty;
        LoginActionText = "切换并重载";
        LoginError = "输入目标租户 ID 或名称后登录；留空表示回到默认租户。";
        IsLoginVisible = true;
    }

    [RelayCommand]
    private void Logout()
    {
        _apiClient.SetToken(null);
        IsLoginVisible = true;
        LoginPassword = string.Empty;
        LoginError = "已退出当前会话。";
        ConnectionText = "未登录";
        UpdateTenantBadge();
        ClearWorkspaces();
        ClearDetail();
    }

    [RelayCommand]
    private void OpenCreateWorkspace()
    {
        _editingWorkspaceId = null;
        IsWorkspaceEditing = false;
        WorkspaceEditorTitle = "新建工作区";
        WorkspaceEditorName = string.Empty;
        WorkspaceEditorDescription = string.Empty;
        WorkspaceEditorIsActive = true;
        WorkspaceEditorError = string.Empty;
        IsWorkspaceEditorOpen = true;
    }

    [RelayCommand]
    private void OpenEditWorkspace()
    {
        var workspace = DetailWorkspace ?? SelectedWorkspace;
        if (workspace is null)
        {
            return;
        }

        _editingWorkspaceId = workspace.Id;
        IsWorkspaceEditing = true;
        WorkspaceEditorTitle = "编辑工作区";
        WorkspaceEditorName = workspace.Name;
        WorkspaceEditorDescription = workspace.RawDescription ?? string.Empty;
        WorkspaceEditorIsActive = workspace.IsActive;
        WorkspaceEditorError = string.Empty;
        IsWorkspaceEditorOpen = true;
    }

    [RelayCommand]
    private void CancelWorkspaceEditor()
    {
        if (IsWorkspaceEditorSaving)
        {
            return;
        }

        IsWorkspaceEditorOpen = false;
        WorkspaceEditorError = string.Empty;
    }

    [RelayCommand]
    private async Task SaveWorkspaceAsync()
    {
        if (IsWorkspaceEditorSaving)
        {
            return;
        }

        var name = WorkspaceEditorName.Trim();
        var description = WorkspaceEditorDescription.Trim();

        if (name.Length == 0)
        {
            WorkspaceEditorError = "填写工作区名称后再保存。";
            return;
        }

        if (name.Length > 128)
        {
            WorkspaceEditorError = "工作区名称最多 128 个字符。";
            return;
        }

        if (description.Length > 512)
        {
            WorkspaceEditorError = "工作区说明最多 512 个字符。";
            return;
        }

        IsWorkspaceEditorSaving = true;
        WorkspaceEditorError = string.Empty;
        Guid? savedId = null;
        string successMessage;

        try
        {
            if (_editingWorkspaceId is Guid editingId)
            {
                var updated = await _apiClient.UpdateWorkspaceAsync(
                    editingId,
                    new UpdateWorkspaceDto
                    {
                        Name = name,
                        Description = string.IsNullOrWhiteSpace(description) ? null : description,
                        IsActive = WorkspaceEditorIsActive
                    },
                    CancellationToken.None);

                savedId = editingId;
                successMessage = $"已更新工作区 {updated.Name}";
            }
            else
            {
                var created = await _apiClient.CreateWorkspaceAsync(
                    new CreateWorkspaceDto
                    {
                        Name = name,
                        Description = string.IsNullOrWhiteSpace(description) ? null : description
                    },
                    CancellationToken.None);

                savedId = created.Id;
                successMessage = $"已创建工作区 {created.Name}";
            }

            IsWorkspaceEditorOpen = false;
            // 新建或改名后名称可能已不匹配当前关键字，回到无筛选首页，保证结果里能看到这条。
            SearchText = string.Empty;
            _workspaceSkip = 0;
            await LoadWorkspacesAsync();

            if (savedId is Guid id)
            {
                _pendingDetailStatusId = id;
                _pendingDetailStatusMessage = successMessage;
                SelectWorkspaceById(id);
            }

            StatusMessage = successMessage;
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            HandleUnauthorizedWrite("登录已过期，请重新登录。");
        }
        catch (ApiException ex) when (ex.IsForbidden)
        {
            WorkspaceEditorError = "当前账号没有创建工作区或修改工作区的权限。";
            StatusMessage = "没有写入权限";
        }
        catch (ApiException ex) when (
            ex.StatusCode == HttpStatusCode.Conflict &&
            ex.Code == "GitDesk.Workspace:DuplicateName")
        {
            WorkspaceEditorError = "工作区名称已被使用，请换一个名称。";
            StatusMessage = "工作区名称重复";
        }
        catch (ApiException ex)
        {
            WorkspaceEditorError = AppendDetail(ex.Message, ex.Detail);
            StatusMessage = "保存工作区失败";
        }
        catch (Exception ex)
        {
            WorkspaceEditorError = $"无法连接团队服务：{ex.Message}";
            StatusMessage = "保存工作区失败";
        }
        finally
        {
            IsWorkspaceEditorSaving = false;
        }
    }

    [RelayCommand]
    private void OpenCreateResource()
    {
        if (DetailWorkspace is null)
        {
            return;
        }

        _editingResourceId = null;
        IsResourceEditing = false;
        ResourceEditorTitle = "添加资源";
        ResourceEditorTypeIndex = 0;
        ResourceEditorName = string.Empty;
        ResourceEditorEndpoint = string.Empty;
        ResourceEditorTags = string.Empty;
        ResourceEditorMetadataJson = string.Empty;
        ResourceEditorIsEnabled = true;
        ResourceEditorError = string.Empty;
        IsResourceEditorOpen = true;
    }

    [RelayCommand]
    private void OpenEditResource()
    {
        if (DetailWorkspace is null || SelectedResource is null)
        {
            return;
        }

        var resource = SelectedResource;
        _editingResourceId = resource.Id;
        IsResourceEditing = true;
        ResourceEditorTitle = "编辑资源";
        ResourceEditorTypeIndex = Math.Clamp(resource.Type - 1, 0, ResourceTypeOptions.Count - 1);
        ResourceEditorName = resource.Name;
        ResourceEditorEndpoint = resource.Endpoint;
        ResourceEditorTags = resource.TagsInputText;
        ResourceEditorMetadataJson = resource.RawMetadataJson;
        ResourceEditorIsEnabled = resource.IsEnabled;
        ResourceEditorError = string.Empty;
        IsResourceEditorOpen = true;
    }

    [RelayCommand]
    private void CancelResourceEditor()
    {
        if (IsResourceEditorSaving)
        {
            return;
        }

        IsResourceEditorOpen = false;
        ResourceEditorError = string.Empty;
    }

    [RelayCommand]
    private async Task SaveResourceAsync()
    {
        if (IsResourceEditorSaving || DetailWorkspace is null)
        {
            return;
        }

        var name = ResourceEditorName.Trim();
        var endpoint = ResourceEditorEndpoint.Trim();
        var metadataText = ResourceEditorMetadataJson.Trim();

        if (name.Length == 0)
        {
            ResourceEditorError = "填写资源名称后再保存。";
            return;
        }

        if (name.Length > 128)
        {
            ResourceEditorError = "资源名称最多 128 个字符。";
            return;
        }

        if (endpoint.Length == 0)
        {
            ResourceEditorError = "填写端点后再保存。";
            return;
        }

        if (endpoint.Length > 512)
        {
            ResourceEditorError = "端点最多 512 个字符。";
            return;
        }

        var tags = ParseTags(ResourceEditorTags, out var tagError);
        if (tagError is not null)
        {
            ResourceEditorError = tagError;
            return;
        }

        if (metadataText.Length > 4096)
        {
            ResourceEditorError = "元数据最多 4096 个字符。";
            return;
        }

        if (metadataText.Length > 0)
        {
            try
            {
                using var document = JsonDocument.Parse(metadataText);
            }
            catch (JsonException ex)
            {
                ResourceEditorError = $"元数据不是合法 JSON：{ex.Message}";
                return;
            }
        }

        var type = ResourceEditorTypeIndex + 1;
        var workspace = DetailWorkspace;
        IsResourceEditorSaving = true;
        ResourceEditorError = string.Empty;
        Guid? savedId = null;
        string successMessage;

        try
        {
            if (_editingResourceId is Guid editingId)
            {
                var updated = await _apiClient.UpdateResourceAsync(
                    workspace.Id,
                    editingId,
                    new UpdateWorkspaceResourceDto
                    {
                        Type = type,
                        Name = name,
                        Endpoint = endpoint,
                        MetadataJson = metadataText.Length == 0 ? null : metadataText,
                        Tags = tags,
                        IsEnabled = ResourceEditorIsEnabled
                    },
                    CancellationToken.None);

                savedId = editingId;
                successMessage = $"已更新资源 {updated.Name}";
            }
            else
            {
                var created = await _apiClient.CreateResourceAsync(
                    workspace.Id,
                    new CreateWorkspaceResourceDto
                    {
                        Type = type,
                        Name = name,
                        Endpoint = endpoint,
                        MetadataJson = metadataText.Length == 0 ? null : metadataText,
                        Tags = tags
                    },
                    CancellationToken.None);

                savedId = created.Id;
                successMessage = $"已添加资源 {created.Name}";
            }

            IsResourceEditorOpen = false;
            await LoadDetailAsync(workspace);

            if (savedId is Guid id)
            {
                SelectResourceById(id);
            }

            StatusMessage = successMessage;
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            HandleUnauthorizedWrite("登录已过期，请重新登录。");
        }
        catch (ApiException ex) when (ex.IsForbidden)
        {
            ResourceEditorError = "当前账号没有添加资源或修改资源的权限。";
            StatusMessage = "没有写入权限";
        }
        catch (ApiException ex) when (
            ex.StatusCode == HttpStatusCode.Conflict &&
            ex.Code == "GitDesk.Workspace:DuplicateResourceName")
        {
            ResourceEditorError = "该工作区已有同名资源，请换一个名称。";
            StatusMessage = "资源名称重复";
        }
        catch (ApiException ex)
        {
            ResourceEditorError = AppendDetail(ex.Message, ex.Detail);
            StatusMessage = "保存资源失败";
        }
        catch (Exception ex)
        {
            ResourceEditorError = $"无法连接团队服务：{ex.Message}";
            StatusMessage = "保存资源失败";
        }
        finally
        {
            IsResourceEditorSaving = false;
        }
    }

    [RelayCommand]
    private void RequestDeleteWorkspace()
    {
        var workspace = DetailWorkspace ?? SelectedWorkspace;
        if (workspace is null)
        {
            return;
        }

        _deleteIsWorkspace = true;
        _deleteWorkspaceId = workspace.Id;
        _deleteResourceId = null;
        DeleteConfirmTitle = "删除工作区？";
        DeleteConfirmMessage =
            $"工作区「{workspace.Name}」及其资源将不再显示。该操作由服务端软删除，不能从界面恢复。";
        DeleteConfirmError = string.Empty;
        IsDeleteConfirmOpen = true;
    }

    [RelayCommand]
    private void RequestDeleteResource()
    {
        if (DetailWorkspace is null || SelectedResource is null)
        {
            return;
        }

        _deleteIsWorkspace = false;
        _deleteWorkspaceId = DetailWorkspace.Id;
        _deleteResourceId = SelectedResource.Id;
        DeleteConfirmTitle = "删除资源？";
        DeleteConfirmMessage =
            $"资源「{SelectedResource.Name}」将从工作区移除。该操作由服务端软删除，不能从界面恢复。";
        DeleteConfirmError = string.Empty;
        IsDeleteConfirmOpen = true;
    }

    [RelayCommand]
    private void CancelDelete()
    {
        if (IsDeleting)
        {
            return;
        }

        IsDeleteConfirmOpen = false;
        DeleteConfirmError = string.Empty;
    }

    [RelayCommand]
    private async Task ConfirmDeleteAsync()
    {
        if (IsDeleting)
        {
            return;
        }

        var isWorkspace = _deleteIsWorkspace;
        var workspaceId = _deleteWorkspaceId;
        var resourceId = _deleteResourceId;
        var workspace = DetailWorkspace;

        IsDeleting = true;
        DeleteConfirmError = string.Empty;

        try
        {
            if (isWorkspace)
            {
                if (workspaceId is not Guid id)
                {
                    return;
                }

                await _apiClient.DeleteWorkspaceAsync(id, CancellationToken.None);
                IsDeleteConfirmOpen = false;
                await LoadWorkspacesAsync();
                StatusMessage = "已删除工作区";
            }
            else
            {
                if (workspaceId is not Guid wsId || resourceId is not Guid resId)
                {
                    return;
                }

                await _apiClient.DeleteResourceAsync(wsId, resId, CancellationToken.None);
                IsDeleteConfirmOpen = false;

                if (workspace is not null)
                {
                    await LoadDetailAsync(workspace);
                }

                StatusMessage = "已删除资源";
            }
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            HandleUnauthorizedWrite("登录已过期，请重新登录。");
        }
        catch (ApiException ex) when (ex.IsForbidden)
        {
            DeleteConfirmError = "当前账号没有删除权限。";
        }
        catch (ApiException ex)
        {
            DeleteConfirmError = AppendDetail(ex.Message, ex.Detail);
        }
        catch (Exception ex)
        {
            DeleteConfirmError = $"删除失败：{ex.Message}";
        }
        finally
        {
            IsDeleting = false;
        }
    }

    private void SelectWorkspaceById(Guid id)
    {
        var item = _allWorkspaces.FirstOrDefault(x => x.Id == id);
        if (item is null)
        {
            return;
        }

        SelectedWorkspace = item;
    }

    private void SelectResourceById(Guid id)
    {
        var item = GitResources
            .Concat(DatabaseResources)
            .Concat(SshResources)
            .Concat(DockerResources)
            .FirstOrDefault(x => x.Id == id);

        ApplySelection(item);
    }

    private static List<string> ParseTags(string input, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return [];
        }

        var tags = input
            .Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (tags.Count > 20)
        {
            error = "标签最多 20 个。";
            return [];
        }

        if (tags.Any(x => x.Length > 64))
        {
            error = "单个标签最多 64 个字符。";
            return [];
        }

        return tags;
    }

    private void HandleUnauthorizedWrite(string message)
    {
        IsWorkspaceEditorOpen = false;
        IsResourceEditorOpen = false;
        IsDeleteConfirmOpen = false;
        IsLoginVisible = true;
        LoginError = message;
        ConnectionText = "未登录";
        StatusMessage = message.TrimEnd('。');
        ClearWorkspaces();
    }

    private static string AppendDetail(string message, string? detail)
        => string.IsNullOrWhiteSpace(detail) ? message : $"{message} {detail}";

    private async Task LoadWorkspacesAsync()
    {
        var seq = ++_workspaceLoadSeq;
        IsBusy = true;
        HasError = false;
        IsForbidden = false;
        ErrorMessage = string.Empty;
        ErrorDetail = string.Empty;
        StatusMessage = "正在加载工作区…";

        var keyword = string.IsNullOrWhiteSpace(SearchText) ? null : SearchText.Trim();
        var sorting = BuildWorkspaceSorting();

        try
        {
            var result = await _apiClient.GetWorkspacesAsync(
                keyword,
                sorting,
                _workspaceSkip,
                WorkspacePageSize,
                CancellationToken.None);

            // 当前页被删空时（例如末页最后一个工作区刚被删除）回退一页重新取。
            if (result.Items.Count == 0 && _workspaceSkip > 0)
            {
                _workspaceSkip = Math.Max(0, _workspaceSkip - WorkspacePageSize);
                result = await _apiClient.GetWorkspacesAsync(
                    keyword,
                    sorting,
                    _workspaceSkip,
                    WorkspacePageSize,
                    CancellationToken.None);
            }

            // 排序/搜索连续切换时，只让最后一次请求写界面。
            if (seq != _workspaceLoadSeq)
            {
                return;
            }

            _workspaceTotalCount = result.TotalCount;
            _allWorkspaces.Clear();

            foreach (var dto in result.Items)
            {
                _allWorkspaces.Add(new WorkspaceItemViewModel(dto));
            }

            ApplyFilter();
            UpdateWorkspacePaging(result.TotalCount, result.Items.Count);

            StatusMessage = keyword is null
                ? $"已加载 {result.TotalCount} 个工作区"
                : $"关键字「{keyword}」命中 {result.TotalCount} 个工作区";
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            if (seq != _workspaceLoadSeq)
            {
                return;
            }

            IsLoginVisible = true;
            LoginError = "登录已过期，请重新登录。";
            ConnectionText = "未登录";
            StatusMessage = "登录已过期，请重新登录";
            ClearWorkspaces();
        }
        catch (ApiException ex) when (ex.IsForbidden)
        {
            if (seq != _workspaceLoadSeq)
            {
                return;
            }

            IsForbidden = true;
            ErrorMessage = ex.Message;
            ErrorDetail = ex.Detail ?? string.Empty;
            StatusMessage = "没有读取权限";
            ClearWorkspaces();
        }
        catch (Exception ex)
        {
            if (seq != _workspaceLoadSeq)
            {
                return;
            }

            var apiException = ex as ApiException;
            HasError = true;
            ErrorMessage = apiException?.Message
                ?? "无法连接团队服务。检查网络后重试；本地 Git 不受影响。";
            ErrorDetail = apiException?.Detail ?? ex.Message;
            StatusMessage = "服务连接失败";
            ClearWorkspaces();
        }
        finally
        {
            if (seq == _workspaceLoadSeq)
            {
                IsBusy = false;
                RefreshState();
            }
        }
    }

    private async Task LoadDetailAsync(WorkspaceItemViewModel workspace, bool keepHeader = false)
    {
        _detailCts?.Cancel();
        var cts = new CancellationTokenSource();
        _detailCts = cts;

        IsDetailBusy = true;
        HasDetailError = false;
        DetailErrorMessage = string.Empty;
        DetailErrorDetail = string.Empty;
        ClearDetailData(keepHeader);
        DetailName = workspace.Name;
        DetailDescription = workspace.Description;
        DetailStatusText = workspace.StatusText;
        DetailUpdatedText = workspace.UpdatedText;
        StatusMessage = keepHeader
            ? $"正在加载 {workspace.Name} 的资源…"
            : $"正在加载 {workspace.Name}…";

        try
        {
            var detail = await _apiClient.GetWorkspaceAsync(workspace.Id, cts.Token);
            var tag = string.IsNullOrWhiteSpace(ResourceTagFilter) ? null : ResourceTagFilter.Trim();
            var keyword = string.IsNullOrWhiteSpace(ResourceKeyword) ? null : ResourceKeyword.Trim();
            var sorting = BuildResourceSorting();
            var resources = await _apiClient.GetResourcesAsync(
                workspace.Id,
                keyword,
                tag,
                sorting,
                _resourceSkip,
                ResourcePageSize,
                cts.Token);

            // 当前页被删空时（例如末页最后一条资源刚被删除）回退一页重新取。
            if (resources.Items.Count == 0 && _resourceSkip > 0)
            {
                _resourceSkip = Math.Max(0, _resourceSkip - ResourcePageSize);
                resources = await _apiClient.GetResourcesAsync(
                    workspace.Id,
                    keyword,
                    tag,
                    sorting,
                    _resourceSkip,
                    ResourcePageSize,
                    cts.Token);
            }

            if (cts.IsCancellationRequested || SelectedWorkspace?.Id != workspace.Id)
            {
                return;
            }

            DetailName = detail.Name;
            DetailDescription = string.IsNullOrWhiteSpace(detail.Description)
                ? "未填写描述"
                : detail.Description;
            DetailStatusText = detail.IsActive ? "启用" : "已禁用";
            DetailUpdatedText = (detail.LastModificationTime ?? detail.CreationTime)
                .ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm");
            DetailCountText = BuildResourceCountText(resources.TotalCount, tag, keyword);
            var hasFilter = tag is not null || keyword is not null;
            ResourceEmptyTitle = keyword is not null
                ? $"没有匹配「{keyword}」的资源"
                : tag is not null
                    ? $"没有标签为「{tag}」的资源"
                    : "这个工作区还没有资源";
            ResourceEmptyHint = hasFilter
                ? "换一个关键字或标签，或清除筛选查看全部资源。"
                : "添加 Git 仓库、数据库、SSH 主机或 Docker 端点，团队即可在同一处查看连接信息。";

            GitResources.Clear();
            DatabaseResources.Clear();
            SshResources.Clear();
            DockerResources.Clear();

            foreach (var dto in resources.Items)
            {
                var item = new ResourceItemViewModel(dto);
                switch (dto.Type)
                {
                    case 1:
                        GitResources.Add(item);
                        break;
                    case 2:
                        DatabaseResources.Add(item);
                        break;
                    case 3:
                        SshResources.Add(item);
                        break;
                    case 4:
                        DockerResources.Add(item);
                        break;
                }
            }

            HasResources = resources.Items.Count > 0;
            ShowNoResources = !HasResources;
            UpdateResourcePaging(resources.TotalCount, resources.Items.Count);
            if (tag is null && keyword is null)
            {
                // 筛选结果不能覆盖列表上的资源总数。
                workspace.UpdateResourceCount(resources.TotalCount);
            }

            if (HasResources)
            {
                ApplySelection(GitResources.FirstOrDefault()
                    ?? DatabaseResources.FirstOrDefault()
                    ?? SshResources.FirstOrDefault()
                    ?? DockerResources.FirstOrDefault());
            }
            else
            {
                ApplySelection(null);
            }

            if (_pendingDetailStatusId == workspace.Id && _pendingDetailStatusMessage is not null)
            {
                StatusMessage = _pendingDetailStatusMessage;
                _pendingDetailStatusId = null;
                _pendingDetailStatusMessage = null;
            }
            else
            {
                StatusMessage = $"已加载 {workspace.Name}";
            }
        }
        catch (OperationCanceledException)
        {
            // A newer selection owns the detail pane now.
        }
        catch (ApiException ex) when (ex.IsUnauthorized)
        {
            IsLoginVisible = true;
            LoginError = "登录已过期，请重新登录。";
            ConnectionText = "未登录";
            StatusMessage = "登录已过期";
        }
        catch (Exception ex)
        {
            if (SelectedWorkspace?.Id == workspace.Id)
            {
                var apiException = ex as ApiException;
                HasDetailError = true;
                DetailErrorMessage = apiException?.Message
                    ?? "工作区加载失败。检查网络后重试。";
                DetailErrorDetail = apiException?.Detail ?? ex.Message;
                ShowNoResources = false;
                StatusMessage = "工作区加载失败";
            }
        }
        finally
        {
            if (SelectedWorkspace?.Id == workspace.Id)
            {
                IsDetailBusy = false;
                ShowNoResources = !HasResources && !HasDetailError;
            }
        }
    }

    private void ApplySelection(ResourceItemViewModel? value)
    {
        foreach (var item in GitResources)
        {
            item.IsSelected = ReferenceEquals(item, value);
        }

        foreach (var item in DatabaseResources)
        {
            item.IsSelected = ReferenceEquals(item, value);
        }

        foreach (var item in SshResources)
        {
            item.IsSelected = ReferenceEquals(item, value);
        }

        foreach (var item in DockerResources)
        {
            item.IsSelected = ReferenceEquals(item, value);
        }

        SelectedResource = value;
    }

    /// <summary>
    /// 工作区列表只保留服务端返回的当前页；筛选已下推到服务端，这里只同步列表与选中项。
    /// 选中项在 <c>_isApplyingFilter</c> 关闭后再赋值，让选中变化正常触发详情加载。
    /// </summary>
    private void ApplyFilter()
    {
        var selected = SelectedWorkspace ?? DetailWorkspace;

        _isApplyingFilter = true;
        SelectedWorkspace = null;
        Workspaces.Clear();

        foreach (var item in _allWorkspaces)
        {
            Workspaces.Add(item);
        }

        _isApplyingFilter = false;

        var target = selected is not null && Workspaces.Contains(selected)
            ? selected
            : (Workspaces.Count > 0 ? Workspaces[0] : null);

        if (target is not null)
        {
            SelectedWorkspace = target;
            RefreshState();
            return;
        }

        if (_workspaceTotalCount == 0)
        {
            DetailWorkspace = null;
            Breadcrumb = "团队工作区";
            ClearDetail();
        }

        RefreshState();
    }

    private void UpdateWorkspacePaging(int totalCount, int itemCount)
    {
        var pageCount = totalCount <= 0
            ? 1
            : (totalCount + WorkspacePageSize - 1) / WorkspacePageSize;
        var pageIndex = _workspaceSkip / WorkspacePageSize + 1;

        WorkspacePageText = $"第 {pageIndex} / {pageCount} 页（共 {totalCount} 个）";
        CanPrevWorkspacePage = _workspaceSkip > 0;
        CanNextWorkspacePage = _workspaceSkip + itemCount < totalCount;
    }

    private void RefreshState()
    {
        HasWorkspaces = Workspaces.Count > 0;
        var hasKeyword = !string.IsNullOrWhiteSpace(SearchText);
        IsEmpty = !IsBusy && !HasError && !IsForbidden && !IsLoginVisible &&
                  _workspaceTotalCount == 0 && !hasKeyword;
        IsNoSearchResult = !IsBusy && !HasError && !IsForbidden && !IsLoginVisible &&
                           _workspaceTotalCount == 0 && hasKeyword;
        WorkspaceSummaryText = _workspaceTotalCount == 0
            ? (hasKeyword ? "没有匹配的工作区" : "还没有团队工作区")
            : $"共 {_workspaceTotalCount} 个工作区，当前显示 {Workspaces.Count} 个";
    }

    private static string BuildResourceCountText(int totalCount, string? tag, string? keyword)
    {
        var text = $"{totalCount} 个资源";
        var suffixes = new List<string>();

        if (tag is not null)
        {
            suffixes.Add($"标签 {tag}");
        }

        if (keyword is not null)
        {
            suffixes.Add($"关键字 {keyword}");
        }

        return suffixes.Count == 0
            ? text
            : $"{text}（{string.Join("，", suffixes)}）";
    }

    /// <summary>
    /// 资源列表分页状态：总数来自服务端 totalCount（筛选时是筛选后的总数），
    /// 页码按当前 skip 推导，末页判断用 skip + 本页条数与总数比较。
    /// </summary>
    private void UpdateResourcePaging(int totalCount, int itemCount)
    {
        ResourceTotalCount = totalCount;

        var pageCount = totalCount <= 0
            ? 1
            : (totalCount + ResourcePageSize - 1) / ResourcePageSize;
        var pageIndex = _resourceSkip / ResourcePageSize + 1;

        ResourcePageText = $"第 {pageIndex} / {pageCount} 页（共 {totalCount} 条）";
        CanPrevResourcePage = _resourceSkip > 0;
        CanNextResourcePage = _resourceSkip + itemCount < totalCount;
    }

    private void ClearWorkspaces()
    {
        _allWorkspaces.Clear();
        _workspaceTotalCount = 0;
        _workspaceSkip = 0;
        _isApplyingFilter = true;
        Workspaces.Clear();
        SelectedWorkspace = null;
        _isApplyingFilter = false;
        DetailWorkspace = null;
        WorkspacePageText = string.Empty;
        CanPrevWorkspacePage = false;
        CanNextWorkspacePage = false;
        RefreshState();
    }

    private void ClearDetail()
    {
        _detailCts?.Cancel();
        ClearDetailData(keepHeader: false);
    }

    private void ClearDetailData(bool keepHeader)
    {
        if (!keepHeader)
        {
            DetailName = string.Empty;
            DetailDescription = string.Empty;
            DetailStatusText = string.Empty;
            DetailUpdatedText = string.Empty;
        }

        DetailCountText = string.Empty;
        if (!keepHeader)
        {
            ResourceTotalCount = 0;
            ResourcePageText = string.Empty;
            CanPrevResourcePage = false;
            CanNextResourcePage = false;
        }

        GitResources.Clear();
        DatabaseResources.Clear();
        SshResources.Clear();
        DockerResources.Clear();
        HasResources = false;
        ShowNoResources = false;
        HasDetailError = false;
        DetailErrorMessage = string.Empty;
        DetailErrorDetail = string.Empty;
        ApplySelection(null);
        IsDetailBusy = false;
    }
}
