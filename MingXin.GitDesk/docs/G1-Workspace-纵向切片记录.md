# G1 · Workspace 纵向切片落地记录
> 项目：MingXin.GitDesk  
> 日期：2026-11-18  
> 范围：PRD `SRV-03` 第一刀下半段，已完成「团队工作区」元数据 CRUD、「工作区资源注册」元数据 CRUD 与 Workspace 模块权限闭环；资源仅登记仓库、数据库、SSH 主机、Docker 端点元数据，不存凭据明文、不存仓库内容。  
> 基线：.NET 10 · ABP v10.6.1 · DDD 五层 · EF Core 10 Fluent + Migration · 桌面只走 RESTful API。

---

## 1. 本切片交付内容

### 1.1 领域层

| 项目 | 文件 | 说明 |
| --- | --- | --- |
| `MingXin.GitDesk.Workspace.Domain.Shared` | `TeamWorkspaceConsts.cs` | `Name` 最大 128，`Description` 最大 512 |
| `MingXin.GitDesk.Workspace.Domain` | `TeamWorkspace.cs` | `FullAuditedAggregateRoot<Guid>` + `IMultiTenant`；字段 `TenantId`、`Name`、`Description`、`IsActive`；含 `SetName`、`SetDescription`、`Activate`、`Deactivate` |

### 1.2 应用契约层

| 文件 | 说明 |
| --- | --- |
| `TeamWorkspaceDto.cs` | 输出 DTO，含审计字段 |
| `CreateTeamWorkspaceDto.cs` | 创建入参，`Name` 必填、非空白、≤128 |
| `UpdateTeamWorkspaceDto.cs` | 更新入参，`Name`、`Description`、`IsActive` |
| `ITeamWorkspaceAppService.cs` | `GetAsync`、`GetListAsync`、`CreateAsync`、`UpdateAsync`、`DeleteAsync` |

### 1.3 应用层

`TeamWorkspaceAppService`：

- 注入 `IRepository<TeamWorkspace, Guid>` 与 `ICurrentTenant`
- 创建时使用 `GuidGenerator.Create()` + `CurrentTenant.Id`
- 列表使用 `GetPagedListAsync` + `GetCountAsync`，默认按 `Name` 排序
- 更新时统一走聚合根方法，不直接改字段
- 删除使用 ABP 仓储软删除

### 1.4 持久化层

- `WorkspaceDbContext` 新增 `DbSet<TeamWorkspace> TeamWorkspaces`
- 映射表 `Workspaces`
- `Name` 必填、`nvarchar(128)`、索引 `IX_Workspaces_Name`
- `Description` 可空、`nvarchar(512)`
- Migration：`20261118033507_InitialWorkspace`、`20261118045524_InitialWorkspaceResources`
- 已执行 `dotnet ef database update`，数据库 `GitDesk` 已存在 `Workspaces`、`WorkspaceResources` 表

### 1.5 HTTP 层

显式控制器 `TeamWorkspacesController`，路由 `api/workspaces`：

| 方法 | 路径 | 成功状态 | 说明 |
| --- | --- | --- | --- |
| `GET` | `/api/workspaces/{id}` | 200 | 详情 |
| `GET` | `/api/workspaces` | 200 | 分页列表，支持 `skipCount`、`maxResultCount`、`sorting` |
| `POST` | `/api/workspaces` | 201 | 创建，返回 `Location` |
| `PUT` | `/api/workspaces/{id}` | 200 | 更新 |
| `DELETE` | `/api/workspaces/{id}` | 204 | 软删除 |

> `WorkspaceApplicationModule` 已从 `ConfigureAutoApiControllers` 移除，避免与显式控制器重复注册路由。

### 1.6 工作区资源注册

资源注册用于把工作区下的 Git 仓库、数据库、SSH 主机、Docker 端点登记为统一资源，第一版只保存元数据。

| 层 | 文件 | 说明 |
| --- | --- | --- |
| Domain.Shared | `WorkspaceResourceType.cs` | 枚举：`GitRepository=1`、`Database=2`、`SshHost=3`、`DockerEndpoint=4` |
| Domain.Shared | `WorkspaceResourceConsts.cs` | `Name` 128、`Endpoint` 512、`Tag` 64、`TagCount` 20、`TagsJson` 2048、`MetadataJson` 4096 |
| Domain | `WorkspaceResource.cs` | `FullAuditedAggregateRoot<Guid>` + `IMultiTenant`；字段 `TenantId`、`WorkspaceId`、`Type`、`Name`、`Endpoint`、`MetadataJson`、`TagsJson`、`IsEnabled` |
| Contracts | `WorkspaceResourceDto.cs` | 输出 DTO，`Tags` 为 `List<string>` |
| Contracts | `CreateWorkspaceResourceDto.cs` | 创建入参 |
| Contracts | `UpdateWorkspaceResourceDto.cs` | 更新入参 |
| Contracts | `WorkspaceResourceListInput.cs` | 分页 + 可选 `Type` 筛选 |
| Application | `WorkspaceResourceAppService.cs` | 创建前校验工作区存在；列表内存排序分页；更新走聚合根 setter；删除软删除 |
| EFCore | `WorkspaceDbContext.cs` | `DbSet<WorkspaceResource>`，表 `WorkspaceResources`，`(WorkspaceId,Type)` 与 `(WorkspaceId,Name)` 索引 |
| HttpApi | `WorkspaceResourcesController.cs` | 路由 `api/workspaces/{workspaceId}/resources` |

资源约束：

- `Type` 必须是四类枚举之一。
- `Name`、`Endpoint` 非空且不超长。
- `MetadataJson` 必须是合法 JSON，且不得写入用户名、密码、私钥、Token 等凭据。
- `Tags` 去重、忽略空白、单标签 ≤64、最多 20 个；第一版以 `TagsJson` 字符串随资源保存，暂不拆独立标签表。

### 1.7 应用层集成测试

| 项目 | 文件 | 说明 |
| --- | --- | --- |
| `test/MingXin.GitDesk.Application.Tests` | `Workspace/WorkspaceApplicationTestModule.cs` | 装载 `WorkspaceApplicationModule`、`WorkspaceEntityFrameworkCoreModule`、`GitDeskTestBaseModule`；EF InMemory，唯一库名，启动时 `EnsureCreated` |
| `test/MingXin.GitDesk.Application.Tests` | `Workspace/WorkspaceResourceAppServiceTests.cs` | 覆盖资源 CRUD、类型筛选、详情、带标签更新、禁用、删除、工作区不存在、非法 `MetadataJson`、标签超限 |

测试选择说明：

- 初版尝试 `Volo.Abp.EntityFrameworkCore.Sqlite` + `SqliteConnection`，但当前环境还原该包失败；改用 `Microsoft.EntityFrameworkCore.InMemory`，测试不依赖真实 SQL Server，也不产生本地数据库文件。
- InMemory 不支持事务，但本组测试的 `WithUnitOfWorkAsync` 路径在当前 ABP 版本下可正常执行；未额外引入 SQLite 或真实 SQL Server。
- 测试基座 `GitDeskTestBaseModule` 使用 `AddAlwaysAllowAuthorization()`，本组测试只验证应用逻辑，不验证权限。

### 1.8 构建环境修复

`dotnet restore` 曾对所有项目报：

```text
error : Value cannot be null. (Parameter 'path1')
  at NuGet.Common.NuGetEnvironment.CalculateFolderPath
  at NuGet.Configuration.XPlatMachineWideSetting..ctor()
  at NuGet.Build.Tasks.GetRestoreSettingsTask.Execute()
```

定位过程：

- 报错与具体包无关；单独还原 `MingXin.GitDesk.Workspace.Domain.Shared`、甚至在临时目录新建空 `net10.0` 项目还原，同样失败。
- 当前 `dotnet --version` 为 `11.0.100`；机器同时安装了 `10.0.401`。
- 用 SDK 10.0.401 还原同一空项目成功，确认是 SDK 11.0.100 的 NuGet 还原路径解析问题，不是解决方案或包配置问题。

修复：

- 在 `MingXin.GitDesk` 根新增 `global.json`，固定 `10.0.401`，`rollForward: latestPatch`。
- 修复后 `dotnet restore`、`dotnet build`、`dotnet test` 均正常。

### 1.9 模块权限与 Swagger Bearer

Workspace 模块已接入 ABP 权限定义，控制器从匿名可访问改为按权限点授权。

| 层 | 文件 | 说明 |
| --- | --- | --- |
| Domain.Shared | `Permissions/WorkspacePermissions.cs` | 权限组 `GitDesk.Workspace`；`TeamWorkspaces` 与 `Resources` 各有 `Default`、`Create`、`Update`、`Delete` |
| Contracts | `Permissions/WorkspacePermissionDefinitionProvider.cs` | 注册两级权限并绑定 `WorkspaceLocalizationResource` |
| Contracts | `WorkspaceApplicationContractsModule.cs` | 新增模块，依赖 `AbpAuthorizationModule` |
| Domain | `Data/WorkspacePermissionDataSeedContributor.cs` | 为内置 `admin` 角色授予 Workspace 全部权限 |
| Domain.Shared | `Localization/WorkspaceLocalizationResource.cs` | `[LocalizationResourceName("Workspace")]` |
| Domain.Shared | `Localization/Workspace/en.json`、`zh-Hans.json` | 权限组与权限点显示名 |
| HttpApi | `TeamWorkspacesController.cs` | 读 `Default`、增 `Create`、改 `Update`、删 `Delete` |
| HttpApi | `WorkspaceResourcesController.cs` | 读 `Default`、增 `Create`、改 `Update`、删 `Delete` |
| 测试 | `Workspace/WorkspacePermissionDefinitionTests.cs` | 校验权限组、工作区创建权限、资源删除权限均已注册 |

权限点：

```text
GitDesk.Workspace
├─ TeamWorkspaces
│  ├─ Default
│  ├─ Create
│  ├─ Update
│  └─ Delete
└─ Resources
   ├─ Default
   ├─ Create
   ├─ Update
   └─ Delete
```

Swagger 已在 `GitDeskWebModule.ConfigureSwaggerServices` 增加 Bearer 安全定义：

```text
securitySchemes.Bearer = http / bearer / JWT
security = [{ "Bearer": [] }]
```

Swagger UI 的 Authorize 按钮可直接输入 OpenIddict `access_token`。`Microsoft.OpenApi 2.7.5` 下安全需求使用 `OpenApiSecuritySchemeReference`，字典值类型为 `List<string>`。

权限种子注册方式：

- `WorkspacePermissionDataSeedContributor` 不再实现 `ITransientDependency`，避免被应用层测试的 `IDataSeeder` 自动拉起。
- `GitDeskDbMigratorModule.ConfigureServices` 同时注册具体类型与 `IDataSeedContributor`，仅在 DbMigrator 运行时执行。
- 这样应用层测试使用 EF InMemory、无权限存储时也能正常启动；权限种子由部署阶段的 DbMigrator 负责。

验证结果：

- `GET /api/workspaces` 匿名请求返回 `401`。
- `/swagger/v1/swagger.json` 已输出 `components.securitySchemes.Bearer` 与全局 `security`。
- Swagger 已收录工作区与资源全部端点。
- `GitDesk_App` 与 `GitDesk_Swagger` 客户端已写入 `appsettings.json` 和 DbMigrator 配置，执行 DbMigrator 后完成种子。
- admin 使用 password grant 获取 `access_token`，`GET /api/workspaces` 返回 `200`；`POST` 创建返回 `201`，`DELETE` 返回 `204`。
- 注册无角色的 `viewer` 用户并获取令牌后，`GET /api/workspaces` 返回 `403`；验证后已删除该测试用户。
- 当前 `Workspaces`、`WorkspaceResources` 已无业务数据。

> 真实令牌链路已闭环：匿名 `401`、admin `200`、无权限用户 `403`。

### 1.10 Web 端到端自动化测试

将手工验证固化为 `WebApplicationFactory` 自动化测试，测试宿主机内发起真实 HTTP 请求，不绕过授权。

| 项目 | 文件 | 说明 |
| --- | --- | --- |
| `test/MingXin.GitDesk.Web.Tests` | `GitDeskWebTestBase.cs` | 继承 `AbpWebApplicationFactoryIntegratedTest<Program>`；覆盖 `ConfigureWebHost`，把 ABP 测试基座强制的 `Production` 改为 `Development` |
| `test/MingXin.GitDesk.Web.Tests` | `GitDeskWebTestModule.cs` | 恢复真实 `IAuthorizationService` / `IPermissionChecker`；为 admin 写入 `R` 与 `U` 两种 Workspace 权限种子；不再注册测试认证方案 |
| `test/MingXin.GitDesk.Web.Tests` | `Workspace/WorkspaceAuthorizationEndpointTests.cs` | 真实 OpenIddict 令牌的 5 项授权测试 |
| `test/MingXin.GitDesk.Web.Tests` | `Workspace/WorkspaceResourceEndpointTests.cs` | 资源端点 3 项测试：admin CRUD、匿名 401、无权限 403 |

测试用例：

| 测试 | 断言 |
| --- | --- |
| `Host_Environment_Should_Be_Development` | 测试宿主环境为 `Development`，防止 `UseErrorPage` 回归 |
| `Admin_Permission_Grant_Should_Exist` | `IPermissionManager.GetAsync(..., "R", "admin").IsGranted == true` |
| `Anonymous_Request_Should_Return_401` | 匿名 `GET /api/workspaces` 返回 `401` |
| `Admin_Token_Should_Return_200` | admin 通过 `/connect/token` 获取真实令牌，`GET /api/workspaces` 返回 `200` |
| `User_Without_Permission_Should_Return_403` | 注册无角色 `viewer`，获取真实令牌后 `GET /api/workspaces` 返回 `403` |

资源端点测试：

| 测试 | 断言 |
| --- | --- |
| `Admin_Resource_Crud_Should_Work` | admin 创建资源 `201`、类型筛选列表 `200`、详情 `200`、带标签更新 `200`、删除资源 `204`、删除工作区 `204` |
| `Anonymous_Resource_List_Should_Return_401` | 匿名 `GET /api/workspaces/{id}/resources` 返回 `401` |
| `User_Without_Permission_Should_Return_403` | 唯一用户名注册无角色用户，获取真实令牌后资源列表返回 `403` |

关键实现：

- 测试类构造函数把 `Client.BaseAddress` 设为 `https://localhost`，否则 OpenIddict 拒绝 `This server only accepts HTTPS requests.`。
- `/connect/token` 使用 `application/x-www-form-urlencoded`，参数 `grant_type=password`、`client_id=GitDesk_App`、`scope=GitDesk offline_access`。
- `/api/account/register` 的 payload 必须带 `appName = "GitDesk"`。
- 测试库用 SQLite；`GitDeskEntityFrameworkCoreTestModule.CreateWorkspaceTables` 通过 `WorkspaceDbContext.Database.GenerateCreateScript()` 建 `Workspaces`、`WorkspaceResources` 表。
- `WorkspaceDbContext.MetadataJson` 去掉 SQL Server 专用 `HasColumnType("nvarchar(max)")`，改为普通 `Property`，避免 SQLite 建表报 `near "max": syntax error`。

排障记录：

- 初版测试使用 `AddAlwaysAllowAuthorization()`，权限被绕过，无法验证 401/403。
- 第二版用 `X-Test-User` 合成 principal，真实 `PermissionChecker` 不识别该身份，admin 也返回 `302`；该方案已废弃并删除 `TestAuthenticationHandler.cs`。
- 第三版改为测试宿主机内请求 `/connect/token` 获取真实 OpenIddict 令牌。
- 匿名 401 与 viewer 403 曾返回 `302 Found`，`Location=/Error?httpStatusCode=401/403`。根因是 ABP `AbpWebApplicationFactoryIntegratedTest.ConfigureWebHost` 强制 `HostingEnvironment.EnvironmentName = "Production"`，生产环境启用 `UseErrorPage()`，即 `UseStatusCodePagesWithRedirects("~/Error?httpStatusCode={0}")`。
- 修复：在测试基座 `ConfigureWebHost` 中先调用 `base.ConfigureWebHost(builder)`，再 `builder.UseEnvironment("Development")` 并在其后追加 `ConfigureAppConfiguration` 覆盖环境名；最终 401/403 返回真实状态码。

验证结果：`WorkspaceAuthorizationEndpointTests` 5 通过、`WorkspaceResourceEndpointTests` 3 通过，共 8 通过 / 0 失败；Web 测试项目全部 9 通过 / 0 失败。

### 1.11 Avalonia 只读纵向切片与界面验证

工程：`src/modules/Desk/MingXin.GitDesk.Desktop`，`WinExe`、`net10.0`、Avalonia 11.3.23、CommunityToolkit.Mvvm 8.4.2，已加入 `MingXin.GitDesk.slnx`。

已实现：

- `AppShell` 三栏结构：左侧导航与团队工作区列表、中部详情与资源分组、右侧 Inspector、底部状态栏。
- 登录覆盖层：支持环境变量令牌自动登录，也支持 admin 账号密码登录；令牌过期回到登录态。
- 真实接口：`GET /api/workspaces`、`GET /api/workspaces/{id}`、`GET /api/workspaces/{id}/resources`。
- 资源分组：Git 仓库、数据库、SSH 主机、Docker 端点四组，显示名称、端点、标签与启用状态。
- Inspector：显示资源类型、端点、标签与格式化后的 `metadataJson`。
- 主题：浅色、深色、跟随系统三档；由 `ThemeCombo.SelectionChanged` 直接设置 `Application.RequestedThemeVariant`，不依赖 `ThemeModeIndex` 绑定是否回写。

本轮修正：

1. 资源行由四个独立 `ListBox` 改为 `ItemsControl + Button + IsSelected`，由 `MainWindowViewModel.SelectResourceItem` 统一维护唯一选中项，解决多个分组同时高亮。
2. 主题切换增加代码后置事件处理，避免 ComboBox 视觉选择变化但 ViewModel 绑定未回写导致主题不切换。
3. 移除 `App.axaml` 的静态 `RequestedThemeVariant="Light"`，改为窗口构造时设置初始浅色，运行时可切换。

真实界面验证：

- 登录后自动加载 3 个团队工作区，选中「GitDesk 桌面端」。
- 详情显示 4 个资源：Git 2、数据库 1、SSH 1、Docker 0。
- 点击「团队元数据库」后，仅该行保持选中高亮，Git 行恢复普通态；Inspector 切换为数据库资源，显示 `postgres://10.10.0.21:5432/gitdesk`、标签 `dev · postgres` 与格式化 JSON。
- 主题菜单选择「深色」后界面切换为深色；选择「浅色」后恢复浅色，状态栏显示「已切换到浅色主题」。
- 桌面项目编译 0 错误 / 0 警告。

尚未验证：

- 真实空租户（0 个工作区）尚未在桌面端点验：当前登录租户已有 3 个工作区。搜索无结果态已验证；真正 `IsEmpty` 分支只由代码路径覆盖。
- 离线态、服务端 5xx、资源详情局部失败尚未逐个在真实界面点验。
- 列表资源数仍显示实际计数，但服务端列表尚未返回 `resourceCount`，当前由详情接口回填，存在逐行请求风险。
- 资源列表当前为内存分页，大资源量下需要数据库分页。

### 1.12 界面状态点验与搜索一致性修复

本轮按真实桌面入口逐项点验，修复了两个界面缺陷：

1. 搜索过滤时 `Workspaces.Clear()` 会触发 `ListBox` 选中项归零，导致已选详情被清空；同时重建列表后 `ListBox` 可能自动选中第一条，出现“列表高亮 A、详情仍是 B”的不一致。
   - 修复：新增 `DetailWorkspace` 保存详情归属；`ApplyFilter` 在 `_isApplyingFilter` 保护下重建列表。
   - 若原选中项仍在结果中，恢复原选中并保留详情；若原选中项被过滤掉且结果非空，选中第一条并加载其详情；若无结果，保留详情但列表显示“没有匹配的工作区”。
   - 详情区可见性从 `SelectedWorkspace` 改为 `DetailWorkspace`，避免过滤时详情被误隐藏。
2. 搜索无结果时仍显示“还没有团队工作区”，语义错误。
   - 新增 `IsNoSearchResult`，仅当已有工作区、当前结果为 0 且搜索词非空时显示“没有匹配的工作区 / 试试更短的关键词，或清空搜索查看全部工作区。”
   - `IsEmpty` 改为只在 `_allWorkspaces.Count == 0` 时成立。
3. 401 后状态栏仍停留在加载文案。
   - 401 分支补 `StatusMessage = "登录已过期，请重新登录"`。

真实界面验证：

| 场景 | 操作 | 结果 |
|---|---|---|
| 搜索命中 | 搜索框输入 `RCS` | 3 个工作区显示 1 个；自动选中「RCS 主控仓库」，面包屑与详情同步切换，资源 5 个 |
| 搜索无结果 | 输入 `ZZZ` | 列表显示“没有匹配的工作区”；摘要“当前显示 0 个”；详情保留原工作区 |
| 清空搜索 | `Ctrl+A` + 退格 | 恢复 3 个工作区；原详情对应工作区重新高亮 |
| 退出登录 | 详情「退出」按钮，键盘 Enter | 登录覆盖层出现，提示“已退出当前会话”，连接状态“未登录”，工作区与详情清空 |
| 401 过期 | 以无效令牌启动后请求列表 | 登录覆盖层出现，提示“登录已过期，请重新登录”，连接状态“未登录”，状态栏同步为登录过期 |
| 403 无权限 | 新建 `viewer2` 用户并以账号密码登录 | 显示“没有读取权限 / GitDesk.Workspace.TeamWorkspaces / 重新检查”，连接状态“已连接”；验证后已删除该测试用户 |

构建与测试：全解决方案编译 0 错误 / 0 警告；Domain 7、Application 4、EntityFrameworkCore 6、Web 9，合计 26 通过 / 0 失败。

点验方式说明：本机多显示器与 DPI 缩放下，`cu.click` 的视觉落点与 Avalonia 命中点存在偏移，内容区鼠标点击不稳定；本轮改用键盘 `Tab` 聚焦、`Enter` 触发完成所有按钮点验，命令链路与界面反馈均为真实执行结果。

### 1.13 写路径落地、真实界面点验与全新库迁移缺口

本轮把桌面端从只读升级为可写，并处理了一次“重建数据库后工作区接口 500”的真实缺陷。

**桌面写路径**

- `GitDeskApiClient` 新增工作区与资源的 `CREATE / UPDATE / DELETE`；统一 `SendJsonAsync<T>`、`SendNoContentAsync`、`EnsureSuccessAsync`，401 清 token 并回登录层，其他错误转成可读消息。
- 新增 `CreateWorkspaceDto`、`UpdateWorkspaceDto`、`CreateWorkspaceResourceDto`、`UpdateWorkspaceResourceDto`。
- `MainWindowViewModel` 新增编辑器状态、删除确认状态、`ResourceTypeOptions` 和 12 个写命令；保存后重新加载列表/详情并按 id 恢复选中。
- 客户端校验：工作区名称必填且 ≤128、说明 ≤512；资源名称 ≤128、端点必填且 ≤512、标签逗号分隔去重最多 20 个且单个 ≤64、元数据必须是合法 JSON 且 ≤4096。
- `MainWindow.axaml` 新增工作区编辑、资源编辑、删除确认三个模态；详情头增加添加资源/编辑/删除/刷新/退出；空资源态增加“添加第一个资源”。

**真实界面点验（已完成部分）**

| 场景 | 操作 | 结果 |
|---|---|---|
| 新建工作区 | 新建 `Avalonia 写路径验证`，说明 `验证工作区创建、编辑与资源写路径` | 保存成功；列表新增并选中，详情显示启用、0 个资源，空态卡片与面包屑同步 |
| 添加资源 | `验证仓库`，Git 仓库，`git@gitlab.local:gitdesk/verify.git`，标签 `verify, avalonia`，元数据 `{"owner":"qa"}` | 保存成功；资源数 1、Git 分组出现、Inspector 正常、状态栏“已添加资源 验证仓库” |
| 编辑资源 | 名称改 `验证仓库-改`，标签增加 `edited` | 保存成功；Inspector 标签 `avalonia · edited · verify`，状态栏“已更新资源 验证仓库-改” |
| 编辑工作区 | 预置 `界面删除验证`，在界面改名为 `界面删除验证-改` | 保存成功；面包屑、列表、详情同步，状态栏“已更新工作区 界面删除验证-改” |
| 删除资源 | 删除预置资源 `界面删除资源` | 成功；资源数回到 0、空资源态出现、Inspector 回到“选择一个资源查看连接信息”，状态栏“已删除资源” |
| 删除工作区 | 删除 `界面删除验证-改` | 成功；左侧回到“还没有团队工作区”空态，状态栏“已删除工作区” |

**界面缺陷与修复（本轮新增）**

1. **工作区删除后详情残留**：删除成功后左侧列表已清空，但右侧详情仍显示被删除的工作区，面包屑也保留旧名称。根因是 `ApplyFilter()` 在处理空结果时于 `_isApplyingFilter = true` 内把 `SelectedWorkspace` 置空，选中变更回调被抑制，`DetailWorkspace`、`Breadcrumb` 和详情字段都没有同步清空。修复方式：在 `_allWorkspaces.Count == 0` 的空列表分支显式设置 `DetailWorkspace = null`、`Breadcrumb = "团队工作区"` 并调用 `ClearDetail()`；搜索无结果但租户仍有工作区时继续保留当前详情，不改变既有行为。
2. **删除确认弹窗焦点缺陷**：弹窗打开后焦点不在弹窗内，Tab 会回到背景控件，Enter 会触发背景按钮。修复方式：确认按钮启用 `IsDefault="True"`，取消按钮启用 `IsCancel="True"`；打开弹窗时由 `MainWindow.axaml.cs` 记录原焦点并把焦点移到“确认删除”，关闭后恢复到原控件（原控件不可用时回到“新建工作区”）；弹窗期间拦截 Tab，在“确认删除”和“取消”之间循环，避免焦点逃逸。

修复后桌面工程 `dotnet build`：0 错误 / 0 警告；全解决方案测试仍为 26 通过 / 0 失败。由于复验过程中桌面控制被用户按 Escape 取消，上述两项修复尚未取得修复后的真实界面截图证据，列为下一轮开工第一项复验。


**全新库迁移缺口（已修复）**

重建 `GitDesk` 库后只出现 43 张基础表，`__EFMigrationsHistory` 仅有 `20261118022902_Initial`，`GET /api/workspaces` 持续 500。根因是 `GitDeskDbMigrationService` 虽遍历 `IGitDeskDbSchemaMigrator`，但全局 `GitDeskDbContext` 不包含 Workspace 实体，工作区模块的 `WorkspaceDbContext` 没有迁移入口。

修复：

1. `MingXin.GitDesk.EntityFrameworkCore` 引用 `MingXin.GitDesk.Workspace.EntityFrameworkCore`；
2. `EntityFrameworkCoreGitDeskDbSchemaMigrator` 在迁移全局 DbContext 后，显式解析 `WorkspaceDbContext` 并执行 `Database.MigrateAsync()`；
3. `GitDeskDbMigratorModule` 依赖 `WorkspaceEntityFrameworkCoreModule`，确保 `WorkspaceDbContext` 在迁移器 DI 中可用；
4. `WorkspaceDbContext` 标注 `[ConnectionStringName("Default")]`，避免连接串解析歧义。

修复后同一迁移器一次执行成功，`Workspaces`、`WorkspaceResources` 建表完成，迁移历史新增：

```text
20261118033507_InitialWorkspace
20261118045524_InitialWorkspaceResources
```

**REST 写路径与删除闭环**

在重建后的空库上通过真实接口完成：

```text
POST   /api/workspaces                          -> 201，创建工作区
POST   /api/workspaces/{id}/resources           -> 201，创建 Git 资源
PUT    /api/workspaces/{id}                     -> 200，名称更新为“写路径接口验证-改”
DELETE /api/workspaces/{id}/resources/{resId}   -> 204，资源数回到 0
DELETE /api/workspaces/{id}                     -> 204，工作区数回到 0
```

**构建与测试**

- 全解决方案 `dotnet build MingXin.GitDesk.slnx`：0 错误；全量构建 42 个既有警告（Books/Authors 示例、OpenIddict 可空、菜单不可达、测试入口）。
- `dotnet test MingXin.GitDesk.slnx --no-build`：Domain 7、Application 4、EntityFrameworkCore 6、Web 13，合计 30 通过 / 0 失败。
- 迁移器单独编译：0 警告 / 0 错误。

**重名失败路径补强（本轮新增）**

后端：

1. `TeamWorkspaceAppService` 新增 `EnsureNameAvailableAsync`，创建与更新前按当前租户查重；更新时排除自身 id，命中抛 `WorkspaceNameAlreadyExistsException`。
2. 异常位于 `Workspace.Domain.Shared`，业务码 `GitDesk.Workspace:DuplicateName`。
3. `TeamWorkspacesController` 在创建/更新捕获该异常并返回 `409`：

```json
{
  "error": {
    "code": "GitDesk.Workspace:DuplicateName",
    "message": "工作区名称“xxx”已存在，请换一个名称。"
  }
}
```

4. `WorkspaceDbContext` 将原 `Name` 普通索引替换为 `(TenantId, Name)` 唯一索引 `IX_Workspaces_TenantId_Name_Unique`；SQL Server 使用过滤条件 `[IsDeleted] = 0`，SQLite 测试库通过 `Database.ProviderName` 判定后跳过过滤语法，避免测试建表失败。
5. 手写迁移 `20261119031500_UniqueWorkspaceName` 删除旧索引并建立唯一过滤索引。首轮执行时迁移器日志正常但索引未落库，根因是该手写迁移缺少 `[DbContext]` / `[Migration]` 特性（通常位于 Designer 文件），EF 静默跳过；补齐特性后重新编译迁移器并执行，索引与迁移历史均落库。

新增测试 `test/MingXin.GitDesk.Web.Tests/Workspace/WorkspaceValidationEndpointTests.cs` 覆盖：

| 测试 | 断言 |
| --- | --- |
| 缺少名称创建 | `400` |
| 名称 129 字符、说明 513 字符 | `400` |
| 同租户重名创建 | `409`，`error.code=GitDesk.Workspace:DuplicateName` |
| 删除后同名重建 | 首次 `201`、重复 `409`、删除 `204`、重建 `201` |
| 改名撞已有名称 | `409` |

真实 SQL Server 验证（迁移应用后）：

```text
POST   /api/workspaces          -> 201
POST   /api/workspaces（同名）   -> 409，code=GitDesk.Workspace:DuplicateName
DELETE /api/workspaces/{id}     -> 204
POST   /api/workspaces（同名）   -> 201
DELETE /api/workspaces/{id}     -> 204
```

数据库核验：

```text
IX_Workspaces_TenantId_Name_Unique  is_unique=1  has_filter=1  filter=([IsDeleted]=(0))
20261119031500_UniqueWorkspaceName  已写入 __EFMigrationsHistory
```

桌面端：

- `ApiException` 新增 `Code`，从响应体 `error.code` 解析。
- `MainWindowViewModel.SaveWorkspaceAsync` 新增 `409 + DuplicateName` 分支，编辑器内提示“工作区名称已被使用，请换一个名称。”，状态栏显示“工作区名称重复”，不再落入通用 409 文案。
- 桌面工程编译 0 错误 / 0 警告。真实 GUI 复验仍受前一轮用户 Escape 取消影响，未取得截图证据。

**资源重名失败路径（本轮新增）**

后端：

1. `WorkspaceResourceNameAlreadyExistsException` 位于 `Workspace.Domain.Shared`，业务码 `GitDesk.Workspace:DuplicateResourceName`。
2. `WorkspaceResourceAppService` 在 Create / Update 前调用 `EnsureResourceNameAvailableAsync(workspaceId, name, excludeId?)`，按 `WorkspaceId + Name` 查重，更新时排除自身 id。
3. `WorkspaceResourcesController` 的 Create / Update 改为 `ActionResult<WorkspaceResourceDto>`，捕获该异常返回 `409`，响应体与工作区保持一致的两个字段：

```json
{
  "error": {
    "code": "GitDesk.Workspace:DuplicateResourceName",
    "message": "工作区资源名称“xxx”已存在。"
  }
}
```

4. `WorkspaceDbContext` 将 `(WorkspaceId, Name)` 普通索引替换为唯一索引 `IX_WorkspaceResources_WorkspaceId_Name_Unique`，SQL Server 同样使用 `[IsDeleted] = 0` 过滤，SQLite 测试库按 `ProviderName` 跳过过滤语法；`WorkspaceDbContextModelSnapshot.cs` 同步。
5. 手写迁移 `20261201090000_UniqueWorkspaceResourceName`：Drop 旧 `IX_WorkspaceResources_WorkspaceId_Name`，Create 唯一过滤索引；已带 `[DbContext(typeof(WorkspaceDbContext))]` 与 `[Migration(...)]` 特性，规避上一刀“迁移静默跳过”的坑。

新增测试 `test/MingXin.GitDesk.Web.Tests/Workspace/WorkspaceResourceValidationEndpointTests.cs`：

| 测试 | 断言 |
| --- | --- |
| 同工作区重名创建 | `409`，`error.code=GitDesk.Workspace:DuplicateResourceName` |
| 跨工作区同名创建 | 两次均 `201` |
| 改名撞同工作区已有名称 | `409` |
| 名称 129 字符、端点 513 字符 | `400` |

**迁移事故：连接串被环境变量劫持（本轮定位并修复）**

现象：迁移器在执行 `GitDeskDbContext` 时报 `Error 2714`（`AbpAuditLogExcelFiles` 已存在），且诊断日志显示 `applied` 是 31 条 RCS/Acs 迁移、`pending=[20261118022902_Initial]`，与库内 `__EFMigrationsHistory` 的四行 GitDesk 记录互相矛盾。

根因：当前机器存在**用户级环境变量** `ConnectionStrings__Default`，其值为 `Server=127.0.0.1,1433;Database=sdsm_rcs_mt;...`（RCS 项目马来西亚库）。.NET 配置源中环境变量优先级高于 `appsettings.json`，因此迁移器与 Web 实际连接的始终是 RCS 库，而非 `appsettings.json` 里写的 `GitDesk`；`GitDeskDbContext` 的 `Initial` 在该库从未应用，重放即撞上 RCS 已有表。

处置：

1. 新建独立开发库 `GitDesk_Dev`，与 RCS 的 `sdsm_rcs_mt`、以及此前被污染的同名 `GitDesk` 库彻底隔离；
2. `MingXin.GitDesk.DbMigrator/appsettings.json` 与 `MingXin.GitDesk.Web/appsettings.json` 的 `Database` 改为 `GitDesk_Dev`；
3. 启动前在进程内显式覆盖 `$env:ConnectionStrings__Default`，**不修改用户级环境变量**，避免影响 RCS 项目；
4. `EntityFrameworkCoreGitDeskDbSchemaMigrator` 注入 `ILogger` 并新增 `LogStates()`，迁移前打印每个 DbContext 的 applied / pending，此类“连错库”问题下次可直接从日志判定。

迁移结果（`GitDesk_Dev` 全新库）：

```text
GitDeskDbContext:    applied=[], pending=[20261118022902_Initial]                        -> 迁移成功
WorkspaceDbContext:  applied=[20261118022902_Initial], pending=[4 个 Workspace 迁移]      -> 迁移成功
45 张表；host seed 完成；Successfully completed all database migrations.
```

数据库核验：

```text
IX_Workspaces_TenantId_Name_Unique                is_unique=1  has_filter=1  ([IsDeleted]=(0))
IX_WorkspaceResources_WorkspaceId_Name_Unique     is_unique=1  has_filter=1  ([IsDeleted]=(0))
__EFMigrationsHistory：Initial / InitialWorkspace / InitialWorkspaceResources
                      / UniqueWorkspaceName / UniqueWorkspaceResourceName
```

真实 REST 验证（`GitDesk_Dev` + `https://localhost:44359`）：

```text
POST /api/workspaces                                  -> 200
POST /api/workspaces/{A}/resources（首个资源）        -> 200
POST /api/workspaces/{A}/resources（同名）            -> 409，code=GitDesk.Workspace:DuplicateResourceName
POST /api/workspaces/{B}/resources（同名跨工作区）    -> 200
POST /api/workspaces/{A}/resources（第二个资源）      -> 200
PUT  .../{A}/resources/{第二个}（改名撞名）           -> 409
DELETE .../{A}/resources/{首个}                       -> 200
POST .../{A}/resources（删除后同名重建）              -> 200
GET  .../{A}/resources?type=1                         -> 200，count=1
清理工作区与资源                                       -> 全部 200
```

**测试**

- 全解决方案 `dotnet test`：Domain 7、Application 4、EntityFrameworkCore 6、Web 17，合计 **34 通过 / 0 失败**。
- 编译：0 错误；增量 6 警告。

**遗留风险（需明确记录）**

- 同名 `GitDesk` 库已在确认后 `DROP`，当前实例只保留 `GitDesk_Dev`（详见第 4 章第 9 条）。
- 用户级环境变量 `ConnectionStrings__Default` 仍指向 RCS 库，任何“直接 `dotnet run`”都会连错库。后续所有启动命令必须显式覆盖该变量，或改为读取 `appsettings.Development.json` 的独立键。

**非法输入与并发冲突（本轮新增）**

探针发现两个不合格的失败路径，均为真实缺陷：

1. **领域校验失败返回 500**：`metadataJson = "{not-json"`、25 个标签、`type = 99` 三种客户端输入错误，服务端都返回 `500 An internal error occurred`。根因是领域层用 `ArgumentException` 表达“输入不合法”，而控制器只捕获了重名异常，其余异常穿透到 ABP 的全局处理器变成 500。
2. **并发同名创建返回 500**：8 路并发同名创建时出现 `500`。日志确认底层是 `DbUpdateException` → `Cannot insert duplicate key row ... unique index 'IX_WorkspaceResources_WorkspaceId_Name_Unique'`。应用层查重存在并发窗口，唯一索引兜底后抛的是 EF 的 `DbUpdateException`，未被翻译成可读业务异常。

修复分三层，各归其位：

| 层 | 改动 | 作用 |
| --- | --- | --- |
| HttpApi | 新增 `WorkspaceProblemFactory`，统一 `{error:{code,message}}` 响应体；两个控制器 Create/Update 增加 `ArgumentException` → `400`、`AbpDbConcurrencyException` → `409` | 输入错误回 400，不再变成 500 |
| Application | 两个 AppService 的 Insert/Update 捕获 `AbpDbConcurrencyException` 后重新按名查重，命中则转重名业务异常 | 保住 409 语义，避免并发窗口漏判 |
| EntityFrameworkCore | `WorkspaceDbContext` 覆写 `SaveChanges(bool)` 与 `SaveChangesAsync(bool, CancellationToken)`，把唯一索引冲突按索引名翻译成 `WorkspaceNameAlreadyExistsException` / `WorkspaceResourceNameAlreadyExistsException` | 数据库兜底也能回 409 |

`WorkspaceProblemFactory` 的中文映射覆盖：`type` → 资源类型无效、`metadataJson` → 合法 JSON / 4096 字符、`tags` → 最多 20 个 / 单标签 64 字符、`name` / `endpoint` / `description` → 长度上限。

新增测试 `test/MingXin.GitDesk.Web.Tests/Workspace/WorkspaceResourceInvalidInputEndpointTests.cs`（4 例）：

| 测试 | 断言 |
| --- | --- |
| 非法 JSON 元数据 | `400`，`code=GitDesk.Workspace:InvalidInput`，消息含“合法 JSON” |
| 25 个标签 | `400`，`code=GitDesk.Workspace:InvalidInput` |
| `type=99` | `400`，消息含“资源类型” |
| 元数据 4100 字符 | `400` |

真实服务复验（`GitDesk_Dev`）：

```text
[invalid-json]        400  code=GitDesk.Workspace:InvalidInput  message=元数据必须是合法 JSON。
[too-many-tags]       400  code=GitDesk.Workspace:InvalidInput  message=标签最多 20 个。
[bad-enum]            400  code=GitDesk.Workspace:InvalidInput  message=资源类型无效，请选择 Git 仓库、数据库、SSH 主机或 Docker 端点。
[resource-race-8]     201, 409, 409, 409, 409, 409, 409, 409      # 无 500
[cold-start-ws-8]     201, 409, 409, 409, 409, 409, 409, 409      # 冷启动后立即并发，连测三轮均如此
```

全量测试：Domain 7 + Application 4 + EntityFrameworkCore 6 + Web 21 = **38 通过 / 0 失败**。

**并发 403 的根因与修复（本轮定位并关闭）**

现象：进程冷启动后第一批并发请求里会出现若干 `403`（8 路时最多 4 个），`body` 为空，日志无异常；一旦跑过一轮，后续批次再也不复现。

定位过程：

1. 开 `Microsoft.AspNetCore.Authorization` / `Volo.Abp.Authorization` Debug 日志后仍只有 `Request finished ... - 403`，没有授权失败记录，说明请求已经进入 action，不是鉴权阶段拒绝。
2. 日志里 403 请求同时带着 `WorkspaceNameAlreadyExistsException` 与 `RemoteServiceErrorResponse`，堆栈为：
   `WorkspaceDbContext.SaveChangesAsync` → `Volo.Abp.Uow.UnitOfWork.CompleteAsync` → `AbpUowActionFilter.ActionExecutionAsync`。
3. 结论：`[Authorize]` 早已通过，异常发生在 **UoW 提交阶段**——控制器里的 `try/catch` 包围的是 `_service.CreateAsync(...)`，异常却是在 action 返回之后由 `AbpUowActionFilter` 调用 `CompleteAsync` 时抛出，catch 完全失效，最终落到 ABP 全局异常处理。ABP 默认把未映射的 `BusinessException` 打成 **403**，于是 409 变成了 403，`error.code` 也被隐藏。
4. 冷启动才出现、预热后消失，是因为并发窗口只存在于首批请求同时撞唯一索引的那一次；串行请求走了应用层预查重，自然看不到。

修复：

| 位置 | 改动 | 作用 |
| --- | --- | --- |
| Application | `TeamWorkspaceAppService` / `WorkspaceResourceAppService` 的 Create、Update 改为 `autoSave: false` + 显式 `UnitOfWorkManager.Current!.SaveChangesAsync()` | 让唯一索引冲突在方法内部抛出，不再推迟到 UoW 提交阶段 |
| HttpApi | 两个控制器只保留 `catch (ArgumentException)` → 400，重名冲突不再手工 catch | 避免“控制器已返回响应、UoW 又抛异常覆盖响应”的双写歧义 |
| Web | `AbpExceptionHttpStatusCodeOptions` 映射 `DuplicateName` / `DuplicateResourceName` / `ConcurrencyConflict` → 409；`AbpExceptionHandlingOptions` 仅在 Development 下发异常详情 | 兜底保证 UoW 路径也是 409，且不再误判为 403 |

修复后：冷启动 8 路并发连测三轮，均为 `201 + 7×409`，响应体统一为 `{"error":{"code":"GitDesk.Workspace:DuplicateName",...}}`。

**契约约定**：REST 客户端以 `error.code` 判断业务结果，不依赖 `error.message` 文案（生产环境不向客户端下发内部异常消息，桌面端已按 code 映射中文提示）。

**跨租户同名隔离（本轮补齐）**

唯一索引本身带租户维度（`IX_Workspaces_TenantId_Name_Unique`），叠加 ABP 的全局租户过滤器，同名工作区只应在同一租户内互斥。本轮新增 `WorkspaceTenantIsolationTests` 两例并全部通过：

1. 租户 A 建“共享名称工作区”成功 → 租户 B 建同名成功 → 回到租户 A 再建同名抛出 `WorkspaceNameAlreadyExistsException`。
2. 租户 A、B 各建一条，各自 `GetListAsync` 只能看到自己的 1 条；host 视角为 0 条。

**HTTP 端到端（本轮打通）**

第一轮探测把租户路由猜成 `api/tenant-management/tenants`，返回 404，于是误判为“租户管理模块未装载”。查 Swagger 后发现实际路由是 `api/multi-tenancy/tenants`，模块本来就在 `GitDeskWebModule` 的依赖里。打通之后又暴露两个真问题：

1. 创建租户必须同时提供 `adminEmailAddress` 与 `adminPassword`（ABP 会为租户创建管理员用户），否则 400 校验失败。
2. `__tenant` 头与 `?__tenant=` 都读不到，请求全部落在 host。临时加 `TENANT-DIAG` 中间件打印 `CurrentTenant.Id` 后确认：头确实到达服务器（`header=00000000-...-0001`），但 `tenant` 始终为 `null`。对照启动日志的解析器顺序找到根因：默认解析链把 `CurrentUserTenantResolveContributor` 放在第 0 位，host 用户的请求会返回空结果并短路整条链，后面的 header 解析器永远执行不到。
3. 在 `Configure<AbpTenantResolveOptions>` 里 `Insert(0, ...)` 改不动——初始化阶段列表会被重排回原序。最终改为在 `OnApplicationInitialization` 里直接操作已定稿的选项：移除 `CurrentUserTenantResolveContributor`、把 `HeaderTenantResolveContributor` 提到第 0 位，并把最终顺序打到启动日志。

修复后 HTTP 端到端结果：

| 步骤 | 结果 |
| --- | --- |
| `POST api/multi-tenancy/tenants` × 2 | 201，返回两个租户 id |
| 租户 A 建 `TENANT-SHARED-001` | 201 |
| 租户 B 建同名 | 201（不再跨租户 409） |
| 租户 A 再建同名 | 409，`error.code=GitDesk.Workspace:DuplicateName` |
| 列表可见性 | A 1 条、B 1 条、host 0 条（host 只看到自己的 `TID-PROBE-A`） |
| 落库校验 | 两条 `TENANT-SHARED-001` 的 `TenantId` 分别等于两个租户 id；host 记录为 `NULL` |

最终解析链：`Header, QueryString, Route, Cookie`（启动日志 `Multi-tenancy: enabled=true, resolvers=[...]` 可复核）。

**桌面端租户上下文（本轮贯通）**

后端按 `__tenant` 隔离之后，桌面端补齐三处：

| 位置 | 改动 |
| --- | --- |
| `DesktopOptions` / `GitDeskApiClient` | 新增 `TenantId`（环境变量 `GITDESK_TENANT`）、`SetTenant`、`ApplyHeaders` 统一注入 `Authorization` 与 `__tenant`；`connect/token` 登录请求同样带租户头 |
| `MainWindowViewModel` | 登录层新增“租户（可选）”输入；登录成功与退出时刷新 `TenantBadge`，状态栏右侧显示“默认租户”或租户标识 |
| `Program` | 新增无界面自检 `--tenant-selftest`：用环境变量里的账号/租户走一遍真实客户端，打印租户、条数与名称，供自动化回归 |

自检结果（真实服务、真实 `GitDeskApiClient`）：

```text
with tenant: SELFTEST tenant=54be3542-... total=1 names=[UI-TENANT-VISIBLE]
host:        SELFTEST tenant=(host)                  total=0 names=[]
```

踩坑：`ApplyHeaders` 抽取时用整段替换把方法体自身也替换成了 `ApplyHeaders(request)`，造成无限递归；自检第一次运行即 `Stack overflow` 崩溃，改用局部变量写法后恢复。静态编译无法发现这类问题，这也是保留 `--tenant-selftest` 的原因。

说明：状态栏与登录层仍是代码路径验证，真实界面截图尚未取得（桌面控制未授权），与 1.11–1.13 的 GUI 点验缺口一致。

**租户切换入口与空态提示（本轮补齐）**

此前只有登录层能填租户：登录后无法回到默认租户，空租户时也没有行动入口。本轮把切换做成正式入口：

| 位置 | 改动 |
| --- | --- |
| `MainWindow.axaml` 空态卡 | 说明文案改绑 `EmptyStateHint`；按钮行新增"切换租户" |
| `MainWindow.axaml` 详情头部 | "刷新"与"退出"之间新增"切换租户" |
| `MainWindow.axaml` 登录层 | 主按钮文案改绑 `LoginActionText`（"登录" / "切换并重载"） |
| `MainWindowViewModel` | 新增 `EmptyStateHint`、`SwitchTenant` 命令；`UpdateTenantBadge` 同步生成空态文案；登录成功后 `LoginActionText` 复位为"登录" |
| `Program` | 新增 `--ui-selftest`：实例化真实 `MainWindowViewModel`，走"默认租户登录 → 切换 → 回默认租户" |

交互约定：点击"切换租户"打开登录层并预填当前租户，主按钮变为"切换并重载"；留空提交即回到默认租户。空态文案按租户生成——默认租户提示"先创建或切换"，具名租户提示"确认该租户已创建工作区"。

`--ui-selftest` 输出（真实服务；自检前建 `gitdesk-sw` 租户与 1 条 `SWITCH-VISIBLE` 工作区，跑完即清理）：

```text
CHECK host    badge=默认租户 empty=True  hint=当前是默认租户：先在服务端创建工作区，或切换到有数据的租户。
CHECK switch  visible=True action=切换并重载 prefilled=[]
CHECK target  tenant=[859d44d2-...] badge=859d44d2-1eb… empty=False hint=当前是 859d44d2-1eb…。若看不到预期工作区…
CHECK switch2 action=切换并重载 prefilled=[859d44d2-...]
CHECK back    badge=默认租户 empty=True action=登录
```

覆盖点：徽标随租户变化、空态文案区分默认/具名租户、切换时预填当前租户、回到默认租户后按钮复位、目标租户能看到自己的数据（`empty=False`）。界面绑定仍只有绑定名核对 + 编译通过，真实截图受桌面控制授权限制未取得。

**5xx 降级（本轮闭合）**

现象：把连接串指向不存在的库（`GitDesk_Dev_Missing`）启动实例后，`/api/abp/application-configuration`、`/connect/token`、`/api/workspaces` 全部返回 **500 且 body 为空**——不泄漏堆栈，但客户端拿不到任何可读信息。

根因：OpenIddict 验签与租户解析位于 `UseAbpExceptionHandling()` 之前，这些阶段查库失败抛出的异常在 ABP 异常处理器上游，Kestrel 只能回空 500。把兜底中间件放在 `UseAbpSecurityHeaders()` 之后仍捕获不到，因为异常发生在更外层（`UseErrorPage` 等）。

修复：`GitDeskWebModule.OnApplicationInitialization` 在最外层（`UseForwardedHeaders()` 之前、仅非 Development）注册兜底中间件，捕获所有下游异常并降级为：

```http
HTTP/1.1 503 Service Unavailable
Content-Type: application/json; charset=utf-8

{"error":{"code":"GitDesk.Server:ServiceUnavailable","message":"团队服务暂时不可用，请稍后重试。"}}
```

验证：错误库实例（44360）上 `app-config`、`token`、`/api/workspaces` 均为 `503` 且带 `GitDesk.Server:ServiceUnavailable`；正常实例（44359）回归 `200 / 201 / 409+DuplicateName / 204` 全部不变。桌面端 `BuildStatusMessage` 已将 `503` 映射为“团队服务暂时不可用，本地 Git 不受影响。”，其余 `>=500` 映射为“团队服务返回异常，请稍后重试。”。

**资源标签独立表与标签检索（本轮补齐）**

原先标签以 `TagsJson` 单列保存在资源行内，只能整体读写，无法按标签检索。本轮拆出独立表，REST 契约保持不变：

| 层 | 改动 |
| --- | --- |
| Domain | 新增 `WorkspaceResourceTag`（Id / ResourceId / Name）；`WorkspaceResource` 删除 `TagsJson` 属性，改为内存集合 `TagItems` 与只读 `Tags`；`SetTags` 只做去重、校验与重建，`AttachTags` 供持久层回填 |
| EF Core | 新表 `WorkspaceResourceTags`（Id 主键、ResourceId 外键级联、Name `nvarchar(64)`）、普通索引 `IX_WorkspaceResourceTags_ResourceId`、唯一索引 `IX_WorkspaceResourceTags_ResourceId_Name_Unique`；聚合内集合用 `Ignore` 排除出模型；删除 `WorkspaceResources.TagsJson` 列 |
| 迁移 | `20261202022122_ResourceTags`：建表与索引 → 用 `OPENJSON` 把旧 `TagsJson` 逐条回填 → 删列；`Down` 用 `STRING_AGG(JSON_QUOTE(...))` 反向回填 |
| Application | 注入 `IRepository<WorkspaceResourceTag, Guid>`；Create 在同一 UoW 内写资源与标签；Update 先删旧标签行再写新行；Delete 物理删标签行后软删资源；列表与详情批量装配标签；`?tag=` 先在标签表取资源 id 集合再过滤 |
| Contracts | `WorkspaceResourceListInput` 增加 `Tag` |

端点形态不变，`tags` 仍以字符串数组返回，桌面对 DTO 零改动：

```http
GET /api/workspaces/{workspaceId}/resources?tag=core
```

真实 HTTP 端到端（`gitdesk-tag-e2e.ps1`，SQL Server `GitDesk_Dev`）：

```text
TAG core=2 (expect 2) git=1 (expect 1) nope=0 (expect 0)
detail tags=[core,git]
AFTER UPDATE core=1 (expect 1) updated=1 (expect 1)
AFTER DELETE updated/count=workspace-deleted
```

数据库侧复核：`WorkspaceResourceTags` 表存在、`TagsJson` 列已不存在（计数 0）、迁移历史 6 条、唯一索引生效、删除工作区后标签行 0 条。

测试：Domain 7 + Application 7（新增标签过滤与更新/删除同步用例）+ EFCore 6 + Web 21（资源 CRUD 用例内含 `?tag=` 三条断言）= **41 通过 / 0 失败**。

取舍：标签检索目前仍是“资源全量取出后内存排序分页”，`?tag=` 只是先在标签表收窄 id 集合；资源量大时需把列表分页整体下推到数据库（与第 4 章第 3 条同源）。

**资源列表分页下推与排序白名单（本轮补齐）**

`GetListAsync` 原先用 `GetListAsync(predicate)` 取全量、再内存排序分页，资源量大时内存与延迟都不可控。本轮改为全链路下推：

| 点 | 改动 |
| --- | --- |
| 查询 | `GetQueryableAsync()` → 工作区/类型/标签 id 集合过滤 → `AsyncExecuter.CountAsync` 取总数 → `OrderBy` + `Skip/Take` 由数据库执行，只回当前页 |
| 排序 | 新增 `NormalizeSorting`：仅接受 `name` / `type` / `creationTime` / `lastModificationTime`，`-` 前缀表示降序，其它一律回退名称升序；客户端字符串不再直接拼进 Dynamic LINQ |
| 标签装配 | 只对当前页实体批量查询标签行，不再为全量装配 |

真实 HTTP（`gitdesk-paging-e2e.ps1`，SQL Server）：

```text
P1 total=6 count=2 names=[分页资源-01,分页资源-02]
P2 total=6 count=2 names=[分页资源-03,分页资源-04]
P3 total=6 count=2 names=[分页资源-05,分页资源-06]
DESC total=6 names=[分页资源-06,分页资源-05]
TAG+page total=3 count=2 names=[分页资源-01,分页资源-02]
UNKNOWN-SORT total=6 names=[分页资源-01,分页资源-02]
```

测试：Application 新增“分页/降序/非法排序回退”用例，Web 新增 `?sorting=-name&skipCount=2` 用例；全量 **42 通过 / 0 失败**。

**桌面资源标签筛选（本轮补齐）**

服务端 `?tag=` 就绪后，桌面资源面板补上筛选入口：

| 位置 | 改动 |
| --- | --- |
| `GitDeskApiClient.GetResourcesAsync` | 新增 `tag` 参数，非空时追加 `&Tag=` 并做 URL 转义 |
| `MainWindowViewModel` | 新增 `ResourceTagFilter`、`ResourceEmptyTitle`、`ResourceEmptyHint`；`ApplyResourceTagFilter` / `ClearResourceTagFilter` 命令重载详情；切换工作区自动清空筛选；筛选态不覆盖列表上的资源总数，计数文案带“（标签 core）” |
| `MainWindow.axaml` | 资源清单标题下加“按标签筛选”输入与筛选/清除按钮；空态标题与说明改绑动态文案，无结果时显示“没有标签为「x」的资源” |
| `Program` | 新增 `--ui-resource-filter-selftest`：登录 → 建工作区与 3 条资源（2 条带 core）→ 选中 → 筛选 → 无结果 → 清除 |

自检输出（真实服务）：

```text
CHECK all     total=3 个资源 git=1 db=1 ssh=1 empty=False
CHECK core    total=2 个资源（标签 core） git=1 db=1 ssh=0 empty=False
CHECK nope    empty=True title=没有标签为「nope」的资源 filter=[nope]
CHECK cleared total=3 个资源 git=1 empty=False filter=[]
```

覆盖点：筛选命中、未命中空态、清除回全量、计数文案；桌面工程 0 错误 0 警告。GUI 真实交互截图仍受桌面控制授权限制未取得。

**工作区列表分页下推与共用排序白名单（本轮补齐）**

资源列表改全下推后，工作区列表仍是 `GetPagedListAsync` + 客户端字符串直入 Dynamic LINQ。本轮把两者对齐：

- 新增 `SortingWhitelist.Normalize(sorting, fallback, allowed...)`：只接受白名单字段（大小写不敏感），输出规范字段名 + `ASC/DESC`，其余一律回退默认字段升序。
- `TeamWorkspaceAppService.GetListAsync` 改为 `GetQueryableAsync` → `AsyncExecuter.CountAsync` → `OrderBy(白名单)` → `Skip/Take`，去掉 `includeDetails`。
- `WorkspaceResourceAppService` 的私有 `NormalizeSorting` 改为调用同一份白名单，两个列表共用一套规则。

真实 HTTP（5 个工作区）：

```text
p1   total=5 n=2 first=ws-sort-01
p2   total=5 n=2 first=ws-sort-03 overlap=0
desc(first=-name)  ws-sort-05
bad (name desc, (select 1))  ws-sort-01
默认排序  ws-sort-01
清理后 total=0
```

测试：新增 `TeamWorkspaceAppServiceTests.Should_Page_And_Sort_Workspaces_In_Database_Query`（分页无重叠、`-name` 降序、非法排序回退）；全量 **44 通过 / 0 失败**（Domain 7 + Application 9 + EFCore 6 + Web 22）。

**桌面资源列表分页（本轮补齐）**

此前桌面用 `MaxResultCount=200` 一次取全量，超过 200 条会静默截断。本轮改成真正的分页：

| 位置 | 改动 |
| --- | --- |
| `GitDeskApiClient.GetResourcesAsync` | 签名加 `skip` / `maxResultCount`，拼 `SkipCount` / `MaxResultCount` |
| `MainWindowViewModel` | 页大小 20；新增 `ResourceTotalCount`、`ResourcePageText`、`CanPrevResourcePage`、`CanNextResourcePage`；`PreviousResourcePage` / `NextResourcePage` 命令；切换工作区、筛选、清除都回到第 1 页；末页被删空时自动回退一页重取；翻页保留详情头不清空 |
| `MainWindow.axaml` | 资源清单下方加“上一页 / 第 x / y 页（共 n 条）/ 下一页”翻页行，按钮按可用性禁用 |
| `Program` | 新增 `--ui-resource-paging-selftest`：建 25 条资源 → 第 1 页 / 下一页 / 上一页 |

自检输出（真实服务）：

```text
CHECK page1 total=25 n=20 text=第 1 / 2 页（共 25 条） prev=False next=True
CHECK page2 total=25 n=5  text=第 2 / 2 页（共 25 条） prev=True  next=False
CHECK back  total=25 n=20 text=第 1 / 2 页（共 25 条） prev=False
```

同时回归 `--ui-resource-filter-selftest` 四条断言仍全绿。桌面工程 0 错误 0 警告。

**资源列表关键字搜索（本轮补齐）**

桌面只有“按标签筛选”，找某个地址（例如某台构建机）只能肉眼扫。本轮把关键字过滤下推到服务端并接到界面：

- `WorkspaceResourceListInput` 加 `Keyword`；`GetListAsync` 里 `LOWER(Name)`、`LOWER(Endpoint)` 双字段 LIKE，空值不过滤，超长关键字按 `MaxNameLength` 截断。用 `LOWER` 而不是依赖 collation，保证大小写不敏感在各 provider 上一致。
- `GitDeskApiClient.GetResourcesAsync` 增加 `keyword` 参数，拼 `&Keyword=`。
- 桌面筛选行改为“搜索名称或地址 + 标签 + 搜索 + 清除”；`ApplyResourceFilter` / `ClearResourceFilter` 命令，关键字与标签可叠加，筛选都回到第 1 页；计数与空态文案区分关键字/标签；列表上的资源总数只在无筛选时更新。

真实 HTTP（3 资源）：

```text
build          => 1 条「构建机」
GITHUB         => 1 条「GitDesk 主仓库」（大小写不敏感）
开发            => 1 条「开发库」（名称命中）
nope           => 0
GitDesk + core => 2 条（关键字与标签叠加）
```

桌面自检 `--ui-resource-search-selftest`：

```text
CHECK all      total=3 git=1 db=1 ssh=1
CHECK endpoint total=1 ssh=1 text=1 个资源（关键字 build）
CHECK upper    total=1 git=1 text=1 个资源（关键字 GITHUB）
CHECK none     total=0 empty=True title=没有匹配「nope」的资源
CHECK cleared  total=3 ssh=1 keyword=[]
```

测试：Application 新增 `Should_Filter_By_Keyword_On_Name_And_Endpoint`（地址命中、大小写、名称命中、无结果、关键字+标签、超长截断），Web 分页用例补 `keyword=PAGING-4` 与无结果断言；全量 **45 通过 / 0 失败**（Domain 7 + Application 10 + EFCore 6 + Web 22）。

**工作区列表关键字搜索与桌面工作区分页（本轮补齐）**

工作区面板此前一次取 50 条、再用内存过滤，第 50 条之后的工作区既搜不到、总数也不可信。本轮与服务面统一：

| 位置 | 改动 |
| --- | --- |
| `SearchKeyword` | 新建共用规范化（trim、空→null、超长按字段上限截断）；资源侧 `NormalizeKeyword` 改为调用它 |
| `TeamWorkspaceListInput` | 新建，继承 `PagedAndSortedResultRequestDto`，加 `Keyword` |
| `TeamWorkspaceAppService.GetListAsync` | 入参换成新契约；`LOWER(Name)` 与 `LOWER(Description)` 双字段 LIKE，再走计数、白名单排序、`Skip/Take` |
| `TeamWorkspacesController` | 列表方法改用 `[FromQuery] TeamWorkspaceListInput` |
| `GitDeskApiClient.GetWorkspacesAsync` | 五参（keyword、skip、maxResultCount）；顺带修正旧拼参 `Skip=`（DTO 是 `SkipCount`，旧参数从未生效） |
| `MainWindowViewModel` | 页大小 30、`_workspaceSkip`；`WorkspaceTotalCount`、`WorkspacePageText`、`CanPrev/CanNextWorkspacePage`；`ApplyWorkspaceFilter` / `ClearWorkspaceFilter` / `Previous/NextWorkspacePage` 命令；计数、空态、摘要都改用服务端 `totalCount`；保存工作区后清空关键字回首页，保证新条目可见 |
| `MainWindow.axaml` | 搜索行改“关键字 + 搜索 + 清除 + 刷新”，输入框回车即查；列表上方加“上一页 / 第 x / y 页（共 n 个）/ 下一页” |
| `Program` | 新增 `--ui-workspace-search-selftest`：建 31 个工作区覆盖分页与关键字 |

真实 HTTP（5 个工作区）：

```text
LOWER   total=5 names=HTWS-008f04-01 … -05（请求小写，库里大写）
DESC    total=1 name=HTWS-008f04-02（描述命中）
PAGE1   total=5 n=2 first=HTWS-008f04-01
PAGE2   total=5 n=2 first=HTWS-008f04-03 overlap=0
NONE    total=0 n=0
CLEANED total=0
```

桌面自检（真实服务）：

```text
CHECK page1   total=31 n=30 text=第 1 / 2 页（共 31 个） prev=False next=True
CHECK page2   total=31 n=1  text=第 2 / 2 页（共 31 个） prev=True  next=False
CHECK desc    total=1 n=1 name=UIW-…-01（关键字「支付」）
CHECK prefix  total=31 n=30 prev=False text=第 1 / 2 页（共 31 个）
CHECK none    total=0 empty=True summary=没有匹配的工作区
CHECK cleared total=31 keyword=[] prev=False
```

踩坑：重写 `ApplyFilter` 时把 `_isApplyingFilter = false` 统一挪到选中赋值之后，刷新后自动选中不再触发 `OnSelectedWorkspaceChanged`，详情一直空白——资源自检立刻报 `all total=0`。修正是先清列表、关闭 `_isApplyingFilter`，再赋选中项；四条资源自检（标签、搜索、分页）随后全部恢复。

测试：Application 新增 `Should_Filter_By_Keyword_On_Name_And_Description`（名称/描述命中、大小写、无结果、关键字+分页、空白等价不过滤），Web 新增 `Workspace_List_Should_Filter_By_Keyword`；全量 **47 通过 / 0 失败**（Domain 7 + Application 11 + EFCore 6 + Web 23）。

**桌面列表排序（工作区与资源，本轮）**

列表此前把排序写死成名称升序，用户没法按“最近改过的排前面”看。服务端白名单早就支持三个字段，这轮只补客户端与界面：

| 位置 | 改动 |
| --- | --- |
| `GitDeskApiClient.GetWorkspacesAsync` | 参数变六参，新增 `sorting`；为空时回退 `name`，值经 `Uri.EscapeDataString` 转义 |
| `GitDeskApiClient.GetResourcesAsync` | 同样新增 `sorting`（在 `tag` 之后、`skip` 之前） |
| `MainWindowViewModel` | `WorkspaceSortOptions`（名称/创建时间/最近修改）与 `ResourceSortOptions`；`WorkspaceSortIndex/Descending`、`ResourceSortIndex/Descending`、`SortDirectionText`；`BuildWorkspaceSorting` / `BuildResourceSorting` 生成 `name`、`-creationTime` 这类白名单值；索引或方向变化即清 skip 回第 1 页重载；`ToggleWorkspaceSortDirection` / `ToggleResourceSortDirection` 命令 |
| 工作区加载 | 引入 `_workspaceLoadSeq`：排序/搜索连续切换时只让最后一次响应写界面，旧响应的结果与错误一律丢弃（含 `IsBusy` 复位保护） |
| `MainWindow.axaml` | 工作区行 `*,Auto,Auto,150,Auto,Auto`（关键字/搜索/清除/排序下拉/升降序/刷新）；资源行 `*,*,140,Auto,Auto,Auto`（关键字/标签/排序下拉/升降序/搜索/清除） |
| `Program` | 新增 `--ui-sort-selftest`：4 个工作区 + 3 个资源，断言首条名称并输出 `RESULT OK/FAIL` |

资源排序只给名称/创建时间/最近修改，没有“类型”：资源面板本身按类型分组，类型排序在分组视图里不可见，加了也是假功能。

桌面自检（真实服务）：

```text
CHECK ws-name-asc       first=SORT-…-01 ok=True
CHECK ws-name-desc      first=SORT-…-04 ok=True   text=↓ 降序
CHECK ws-created-desc   first=SORT-…-04 ok=True   （创建时间降序 = 最后建的）
CHECK ws-created-asc    first=SORT-…-01 ok=True
CHECK ws-back-name-asc  first=SORT-…-01 ok=True
CHECK ws-paging         total=4 n=4 text=第 1 / 1 页（共 4 个）
CHECK res-name-asc      first=R-…-01 ok=True
CHECK res-name-desc     first=R-…-03 ok=True      text=↓ 降序
CHECK res-created-desc  first=R-…-03 ok=True
CHECK res-created-asc   first=R-…-01 ok=True
CHECK res-back-name-asc first=R-…-01 ok=True
CHECK res-paging        total=3 n=3 text=第 1 / 1 页（共 3 条）
RESULT OK failures=0
```

踩坑（自检侧，不是产品缺陷）：排序测试阶段工作区列表已自动选中首个（SORT-…-01），自检再赋“同 Id 的同一个对象”时 `SelectedWorkspace` setter 判定未变化、不触发详情重载，于是资源断言读到的是建资源之前那次加载的空结果（`total=0`）。排查时先怀疑服务端，直接调 `GetResourcesAsync` 却返回 3 条，打印请求 URL 才发现详情请求根本没发出。修法是自检先置 `SelectedWorkspace = null` 再选目标。真实 GUI 里刷新会重建工作区对象、必触发重载，所以不受影响。

回归：`--ui-workspace-search-selftest`、`--ui-resource-search-selftest`、`--ui-resource-filter-selftest`、`--ui-resource-paging-selftest`、`--ui-selftest` 全部照旧通过（31/30 分页、3/1/0 关键字命中、标签 2 条、资源 25 条两页）。

**桌面本地 Git 仓库只读接入（第一刀：分支、状态、最近提交）**

到目前为止桌面只显示服务端资源元数据，产品主线的 Git 能力还没有任何入口。这一刀给左栏加了“打开本地仓库”，只读展示分支、状态与最近提交：

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新建。调用系统 `git`，只跑只读命令：`rev-parse --is-inside-work-tree` / `--abbrev-ref HEAD` / `--show-toplevel` / `--short HEAD`、`log -n5 --pretty=format:%h%x1f%an%x1f%ad%x1f%s --date=format:%Y-%m-%d %H:%M`、`status --porcelain=v1`；字段用 `\u001f` 分隔，避免提交标题里的竖线截断；stdout/stderr 按 UTF-8 读；10 秒超时后 kill 进程树；不写仓库、不改配置 |
| `GitRepositorySnapshot` | `Branch`、`HeadShortHash`、`RootPath`、`IsDetached`、`ChangedCount`、`UntrackedCount`、`Commits`；`GitCommitInfo` 提供 `AuthorAndDate` |
| `MainWindowViewModel` | `RepositoryPath`、`HasRepository`/`HasRepositoryError`、`RepositoryError`、`RepositoryBranchText`、`RepositoryStateText`（“工作区干净”或“N 处改动 · M 个未跟踪”）、`RepositorySummaryText`、`RepositoryRootText`、`RepositoryCommits`；`OpenRepository`/`RefreshRepository` 命令与 `LoadLocalRepository()`——不依赖服务端，未登录也能用 |
| `Views/MainWindow.axaml` | 左栏改 7 行：Row1 路径输入 + 打开/刷新，Row2 仓库卡片（分支/状态/摘要/仓库根/5 条提交）与错误文案互斥显示，原搜索行下移 |
| `MainWindow.axaml.cs` | `OnRepositoryPathKeyDown`：输入框回车即打开 |
| `Program` | 新增 `--local-repo-selftest`：临时目录 `git init` 后两次提交 + 一个未跟踪文件，覆盖分支/状态/提交/改文件后刷新/子目录/非仓库/不存在路径/重开 |

三种失败都给中文提示，不再靠 git 的英文 stderr：

```text
这里不是 Git 仓库（找不到 .git）：C:\Users\…\gitdesk-norepo-…
路径不存在：C:\Users\…\gitdesk-repo-…\missing-folder
```

桌面自检（`--local-repo-selftest`，exit=0）：

```text
CHECK branch         actual=work expected=work ok=True
CHECK state          actual=0 处改动 · 1 个未跟踪 ok=True
CHECK commits        actual=2 ok=True
CHECK summary text   HEAD be9e066 · 最近 2 次提交
CHECK state-after-edit actual=1 处改动 · 1 个未跟踪 ok=True
CHECK subdir-opened  actual=true ok=True
CHECK subdir-root    actual=仓库根 C:\Users\…\gitdesk-repo-… ok=True
CHECK not-repo-error / not-repo-card / not-repo-message 三条均 ok=True（提示“这里不是 Git 仓库”）
CHECK missing-error / missing-message 两条 ok=True（提示“路径不存在”）
CHECK reopen-branch / reopen-state 两条 ok=True
RESULT OK failures=0
```

第一版自检踩了三个坑，都是真实语义问题，不是测试写错断言：

1. `rev-parse --is-inside-work-tree` 在仓库**子目录**里返回 true——git 会向上找到父级 `.git`。所以“非仓库”用例原先建在临时仓库内部，必然被判定成仓库。修正为在 `%TEMP%` 另建独立目录，同时把“允许打开子目录”升级成产品语义：打开子目录会成功，但卡片必须显示实际仓库根（`--show-toplevel`），为此加了 `RootPath` 与 `RepositoryRootText`，自检补 `subdir-root` 断言。
2. git 在 Windows 返回正斜杠路径，与 `Path.Combine` 的 `\` 不一致，直接比较会失败；服务层统一用 `NormalizePath` 转成本机分隔符。
3. 清理临时仓库时 `Directory.Delete(…, true)` 抛 `UnauthorizedAccessException`（`.git` 里有只读对象文件），异常让进程直接退出、`RESULT` 都没打印。改为 `DeleteDirectoryBestEffort`：先递归清只读属性再删，失败只打 `cleanup-warning`，不影响结论。

边界：这一刀只是**读**。不做暂存/提交/切分支，不写仓库，不把结果写进服务端库；本机无仓库时界面只提示“填一个目录”，不影响工作区功能。

回归：`--ui-sort-selftest`、`--ui-workspace-search-selftest`、`--ui-resource-search-selftest`、`--ui-resource-filter-selftest`、`--ui-resource-paging-selftest` 五条全部 `RESULT OK`；桌面工程 0 错误；GUI 冷启动存活 5 秒（新 XAML 行与绑定加载正常）；自检遗留软删行已物理清理（`W=0 R=0 T=0`）。

**桌面本地 Git 仓库（第二刀：改动清单与提交差异）**

上一刀只给了计数与提交标题，看不出“改了哪些文件、某个提交到底改了什么”。这一刀补齐，并且第一次拿到真实界面截图——不是系统截图，是进程用 Avalonia `RenderTargetBitmap` 把自己的窗口离屏渲染成 PNG（不依赖桌面控制授权）。

| 位置 | 改动 |
| --- | --- |
| `LocalGitService` | 新增 `GitFileStatus(Code, Label, Path)` 与 `GitCommitDetail`；`status --porcelain=v1` 解析成中文标签（未跟踪/已修改/新增/已删除/已重命名/冲突/类型变化），单次最多留 200 条；新增 `ReadCommit(path, hash)`：`show --no-patch` 取头信息、`--name-status` 取文件、`--patch --unified=3` 取 diff，diff 超过 20000 字符截断并注明 |
| `MainWindowViewModel` | `RepositoryFiles`、`RepositoryFilesText`（“改动文件 N 个”）、`HasRepositoryFiles`；提交行改为 `RepositoryCommitViewModel`（自带 `OpenDetailCommand`，避免模板跨层取父级 DataContext）；`IsCommitDetailOpen`、`CommitDetailTitle/Meta`、`CommitDetailFiles`、`CommitDetailDiffText`、`HasCommitDetailDiff`、`HasCommitDetailError`、`CloseCommitDetail` 命令；打开仓库时清空上一轮的浮层状态 |
| `Views/MainWindow.axaml` | 仓库卡加改动清单（`ScrollViewer` 限高 140）；提交行改按钮、两行排版（hash+标题 / 作者日期）；新增只读 diff 浮层（820×680，等宽 12px，横向与纵向都可滚，Esc/关闭按钮退出） |
| `App.axaml.cs` | 加 `WindowReady` 静态回调，仅供渲染自检接管窗口 |
| `Program` | 新增 `--ui-repo-render-selftest`：真启动主窗口 → 关掉登录层 → 打开临时仓库 → 在视觉树里找渲染出来的提交按钮 → 点开浮层 → 在视觉树里找 diff 文本，并把两个时刻导出 PNG（`GITDESK_SHOT_DIR`） |

真实截图暴露并一并修掉的三个界面缺陷（都属既有问题，前几刀只看数据没看像素）：

1. 全局 `Button` 样式 `Height=30`，两行内容的提交行被硬裁，作者日期只剩下残影 → 提交按钮改 `Height="44"`。
2. 中间列 360px 宽塞 6 个控件的搜索行被挤爆：水印与按钮重叠、排序按钮和“刷新”挤出列外 → 中间列加宽到 420，搜索与排序拆成两行（左栏行数 7→8）。
3. 标题区说明文字（一整行中文）把“新建工作区”按钮挤到列外、按钮文字被截 → 说明加 `MaxWidth=240`，按钮文案缩成“新建”。

自检输出（exit=0）：

```text
CHECK render-open actual=true expected=true ok=True
CHECK render-commit-row actual=true expected=true ok=True
CHECK shot-repo-panel actual=true expected=true ok=True
CHECK render-overlay-state actual=true expected=true ok=True
CHECK render-diff-text actual=true expected=true ok=True
CHECK shot-commit-diff actual=true expected=true ok=True
RESULT OK failures=0
```

`--local-repo-selftest` 同步扩到 27 条断言，新增改动文件明细与提交详情：

```text
CHECK files-count         actual=2 expected=2
CHECK files-changed       actual=已修改 expected=已修改
CHECK files-untracked     actual=未跟踪 expected=未跟踪
CHECK files-summary       actual=改动文件 2 个
CHECK commit-detail-open  actual=true
CHECK commit-detail-files actual=1 / commit-detail-file=b.txt
CHECK commit-detail-has-diff actual=true（diff 含 "diff --git" 与 "+two")
CHECK commit-detail-closed   actual=false
RESULT OK failures=0
```

证据（`docs/evidence/`，由自检生成）：

- `repo-panel.png`：仓库卡——分支 `work`、`1 处改动 · 1 个未跟踪`、HEAD、仓库根、改动文件（`已修改 a.txt` / `未跟踪 untracked.txt`）、两条提交（作者日期完整）。
- `commit-diff.png`：提交浮层——标题 `3417d65 second commit`、文件 `新增 b.txt`、完整 diff 体、关闭按钮。

边界：本轮（第二刀）仍然只读。差异视图不做暂存/撤销，不把提交写回服务端；未跟踪文件不在 diff 里（git 语义如此），只在改动清单里出现。逐行高亮已在第三刀补齐、单文件暂存已在第四刀开放，均见下文。

回归：五条既有 UI 自检全部 `RESULT OK`；桌面工程 0 错误（7 条既有 MVVMTK0034 警告）；服务端未改，全量测试复跑 **47 通过 / 0 失败**；`GitDesk_Dev` 三表仍 `W=0 R=0 T=0`。

**桌面本地 Git 仓库（第三刀：diff 行级高亮、只看改动、逐文件增删）**

第二刀的 diff 是一整块等宽文本，看不出哪一行是新增、哪一行是删除，也不知道每个文件改了多少。这一刀只做只读增强——不碰暂存/提交/撤销，写操作必须先定安全边界。

| 位置 | 改动 |
| --- | --- |
| `LocalGitService` | 新增 `GitDiffLineKind`（Meta/Hunk/Added/Removed/Context）与 `GitDiffLine(Number, Text, Kind)`，并派生 `IsAdded/IsRemoved/IsHunk/IsMeta` 供 XAML 布尔样式绑定；新增 `GitFileStat(Path, Added, Removed)`；`GitCommitDetail` 扩出 `FileStats`、`Lines`、`AddedLines`、`RemovedLines`；`ReadCommit` 追加 `show --numstat` 并加 `ParseDiff` / `ClassifyDiffLine`；`GitFileStatus` 加 `StatText`（逐文件 +N −M） |
| `MainWindowViewModel` | 新增 `CommitDetailStats`、`CommitDetailLines`、`ShowOnlyDiffChanges`、`HasCommitDetailLines`、`CommitDetailDiffSummary`；`_allDiffLines` 保存全量行，`ApplyDiffFilter()` 按开关重建集合；`OnShowOnlyDiffChangesChanged` 触发重算；summary 在过滤时追加“只看改动”；`CloseCommitDetail` 清空新增集合；文件清单按路径回填 `StatText` |
| `Views/MainWindow.axaml` | 提交浮层改成 6 行结构（标题 / 文件清单+逐文件统计 / 统计+只看改动勾选 / 错误 / 逐行 ItemsControl / 关闭）；每行一个 `TextBlock`，用 `Classes.diffAdded="{Binding IsAdded}"` 等布尔绑定决定颜色，不写转换器、不硬编码颜色 |
| `Styles/AppStyles.axaml` | 新增 `TextBlock.diffAdded`（绿字+绿底）、`diffRemoved`（红字+红底）、`diffHunk`（强调色）、`diffMeta`（三级文字色），全部吃三档主题 token |
| `Program` | `--local-repo-selftest` 扩到 **42 条**：自检仓库新增第三个提交（改 `a.txt`，同时产生删除行与新增行），断言行分类、逐文件统计、summary 格式、只看改动前/后的行数与 summary、关闭后集合清空；`--ui-repo-render-selftest` 加 4 条视觉树断言（`diffAdded/diffRemoved/diffHunk` 样式类真的挂到渲染元素上） |

自检输出（`--local-repo-selftest`，exit=0，42 条全过）：

```text
CHECK commits                actual=3 expected=3
CHECK commit-detail-file     actual=a.txt expected=a.txt
CHECK commit-detail-file-stat actual=+1 −1 expected=+1 −1
CHECK diff-lines             actual=true
CHECK diff-line-added        actual=true
CHECK diff-line-removed      actual=true
CHECK diff-line-hunk         actual=true
CHECK diff-line-context      actual=true
CHECK diff-summary=1 个文件 · +1 −1
CHECK diff-only-hidden-context actual=false
CHECK diff-only-kept-added     actual=true
CHECK diff-only-fewer-lines    actual=true
CHECK diff-restored-lines      actual=10 expected=10
CHECK commit-detail-lines-cleared actual=0
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口离屏渲染，exit=0）：

```text
CHECK render-diff-text    actual=true
CHECK render-diff-added   actual=true
CHECK render-diff-removed actual=true
CHECK render-diff-hunk    actual=true
SHOT docs\evidence\repo-panel.png
SHOT docs\evidence\commit-diff.png
RESULT OK failures=0
```

证据（`docs/evidence/`，由自检重出覆盖）：

- `commit-diff.png`：标题 `a369493d third commit`；文件行 `已修改 a.txt` 右侧 `+1 −1`；统计行 `1 个文件 · +1 −1`；右端“只看改动”勾选框；diff 区 `-alpha` 红底、`+gamma` 绿底、`@@ -1,3 +1,3 @@` 强调色、`diff --git` 与 `index` 灰。
- `repo-panel.png`：仓库卡三条提交（`third commit` / `second commit` / `first commit`），作者日期完整。

已知限制（写进下一刀的待办，不是缺陷）：

- 重命名文件的 `--numstat` 行是 `old => new` 形式，按路径精确匹配会落空，该文件行不显示 `+N −M`；需要时按 rename 解析补。
- “只看改动”只隐藏上下文与文件头/索引行，不做 hunk 级折叠，也不显示行号列。
- 差异区固定 820×680，小提交留白偏多；大 diff 靠 `MaxDiffChars=20000` 截断并提示。

回归：`--local-repo-selftest` 42 条、`--ui-repo-render-selftest` 9 条均 `RESULT OK`；桌面工程 0 错误 / 0 警告；服务端未改，`GitDesk_Dev` 未落新数据（自检全在系统临时目录建仓库）。

**桌面本地 Git 仓库（第四刀：单文件暂存与取消暂存，首次写操作）**

前三刀全程只读。这一刀第一次写 `.git`，所以先把边界钉死，再动手：

1. **只执行两条命令**：`git add -- <path>`（暂存）与 `git restore --staged -- <path>`（取消暂存）。不执行 `add -A`、`commit`、`reset --hard`、`checkout`、`clean`，不改 `.git/config`，不联网。
2. **一次只动一个文件**，路径只来自 `git status` 的仓库内相对路径；服务层再校验一遍：非空、非绝对路径、不以 `-` 开头、不含 `.`/`..`/空路径段。
3. **两条命令都只改索引**：`add` 不动工作区内容，`restore --staged` 把索引退回工作区、文件本身不动；每一步都能用相反操作撤回。
4. **操作后立刻按同一仓库根重读快照**，计数、状态标签与按钮同步；失败只写状态栏，界面保持原状，不推测结果。
5. **提交、撤销工作区改动、切分支仍不开放**；重命名行（porcelain 的 `old -> new`）暂不显示按钮，避免点了必失败。

| 位置 | 改动 |
| --- | --- |
| `LocalGitService` | 新增 `StagePath` / `UnstagePath`、`RunIndexCommand`（退出码非 0 抛 git 原文）、`ValidateRelativePath`（拒绝绝对路径、`-` 前缀与 `..` 段） |
| `GitFileStatus` | 新增 `CanStage` / `CanUnstage`：按 porcelain 两列判定，`??` 只可暂存、`!!` 都不可、重命名行都不可 |
| `ViewModels/RepositoryFileViewModel.cs` | 新建。每行自带 `StageCommand` / `UnstageCommand` 与 `ShowStage` / `ShowUnstage`，模板不跨层取父级 DataContext（与提交行同一做法） |
| `MainWindowViewModel` | `RepositoryFiles` 改为包装类型；新增 `StageRepositoryFile` / `UnstageRepositoryFile` / `ApplyIndexChange`；`LoadLocalRepository` 返回 `bool` 并接受 `pathOverride`，保证“操作哪个仓库就刷新哪个仓库” |
| `Views/MainWindow.axaml` | 改动清单行改 `58,*,Auto`，末列 24px 高按钮，文案随状态在“暂存 / 取消暂存”间切换 |
| `Program` | `--local-repo-selftest` 42 → **51 条**，覆盖暂存 a.txt（code 由 ` M` 变 `M `）、撤销回 ` M`、暂存未跟踪文件（标签转“新增”、`2 处改动 · 0 个未跟踪`）、撤销回“未跟踪”；`--ui-repo-render-selftest` 加“按钮渲染 / Command 非空 / 点击后出现取消暂存 / 状态栏含已暂存”，并多导出一张 `repo-staged.png` |

自检输出（`--local-repo-selftest`，exit=0，51 条全过）：

```text
CHECK index-before-stage      actual=true
CHECK index-staged-code       actual=M  expected=M
CHECK index-staged-action     actual=true
CHECK index-staged-status     actual=true
CHECK index-restored-code     actual= M expected= M
CHECK index-restored-stage    actual=true
CHECK untracked-staged-label  actual=新增 expected=新增
CHECK untracked-staged-state  actual=2 处改动 · 0 个未跟踪
CHECK untracked-restored-label actual=未跟踪
CHECK untracked-restored-state actual=1 处改动 · 1 个未跟踪
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口，点按钮后等一帧再断言）：

```text
CHECK render-stage-button      actual=true
CHECK render-stage-command     actual=true
CHECK render-unstage-after-stage actual=true
CHECK render-stage-status      actual=true
SHOT docs\evidence\repo-staged.png
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-staged.png`：`a.txt` 行右侧按钮已变为“取消暂存”，`untracked.txt` 仍是“暂存”，状态栏显示“已暂存 a.txt”——证明点击链路、集合刷新与状态回写都真实生效。

已知限制：只有单文件操作，没有“全部暂存”；状态标签仍由 porcelain 整体判定（`M ` 与 ` M` 都显示“已修改”），用户靠右侧按钮文案区分索引/工作区；重命名的暂存/取消暂存与提交、撤销工作区改动均未做。

回归：`--local-repo-selftest` 51 条、`--ui-repo-render-selftest` 14 条均 `RESULT OK`；桌面工程 0 错误（7 条既有 MVVMTK0034 警告）；服务端与数据库未变。


**桌面本地 Git 仓库（第五刀：提交已暂存内容）**

第四刀把索引写口打开后，提交是顺理成章的下一步。规则先定：

1. **只提交已暂存内容**：执行 `git commit -m <message>`，不带 `-a`、不带 `--amend`、不带路径参数；工作区未暂存的改动不会进这次提交。
2. **提交信息校验**：`Trim` 后非空、≤200 字符、单行（含 `\r`/`\n` 直接拒绝），避免多行信息在界面与 git 之间产生歧义。
3. **没有暂存内容时禁止提交**：先跑 `git diff --cached --quiet`，退出码 0 表示索引与 HEAD 一致，直接返回“没有已暂存的文件，先点‘暂存’再提交”；退出码 1 才继续，其它退出码把 git 原文抛给状态栏。
4. **作者身份由仓库配置决定**：不传 `--author`，用仓库的 `user.name` / `user.email`；自检仓库已在初始化时 `git config` 设好，真实用户没配则由 git 自己报错、原文显示在状态栏。
5. **成功后按同一仓库根重读快照**，输入框清空，状态栏写“已提交 <短哈希>”，计数与提交列表同步；失败只写状态栏，仓库卡片保持原状。

| 位置 | 改动 |
| --- | --- |
| `LocalGitService` | 新增 `CommitStaged(root, message)`：三步校验 → `git diff --cached --quiet` 判空 → `git commit -m` → `rev-parse --short HEAD` 返回短哈希 |
| `GitRepositorySnapshot` | 新增 `StagedCount`，`Read` 时按 porcelain 首列非空格统计已暂存文件数 |
| `MainWindowViewModel` | 新增 `CommitMessage` / `RepositoryStagedCount` / `RepositoryStagedText` / `CommitStaged` 命令；`LoadLocalRepository` 赋值并重置；提交后先重读再写状态栏，避免被“已打开本地仓库”覆盖 |
| `Views/MainWindow.axaml` | 仓库卡在改动清单与提交列表之间加一行“提交信息 TextBox（水印‘只提交已暂存内容’）+ 提交按钮”，下一行显示“已暂存 N 个文件，可提交 / 没有已暂存的文件” |
| `Program` | `--local-repo-selftest` 51 → **62 条**：无暂存提交被拒、空信息被拒、正常提交后列表 3→4 且首条为 `selftest commit`、输入清空、暂存数归零、状态栏含“已提交”、工作区变 `0 处改动 · 1 个未跟踪`；`--ui-repo-render-selftest` 14 → **19 条**：提交按钮渲染、点击后首条提交为 `render commit`、输入清空，并多导出 `repo-committed.png` |

自检输出（`--local-repo-selftest`，exit=0，62 条全过，节选提交段）：

```text
CHECK commit-no-staged        actual=3 expected=3 ok=True
CHECK commit-no-staged-hint   actual=true expected=true ok=True
CHECK commit-empty-message    actual=3 expected=3 ok=True
CHECK commit-empty-hint       actual=true expected=true ok=True
CHECK commit-count            actual=4 expected=4 ok=True
CHECK commit-subject          actual=selftest commit expected=selftest commit ok=True
CHECK commit-message-cleared  actual= expected= ok=True
CHECK commit-staged-count     actual=0 expected=0 ok=True
CHECK commit-staged-text      actual=没有已暂存的文件 expected=没有已暂存的文件 ok=True
CHECK commit-status           actual=true expected=true ok=True
CHECK commit-state            actual=0 处改动 · 1 个未跟踪
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口，点“提交”后等一帧再断言）：

```text
CHECK render-commit-button    actual=true
CHECK render-commit-command   actual=true
CHECK render-committed-subject actual=render commit
CHECK render-committed-message actual=
SHOT docs\evidence\repo-committed.png
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-committed.png`：提交后仓库卡顶部变“0 处改动 · 1 个未跟踪”，提交行输入框已清空、提示“没有已暂存的文件”，提交列表首条为 `2a2cb43 render commit`，状态栏“已提交 2a2cb43，仓库已刷新”。

已知限制：只提交、不支持 `--amend` / 多行信息 / 指定作者 / 只提交部分 hunk；提交成功后不自动 push；无暂存文件时按钮仍可点（点了给明确提示，未做禁用态）；提交失败（如未配置 user.name）不会弹窗，只在状态栏显示 git 原文。

回归：`--local-repo-selftest` 62 条、`--ui-repo-render-selftest` 19 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。


**桌面本地 Git 仓库（第六刀：撤销工作区改动，首个破坏性操作）**

撤销会丢数据，所以规则比前几刀更紧：

1. **只执行一条命令**：`git restore -- <path>`。不带 `--staged`（不动索引）、不带 `--source`（只回到 HEAD/索引基线）、不带 `-f`、不批量、不联网。
2. **只对已跟踪文件的工作区改动开放**：按 porcelain 第二列判定，` M` / `MM` / ` D` 可撤销；`??`（未跟踪）、`!!`（已忽略）、`M `（只在索引、工作区干净）、重命名行一律不显示按钮。
3. **服务层二次拦截**：执行前跑 `git diff --quiet -- <path>`，退出码 0 说明工作区与索引一致、没有可撤销内容，直接拒绝；只有 1 才真正 restore。
4. **必须经过确认框**：点“撤销改动”只设置待撤销路径并打开确认框，文案写明“未提交的修改会丢失，无法恢复”；取消关闭、改动保留，确认才执行。
5. **一次只撤一个文件**，路径同样走 `ValidateRelativePath`（非空、非绝对、不以 `-` 开头、无 `.`/`..`/空段）；成功后按同一仓库根重读，失败只写状态栏。
6. **不做 `git clean`**：未跟踪文件（含新文件）不在本轮范围，避免误删用户没进版本库的东西。

| 位置 | 改动 |
| --- | --- |
| `LocalGitService` | `GitFileStatus` 新增 `CanDiscard`（看第二列）；新增 `DiscardPath`：路径校验 → `git diff --quiet -- <path>` 判空 → `git restore -- <path>` |
| `RepositoryFileViewModel` | 构造参数加 `discard` 回调，新增 `DiscardCommand` / `CanDiscard` / `ShowDiscard` |
| `MainWindowViewModel` | 新增 `IsDiscardConfirmOpen` / `DiscardTargetPath` / `DiscardTargetCode` / `DiscardConfirmText`；`RequestDiscard`（只弹框）、`ConfirmDiscard`（执行 + 重读）、`CancelDiscard`；`LoadLocalRepository` 重置这些状态 |
| `Views/MainWindow.axaml` | 改动清单行改 `58,*,Auto,Auto`，末列“撤销改动”红字按钮；新增确认浮层（标题/说明/路径/不可恢复提示/取消与撤销） |
| `Program` | `--local-repo-selftest` 62 → **76 条**：确认框打开但未执行、取消后改动保留、确认后内容回到 HEAD、状态回 `0 处改动 · 1 个未跟踪`、未跟踪行不显示撤销；`--ui-repo-render-selftest` 19 → **24 条**：撤销按钮渲染、点击出确认框、取消关闭，并导出 `repo-discard-confirm.png` |

自检输出（`--local-repo-selftest`，exit=0，76 条全过，节选撤销段）：

```text
CHECK discard-before-state      actual=1 处改动 · 1 个未跟踪
CHECK discard-row-visible       actual=true expected=true ok=True
CHECK discard-untracked-hidden  actual=true expected=true ok=True
CHECK discard-confirm-open      actual=true expected=true ok=True
CHECK discard-confirm-target    actual=a.txt expected=a.txt ok=True
CHECK discard-confirm-warning   actual=true expected=true ok=True
CHECK discard-not-executed      actual=1 处改动 · 1 个未跟踪
CHECK discard-file-kept         actual=true expected=true ok=True
CHECK discard-cancel-closed     actual=true expected=true ok=True
CHECK discard-cancel-state      actual=1 处改动 · 1 个未跟踪
CHECK discard-confirm-closed    actual=true expected=true ok=True
CHECK discard-state             actual=0 处改动 · 1 个未跟踪
CHECK discard-status            actual=true expected=true ok=True
CHECK discard-file-restored     actual=true expected=true ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口，点“撤销改动”后等一帧再断言）：

```text
CHECK render-discard-button    actual=true
CHECK render-discard-command   actual=true
CHECK render-discard-confirm   actual=true
CHECK render-discard-cancelled actual=true
SHOT docs\evidence\repo-discard-confirm.png
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-discard-confirm.png`：深色主题下遮罩 + 确认框，标题“撤销改动？”、正文“将丢弃 a.txt 在工作区里的未提交改动（已修改），此操作无法恢复。”、等宽路径 `a.txt`、红色“撤销改动”按钮；左侧 `a.txt` 行同时有“暂存”与红字“撤销改动”，`untracked.txt` 行只有“暂存”。

已知限制：只撤单文件工作区改动，没有“全部撤销”；未跟踪文件需用户自己删（故意不做 `git clean`）；撤销后没有“最近撤销”缓冲（不可恢复是设计选择）；索引里的改动仍是“取消暂存”而不是撤销；确认框不做二次输入。

回归：`--local-repo-selftest` 76 条、`--ui-repo-render-selftest` 24 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。


**桌面本地 Git 仓库（第七刀：全部暂存与取消全部暂存）**

单文件操作跑通后，最常被点的是“全都加进去 / 全都退回来”。这一刀只做批量索引，不碰工作区内容：

1. **只执行两条命令**：全部暂存 `git add -A`（在仓库根执行，含新增与删除）；取消全部暂存 `git restore --staged .`。不执行 `clean`、`reset --hard`、`checkout`，不联网。
2. **只改索引，可整体撤回**：`add -A` 不动文件内容，`restore --staged .` 把整个索引退回工作区；两步互为逆操作，都不会丢用户写的东西。
3. **没有 HEAD 时拒绝取消全部暂存**：先 `rev-parse --verify HEAD`，失败说明仓库还没有提交，直接提示“这个仓库还没有提交，暂不支持全部取消暂存”，不退回 `git rm --cached` 这类危险替代。
4. **不做“全部撤销工作区改动”**：那是批量破坏性操作，需要独立的范围确认与更重的提示，留给下一刀。
5. **入口只在有改动时可见**：两个按钮放在“改动文件 N 个”这一行右侧，`HasRepositoryFiles` 为假时整行隐藏；操作后按同一仓库根重读，计数、标签与按钮同步。

| 位置 | 改动 |
| --- | --- |
| `LocalGitService` | 新增 `StageAll`（`git add -A`）、`UnstageAll`（先验 HEAD 再 `git restore --staged .`）、`RequireRepositoryRoot`（批量前置校验） |
| `MainWindowViewModel` | 新增 `StageAllChanges` / `UnstageAllChanges` 命令与共用 `ApplyBatchIndexChange`：调用 → 重读 → 状态栏写“全部暂存完成，当前已暂存 N 个文件 / 全部取消暂存完成…” |
| `Views/MainWindow.axaml` | “改动文件 N 个”行改 `*,Auto,Auto`，右侧两个 22px 小按钮“全部暂存 / 取消全部暂存” |
| `Program` | `--local-repo-selftest` 76 → **89 条**：全部暂存后暂存数 2、状态 `2 处改动 · 0 个未跟踪`、`a.txt` 仍“已修改”、`untracked.txt` 变“新增”、所有行都出现“取消暂存”；取消全部暂存后回 `1 处改动 · 1 个未跟踪`、暂存数 0、`untracked.txt` 回“未跟踪”、所有行都回到“暂存”；`--ui-repo-render-selftest` 24 → **28 条**：两个批量按钮存在且 `Command` 非空 |

自检输出（`--local-repo-selftest`，exit=0，89 条全过，节选批量段）：

```text
CHECK batch-before-state         actual=1 处改动 · 1 个未跟踪
CHECK batch-stage-count          actual=2 expected=2 ok=True
CHECK batch-stage-state          actual=2 处改动 · 0 个未跟踪
CHECK batch-stage-status         actual=true expected=true ok=True
CHECK batch-stage-label-a        actual=已修改 expected=已修改 ok=True
CHECK batch-stage-label-untracked actual=新增 expected=新增 ok=True
CHECK batch-stage-all-unstage    actual=true expected=true ok=True
CHECK batch-unstage-count        actual=0 expected=0 ok=True
CHECK batch-unstage-state        actual=1 处改动 · 1 个未跟踪
CHECK batch-unstage-status       actual=true expected=true ok=True
CHECK batch-unstage-label-untracked actual=未跟踪 expected=未跟踪 ok=True
CHECK batch-unstage-all-stage    actual=true expected=true ok=True
CHECK batch-cleanup-state        actual=0 处改动 · 1 个未跟踪
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口，只断言按钮与命令，不点击以免改变后续步骤）：

```text
CHECK render-stage-all-button    actual=true
CHECK render-stage-all-command   actual=true
CHECK render-unstage-all-button  actual=true
CHECK render-unstage-all-command actual=true
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-panel.png`（已重出）：仓库卡“改动文件 2 个”右侧是“全部暂存 / 取消全部暂存”两个小按钮，下方每行的单文件按钮仍各自独立，状态栏“已打开本地仓库 work”。

已知限制：批量操作没有二次确认（因为只动索引、可撤回）；不做“全部撤销工作区改动”；`add -A` 会把被忽略的规则照 git 默认走（`-A` 不自动加入 ignored 文件）；仓库很大时批量暂存可能变慢，界面暂无进度提示（10s 超时会抛 git 原文）。

回归：`--local-repo-selftest` 89 条、`--ui-repo-render-selftest` 28 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第八刀：全部撤销工作区改动）**

第七刀的批量索引只动索引，这一刀是它危险的对手方：一次性丢掉所有未提交的工作区改动。规则按“尽量小、尽量可解释”定：

1. **只执行 `git restore .`**：在仓库根执行，不带 `--staged`、不带 `--source`、不带路径参数。语义是“工作区回到索引”，因此已暂存的改动原样留在索引里，未跟踪的新文件不受影响；不做 `git clean`，也不做 `reset --hard`。
2. **先证明真的没改动**：执行前跑 `git diff --quiet`，退出码 0 说明工作区与索引一致，直接返回“没有可撤销的工作区改动”，不空跑命令。
3. **确认框必须列清单**：点按钮只打开确认框，正文写“将丢弃这 N 个文件在工作区里的未提交改动，此操作无法恢复。”，下方可滚动词框逐条列出受影响路径（最多 10 条，超出收成“共 N 个”），再补一句范围说明：已暂存内容保持不动、未跟踪的新文件不会被删除。
4. **取消是默认结局**：取消按钮在左、低调样式；红字“全部撤销”在右。取消后计数、清单、按钮全部不变（自检断言 `discard-all-cancel-kept`）。
5. **只在真有可撤销文件时出现**：`HasDiscardableFiles` 取 `RepositoryFiles.Any(f => f.ShowDiscard)`，与单文件“撤销改动”同一判据；文件全被暂存或只剩未跟踪文件时按钮隐藏。
6. **执行后同一仓库根重读**：撤销完按当前根重跑 `LoadLocalRepository`，计数归零、按钮隐藏、状态栏写“已撤销全部工作区改动（N 个文件）”。

| 位置 | 改动 |
| --- | --- |
| `LocalGitService` | 新增 `DiscardAll(root)`：`git diff --quiet` 判空 → `git restore .`；复用 `RequireRepositoryRoot` 做根校验 |
| `MainWindowViewModel` | 新增 `HasDiscardableFiles` / `IsDiscardAllConfirmOpen` / `DiscardAllConfirmText` / `DiscardAllFilesText`，命令 `RequestDiscardAll` / `ConfirmDiscardAll` / `CancelDiscardAll`，共用 `BuildFileListText`（≤10 条，超出写“共 N 个”）；`LoadLocalRepository` 里赋值 `HasDiscardableFiles` |
| `Views/MainWindow.axaml` | 批量行改成 `StackPanel` 两行（标签一行、三个按钮一行），修掉“全部撤销”被卡片右缘裁掉；新增 500px 批量撤销确认浮层（标题 + 计数 + 可滚动词框 + 灰色范围说明 + 取消/红字全部撤销） |
| `Program` | `--local-repo-selftest` 89 → **103 条**；`--ui-repo-render-selftest` 28 → **33 条**，新增 `repo-discard-all-confirm.png` |

自检输出（`--local-repo-selftest`，exit=0，103 条全过，节选批量撤销段）：

```text
CHECK discard-all-visible              actual=true expected=true ok=True
CHECK discard-all-open                 actual=true expected=true ok=True
CHECK discard-all-count-text           actual=true expected=true ok=True
CHECK discard-all-lists-a              actual=true expected=true ok=True
CHECK discard-all-excludes-untracked   actual=true expected=true ok=True
CHECK discard-all-not-executed         actual=1 处改动 · 1 个未跟踪 expected=1 处改动 · 1 个未跟踪 ok=True
CHECK discard-all-cancel-closed        actual=true expected=true ok=True
CHECK discard-all-cancel-kept          actual=true expected=true ok=True
CHECK discard-all-closed               actual=true expected=true ok=True
CHECK discard-all-state                actual=0 处改动 · 1 个未跟踪 expected=0 处改动 · 1 个未跟踪 ok=True
CHECK discard-all-status               actual=true expected=true ok=True
CHECK discard-all-file-restored        actual=true expected=true ok=True
CHECK discard-all-untracked-kept       actual=true expected=true ok=True
CHECK discard-all-button-hidden        actual=true expected=true ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口，截图前先 `window.UpdateLayout()` 强制重排）：

```text
CHECK render-discard-all-button     actual=true
CHECK render-discard-all-command    actual=true
CHECK render-discard-all-confirm    actual=true
SHOT docs\evidence\repo-discard-all-confirm.png
CHECK render-discard-all-cancelled  actual=true
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-discard-all-confirm.png`：批量撤销确认框，标题“撤销全部工作区改动？”、正文“将丢弃这 1 个文件在工作区里的未提交改动，此操作无法恢复。”、文件框 `a.txt`、灰色说明“只撤销未暂存的改动：已点过‘暂存’的内容保持不动，未跟踪的新文件也不会被删除。撤销后无法恢复。”、右下红字“全部撤销”。
- `repo-panel.png`（已重出）：三个批量按钮独占一行、全部落在卡片内；未跟踪行仍只有“暂存”。

这一刀又撞到“只看数据不看像素会漏”的同类问题：批量三按钮原本和“改动文件 N 个”同一行，控件断言（存在、`Command` 非空）全 True，但真截图里“全部撤销”被卡片右缘切掉一半——`IsVisible` / `Command` 断言对布局裁切完全免疫。改成两行后卡片高了约 26px，提交列表仍能看到三条提交与提示行。

已知限制：撤销不可恢复（没有 `stash` 缓冲，故意不做）；不做 `git clean`，未跟踪文件不会被删；暂存区内容不受影响，要连索引一起清得先“取消全部暂存”；仓库很大时 `git restore .` 可能变慢，界面暂无进度提示（10s 超时抛 git 原文）；确认框不做二次输入校验。

回归：`--local-repo-selftest` 103 条、`--ui-repo-render-selftest` 33 条均 `RESULT OK`；`--ui-sort-selftest` 在重启本地 Web（44359）后 `RESULT OK failures=0`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第九刀：diff 行号栏）**

看 diff 时最容易问的一句是“这改动在原文件第几行”。这一刀只补显示，不碰任何写操作：

1. **行号从 hunk 头推**：解析 `@@ -12,7 +12,9 @@` 的两侧起始行号，然后逐行推：上下文两侧同时 +1、删除只加旧侧、新增只加新侧。
2. **两侧各一列、缺的那侧留空**：删除行只有旧行号，新增行只有新行号；文件头、`index`、模式变更、hunk 头这些行两列都空，保持竖线连续不跳格。
3. **只显示不参与判断**：行号是 `GitDiffLine` 上的只读属性，与 `Kind` 判定、`只看改动` 过滤、逐文件统计互不影响；`只看改动` 打开后行号不重排，仍指向真实文件行，正好暴露“跳号”。
4. **对齐交给布局，不交给空格**：行容器换成 `Grid ColumnDefinitions="34,34,1,*"`，两列行号 `TextAlignment=Right`，中间 1px 竖线用 `Border` 画；字号/缩放变化都不会错位。
5. **`\ No newline at end of file` 不能打断 hunk**：这类标记属于 hunk 内部，只有 `diff --git` 才开启新文件；把标记判成“hunk 结束”会让它后面的 `+/-` 行全部丢行号（真实仓库里末尾无换行的文件几乎都会遇到）。

| 位置 | 改动 |
| --- | --- |
| `LocalGitService` | `GitDiffLine` 新增 `OldNumber` / `NewNumber`（`int?`）与 `OldText` / `NewText`（空串表示无）；`ParseDiff` 增加 hunk 头解析 `TryParseHunkHeader` 与逐行推号；`\ No newline` 等标记不再重置 hunk 状态 |
| `Views/MainWindow.axaml` | diff 行模板从单个 `TextBlock` 改为 `Grid`：旧行号列 34、新行号列 34、1px 分隔线、正文列；行级高亮类从 `TextBlock` 移到行容器 `Grid` |
| `Styles/AppStyles.axaml` | 新增 `Grid.diffAdded/diffRemoved/diffHunk/diffMeta` 及其子 `TextBlock` 前景色；保留原 `TextBlock.diff*` 以防其他位置引用 |
| `Program` | `--local-repo-selftest` 103 → **112 条**（行号取值、空侧、hunk 内标记、只看改动后行号不重排）；`--ui-repo-render-selftest` 33 → **35 条**（行容器是 `Grid`、两列行号真的渲染出来） |

自检输出（`--local-repo-selftest`，exit=0，112 条全过，节选行号段）：

```text
CHECK diff-gutter-context-numbers  actual=1/1     expected=1/1     ok=True
CHECK diff-gutter-last-context     actual=2/2     expected=2/2     ok=True
CHECK diff-gutter-removed-old      actual=3/null  expected=3/null  ok=True
CHECK diff-gutter-removed-text     actual=3|      expected=3|      ok=True
CHECK diff-gutter-added-new        actual=null/3  expected=null/3  ok=True
CHECK diff-gutter-added-text       actual=+delta  expected=+delta  ok=True
CHECK diff-gutter-added-text-columns actual=|3    expected=|3      ok=True
CHECK diff-gutter-meta-blank       actual=ok      expected=ok      ok=True
CHECK diff-only-keeps-numbers      actual=null/3  expected=null/3  ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-diff-added       actual=true expected=true ok=True
CHECK render-diff-removed     actual=true expected=true ok=True
CHECK render-diff-hunk        actual=true expected=true ok=True
CHECK render-diff-gutter-old  actual=true expected=true ok=True
CHECK render-diff-gutter-new  actual=true expected=true ok=True
SHOT docs\evidence\commit-diff.png
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff.png`（已重出）：`842f704 render commit` 浮层，`a.txt` `+1 −3`；左侧行号栏上旧下新两列右对齐，删除行显示 1/2/3、新增行显示 1，中间 1px 竖线贯穿；文件头与 `\ No newline` 行保持空白不跳格。

这一刀连踩两个“只有证据才会说”的坑：

- **逻辑坑**：第一版把 `\ No newline at end of file` 判成 meta 并顺手结束 hunk，结果它后面的 `+delta` 直接丢了新行号——自检里 `diff-gutter-added-new` 期望 `null/3` 实际 `null/`，一跑就暴露；真实仓库里末尾没换行的文件极常见，这不是测试造出来的边角。
- **像素坑**：第一版为了少改模板，把行号拼进字符串用空格对齐（`123 │ +x`），自检全绿，但放大截图后行号根本不在一条竖线上——文本渲染对前导空格的处理和想象不同。改成 `Grid` 固定列后，对齐由布局保证。

已知限制：行号列宽固定 34px，超过 5 位数的极端大文件会挤压（未做自适应）；行号不可点击、不能按行选中；hunk 折叠、行内跳转仍未做。

回归：`--local-repo-selftest` 112 条、`--ui-repo-render-selftest` 35 条均 `RESULT OK`；`--ui-sort-selftest` 与 `--ui-selftest` 在本地 Web（44359）启动后复跑通过；桌面工程 0 错误 7 警告（全部是既有 `_workspaceTotalCount` 直引告警）；服务端与数据库未变。

**桌面本地 Git 仓库（第十刀：hunk 折叠）**

大文件的提交 diff 常有十几段改动，全展开时“这文件到底改了哪几块”看不出来。这一刀仍然只动显示层：折叠是视图状态，不改 `git` 参数、不改 `--numstat` 统计、不碰索引：

1. **折叠单位是 hunk，不是文件**：`@@` 头永远留着，只收正文；这样折叠后仍能看清“改了第几段、改了几行”，也能一段段展开。
2. **行归属先算清楚**：遍历时给每行记 `hunkOfLine` 与 `hunkBodies`，`@@` 头记所属 hunk 序号而不是 `-1`——否则“这行能不能折叠”的判断会全为假，按钮根本不出现。
3. **`\ No newline` 这类标记算正文**：它同样被收进折叠，所以计数与折叠后的行数一致，不会出现“折叠了 N 行但少了一行”的对不上。
4. **折叠状态独立于“只看改动”**：`ShowOnlyDiffChanges` 打开时折叠仍生效，两个开关互不重置；摘要会追加 `· 折叠 N 段`，与被隐藏的行数一起交代清楚。
5. **折叠按钮放在正文列最左侧**：先试过“行尾按钮 + `*` 正文列”，结果 `*` 列把每行宽度约束到视口，长 diff 行直接被裁掉、横向滚动也没了；改成 `34,34,1,Auto` 让行宽回到内容宽度，按钮挪到 hunk 文本左边，无论多长的行都点得到。
6. **重新打开即复位**：`CloseCommitDetail` 清空 `_collapsedHunks`，换提交不会继承上一次的折叠；展开后按钮文案在“折叠/展开”之间翻转。

| 位置 | 改动 |
| --- | --- |
| `ViewModels/DiffRowViewModel.cs` | 新增：包一层 `GitDiffLine` 并透传 `Kind`/`Text`/`OldNumber`/`NewNumber`/`OldText`/`NewText`/`IsAdded` 等；新增 `HunkIndex`、`CanToggle`、`IsCollapsed`、`ToggleLabel`（折叠/展开）、`HiddenText`（`…已折叠 N 行`）、`HasHiddenText`、`IsSelected（勾选）/CanUnstageHunk/CanSelectHunk、StageHunkCommand/CanStageHunk、UnstageHunkCommand、ToggleCommand` |
| `ViewModels/MainWindowViewModel.cs` | `CommitDetailLines` 改为 `ObservableCollection<DiffRowViewModel>`；新增 `_collapsedHunks`（`HashSet<int>`）与 `ToggleHunk`；`ApplyDiffFilter` 重写为“先算行归属 → 再按折叠跳过正文 → 再套只看改动”，摘要追加折叠段数；`CloseCommitDetail` 清空折叠状态 |
| `Views/MainWindow.axaml` | diff 行模板列定义 `34,34,1,Auto`；正文列改为 `StackPanel`（折叠按钮 → 行文本 → 折叠提示） |
| `Program` | `--local-repo-selftest` 112 → **128 条**（折叠隐藏正文/提示文案/按钮文案/摘要、只看改动下折叠仍生效、展开复位、重开复位；新增“首尾各改一行得到两个 hunk，折叠第一个不影响第二个”5 条）；`--ui-repo-render-selftest` 35 → **41 条**（按钮可见且 `Command` 非空、点击后 hunk 正文消失且出现提示、再点展开回 11 行、出 `commit-diff-collapsed.png`） |

自检输出（`--local-repo-selftest`，exit=0，128 条全过，节选折叠段）：

```text
CHECK diff-collapse-hides-body        actual=0       expected=0       ok=True
CHECK diff-collapse-hidden-text       actual=…已折叠 6 行 expected=…已折叠 6 行 ok=True
CHECK diff-collapse-label             actual=展开     expected=展开     ok=True
CHECK diff-collapse-summary           actual=ok      expected=ok      ok=True
CHECK diff-collapse-count             actual=5       expected=5       ok=True
CHECK diff-collapse-expand            actual=11      expected=11      ok=True
CHECK diff-collapse-reset-on-open     actual=11      expected=11      ok=True
CHECK diff-multi-hunk-count           actual=2       expected=2       ok=True
CHECK diff-multi-first-hidden         actual=false   expected=false   ok=True
CHECK diff-multi-second-intact        actual=true    expected=true    ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-hunk-toggle          actual=true expected=true ok=True
CHECK render-hunk-collapsed       actual=True expected=True ok=True
CHECK render-hunk-collapsed-hint  actual=true expected=true ok=True
CHECK render-hunk-expand-button   actual=true expected=true ok=True
CHECK render-hunk-expanded        actual=11   expected=11   ok=True
SHOT docs\evidence\commit-diff-collapsed.png
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff.png`（已重出）：展开态，hunk 行括号前是“折叠”按钮（`折叠 @@ -1,3 +1,3 @@`），三行删除与一行新增、两列行号、1px 竖线照旧。
- `commit-diff-collapsed.png`（新）：折叠态，hunk 行显示“展开 @@ -1,3 +1,3 @@ …已折叠 6 行”，正文只留文件头与 hunk 头；顶部摘要“1 个文件 · +1 −3 · 折叠 1 段”。

这一刀仍是“数据对、像素错”的老套路，两个坑都只在证据里现形：

- **逻辑坑**：第一版把 `@@` 头的 `hunkOfLine` 记成 `-1`，于是 `CanToggle` 全为假，按钮压根没渲染出来；本地断言却因为“命令能执行”而全绿——视图自检按文案“折叠”去找按钮，抓到的是每行都挂着、靠 `IsVisible` 隐藏的那一份，命令执行成 no-op。加上 `IsVisible && DataContext is DiffRowViewModel { CanToggle: true }` 才算真点到。
- **布局坑**：为了“按钮贴行尾”先把正文列写成 `*`，测量到行宽恰好等于视口（763 / 775），长行必然被裁且没横向滚动；改回 `Auto` 后行宽随内容，按钮改放正文列最左侧，长行也不影响可点性。

已知限制：折叠状态不持久化，关闭浮层即丢；不支持“全部折叠/全部展开”一键操作；折叠不改变 diff 行数统计（`+N −M` 始终按真实增删行算）；hunk 头仍需横向滚动才能看到右侧提示（长行时）；不做按行跳转与行选中。

回归：`--local-repo-selftest` 128 条、`--ui-repo-render-selftest` 41 条均 `RESULT OK`；桌面工程 0 错误（本轮改动仅 XAML + VM + 自检，未碰服务端）；服务端与数据库未变。

**桌面本地 Git 仓库（第十一刀：全部折叠 / 全部展开）**

一段段点折叠在十几段的 diff 上是体力活。这一刀补两个批量开关，仍然是纯视图状态：

1. **只折有正文的 hunk**：先记录“哪些 hunk 的正文条数大于 0”，批量折叠只处理这一组；正文为 0 的段折了也没变化，不进集合，摘要里的段数才和眼睛看到的一致。
2. **一个按钮两态、幂等**：已经全折叠时再点“全部折叠”不重算也不重排（避免列表抖动）；同理“全部展开”在没有折叠时是空操作。
3. **摘要跟着走**：`折叠 N 段` 仍由状态集合推导，批量折叠后自然显示“折叠 2 段”，展开后这段后缀消失，不需要额外维护计数。
4. **入口放在统计行右侧**：与“只看改动”同一行、同一层级，没有可折叠 hunk 时（空 diff、纯二进制/重命名）两个按钮一起隐藏，不占位。

| 位置 | 改动 |
| --- | --- |
| `ViewModels/MainWindowViewModel.cs` | 新增 `_collapsibleHunks`（有正文的 hunk 序号，升序）、`CanCollapseOrExpandHunks`、`CollapseAllHunksCommand` / `ExpandAllHunksCommand`；`ApplyDiffFilter` 末尾重建可折叠集合与可见性；`CloseCommitDetail` 一并清空 |
| `Views/MainWindow.axaml` | 统计行右列改为 `StackPanel`：`全部折叠`、`全部展开`（`ghost`、22 高）→ `只看改动` 复选框 |
| `Program` | `--local-repo-selftest` 128 → **135 条**（全折叠后 2 段都标折叠、正文清空、摘要“折叠 2 段”、重复点幂等、展开回 16 行且摘要去掉折叠后缀、再点幂等）；`--ui-repo-render-selftest` 41 → **46 条**（两按钮可见、点“全部折叠”后行数减少、出图、点“全部展开”回 11 行） |

自检输出（`--local-repo-selftest`，exit=0，135 条全过，节选）：

```text
CHECK diff-collapse-all-count        actual=2       expected=2       ok=True
CHECK diff-collapse-all-hides-bodies actual=false   expected=false   ok=True
CHECK diff-collapse-all-summary      actual=ok      expected=ok      ok=True
CHECK diff-collapse-all-idempotent   actual=2       expected=2       ok=True
CHECK diff-expand-all-restores       actual=16      expected=16      ok=True
CHECK diff-expand-all-clears-summary actual=ok      expected=ok      ok=True
CHECK diff-expand-all-idempotent     actual=16      expected=16      ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-collapse-all-button    actual=true expected=true ok=True
CHECK render-expand-all-button      actual=true expected=true ok=True
CHECK render-collapse-all-applied   actual=True expected=True ok=True
SHOT docs\evidence\commit-diff-collapse-all.png
CHECK shot-commit-diff-collapse-all actual=true expected=true ok=True
CHECK render-expand-all-applied     actual=11   expected=11   ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff-collapse-all.png`（新）：统计行右侧“全部折叠 / 全部展开”与“只看改动”同排不挤；diff 只剩文件头与 `展开 @@ -1,3 +1,3 @@ …已折叠 6 行`，摘要“1 个文件 · +1 −3 · 折叠 1 段”。

这一刀的第一个断言是错的，暴露的是测试自己没基准：`multiFullCount` 在“已折叠第一段”之后才取，期望值写成 11、实际 16，两条立刻红。改成在打开详情后立刻取基准，断言才有意义——批量操作类改动最容易在这里自欺，先有“全展开是多少行”的基准，才谈得上“折了之后还是不是它”。

已知限制：批量折叠不区分“只折有改动的段”与“折全部上下文段”（当前按 hunk 折，不细分）；没有“记住上次折叠状态”，关闭浮层即复位；折叠不影响 `+N −M` 统计与逐文件数字。

回归：`--local-repo-selftest` 135 条、`--ui-repo-render-selftest` 46 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第十二刀：点文件名看工作区差异）**

改动清单只说“a.txt 已修改”，看不到改了什么。这一刀让文件名可点，弹出只读差异，复用已交付的浮层（行号、高亮、逐文件统计、只看改动、单段/全部折叠全都直接可用）：

1. **三个来源按文件状态选**：未跟踪文件没有 diff，读内容做预览（每行按新增、限量 200 行）；只有索引改动的文件读 `git diff --cached -- <path>`（索引 vs HEAD）；其余读 `git diff -- <path>`（工作区 vs 索引）。标题副行直接写明是哪种口径，避免把“已暂存”的差异当成“还没暂存”。
2. **只读**：三个来源全是 `git diff`/文件读取，不写索引、不改工作区、不联网；不看 diff 也能照常暂存/撤销。
3. **路径双击入口是文件名本身**：清单行本来就挤（状态、路径、暂存、撤销），不再加第五个按钮；路径改成 `ghost` 按钮（左对齐、无边框、截断省略号），悬停有 tooltip“查看这个文件的差异”，标题行补一句“点文件名看差异”。
4. **空差异给结论不给空白**：文件刚被暂存或刚被还原时 diff 为空，浮层写“这个文件现在没有差异（可能已被暂存或已被还原）”，而不是一片空白。
5. **路径仍在仓库根之下**：未跟踪预览会 `GetFullPath` 后校验前缀，`..` 之类的相对路径无法逃出仓库目录。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `GitWorkingDiff`（行、文本、增删、截断、`IsPreview`）与 `ReadWorkingDiff(root, path, staged, untracked)`；未跟踪走 `BuildUntrackedPreview`（200 行上限 + 根目录前缀校验） |
| `ViewModels/RepositoryFileViewModel.cs` | 构造多一个 `openDiff` 回调，新增 `OpenDiffCommand` |
| `ViewModels/MainWindowViewModel.cs` | 新增 `OpenWorkingDiff`：按状态选口径 → 复用提交浮层的字段与 `ApplyDiffFilter`（折叠/只看改动照旧）→ 单文件文件行与 `+N −M`；清单标题改为“改动文件 N 个 · 点文件名看差异” |
| `Views/MainWindow.axaml` | 改动清单的路径 `TextBlock` 换成 `Button Classes="ghost"`（左对齐、无内边距、截断省略号、tooltip），绑定 `OpenDiffCommand` |
| `Program` | `--local-repo-selftest` 135 → **148 条**（工作区 diff 打开/标题/口径/`-beta`/`+delta`/摘要/可折叠、未跟踪预览 1 行新增、已暂存后改读 cached diff）；`--ui-repo-render-selftest` 46 → **50 条**（文件名按钮可点、浮层打开、`+one and more` 渲染出来、出图） |

自检输出（`--local-repo-selftest`，exit=0，148 条全过，节选）：

```text
CHECK workdiff-open              actual=true expected=true ok=True
CHECK workdiff-title             actual=a.txt expected=a.txt ok=True
CHECK workdiff-meta-worktree     actual=true expected=true ok=True
CHECK workdiff-removed-line      actual=true expected=true ok=True
CHECK workdiff-added-line        actual=true expected=true ok=True
CHECK workdiff-summary           actual=1 个文件 · +1 −1 expected=1 个文件 · +1 −1 ok=True
CHECK workdiff-hunk-toggle       actual=true expected=true ok=True
CHECK workdiff-untracked-preview actual=true expected=true ok=True
CHECK workdiff-meta-staged       actual=true expected=true ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-workdiff-entry actual=true expected=true ok=True
CHECK render-workdiff-open  actual=true expected=true ok=True
CHECK render-workdiff-diff  actual=true expected=true ok=True
SHOT docs\evidence\repo-working-diff.png
CHECK shot-repo-working-diff actual=true expected=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-working-diff.png`（新）：标题 `a.txt`、副行“工作区未暂存改动（工作区 vs 索引）”、文件行 `已修改 a.txt +1 −3`、统计“1 个文件 · +1 −3”；正文 `折叠 @@ -1,3 +1 @@`、三行删除 + 一行新增、旧/新行号与竖线齐全。
- `repo-panel.png`（已重出）：清单标题“改动文件 2 个 · 点文件名看差异”，`a.txt`、`untracked.txt` 为可点文件名（无边框、不挤压右侧按钮）。

这一刀的坑在自检自己写错了事实：渲染断言里照抄本地自检的 `+delta`，但渲染仓库那一轮的 `a.txt` 内容是 `one and more`，实际新增行是 `+one and more`，一跑就红。两个自检脚本各自造仓库，断言里的字面量必须跟着各自的准备代码走，不能互抄。

已知限制：未跟踪预览只读前 200 行、按“全部新增”展示（没有真实 diff 语义）；二进制文件 `git diff` 只有一行 `Binary files … differ`；重命名行（`a -> b`）暂不开放点看；浮层关闭不保留滚动位置；预览不判断文件编码（按 UTF-8 读，乱码时只影响显示）。

回归：`--local-repo-selftest` 148 条、`--ui-repo-render-selftest` 50 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第十三刀：只暂存一段 hunk）**

一个文件里改了三处、只想提交其中一处，这是 Git 客户端最实用也最容易做错的功能。这一刀先定边界再实现：

**边界**：只在“工作区 vs 索引”的差异里给入口；一次只处理一个 hunk；只写索引、不动工作区；可整文件“取消暂存”撤回；不做行级选择、不做多段批量选、不碰未跟踪与重命名。

1. **补丁自己拼，不猜格式**：从 `git diff` 原文里取“第一个 `@@` 之前的文件头”+ 目标 hunk 的全部行，逐行原样带前缀、末尾补换行。少一个换行、丢一个 `\ No newline at end of file`，`git apply` 就判 `corrupt patch`。
2. **只写索引**：`git apply --cached --whitespace=nowarn -`（补丁从标准输入喂），工作区文件一个字节都不动；失败时把 git 的原文冒到状态栏，不吞错。
3. **hunk 序号就是视图序号**：按钮绑在 hunk 头上，点哪个就传哪个 `HunkIndex`；后端重新跑一次 `git diff` 再按序号取段，不用视图里可能已过期的行缓存。
4. **暂存完立刻重算视图**：成功后重读仓库，再把浮层换成最新的工作区 diff——已进索引的那段会从正文里消失，剩下的段带着新行号继续显示；整份改动都进索引时直接收起浮层。
5. **入口只在合规来源出现**：提交详情、已暂存差异、未跟踪预览都不显示“暂存此段”（`_stageableDiffPath` 为空就不挂命令），避免在只读场景里凭空多出一个写操作。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `StageHunk(root, path, hunkIndex)`：`git diff` → `BuildSingleHunkPatch` 抠“文件头 + 第 N 段” → `RunWithInput("apply","--cached","--whitespace=nowarn","-")`；新增 `RunWithInput`（补丁走标准输入） |
| `ViewModels/DiffRowViewModel.cs` | 构造多一个可选 `stageHunk` 回调；新增 `StageHunkCommand`、`CanStageHunk`（仅 hunk 头且来源允许） |
| `ViewModels/MainWindowViewModel.cs` | 新增 `_stageableDiffPath`（只有工作区 diff 时非空）与 `StageWorkingHunk`：写索引 → 重读仓库 → 重开同一文件的工作区 diff；`ApplyDiffFilter` 按来源决定是否挂命令；`CloseCommitDetail` 清空 |
| `Views/MainWindow.axaml` | diff 行正文列最左侧加 `暂存此段`（`ghost`、16 高、10 号字），`IsVisible="{Binding CanStageHunk}"` |
| `Program` | `--local-repo-selftest` 148 → **157 条**（两段 diff、点第一段后：剩 1 段、工作区仍有第二段、索引里只有第一段、状态栏与暂存计数正确、清理回 `0 处改动`）；`--ui-repo-render-selftest` 50 → **55 条**（按钮真实可见、点击后 `git diff --cached --name-only` 有该文件、出图） |

自检输出（`--local-repo-selftest`，exit=0，157 条全过，节选）：

```text
CHECK hunk-stage-entry-count        actual=2 expected=2 ok=True
CHECK hunk-stage-remaining-hunks    actual=1 expected=1 ok=True
CHECK hunk-stage-worktree-keeps-second actual=true expected=true ok=True
CHECK hunk-stage-worktree-hides-first  actual=false expected=false ok=True
CHECK hunk-stage-index-has-first    actual=true expected=true ok=True
CHECK hunk-stage-index-lacks-second actual=false expected=false ok=True
CHECK hunk-stage-status             actual=true expected=true ok=True
CHECK hunk-stage-staged-text        actual=true expected=true ok=True
CHECK hunk-stage-cleanup            actual=0 处改动 · 1 个未跟踪 expected=0 处改动 · 1 个未跟踪 ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-hunk-stage-entry   actual=true expected=true ok=True
CHECK render-hunk-stage-button  actual=true expected=true ok=True
SHOT docs\evidence\commit-diff-stage-hunk.png
CHECK shot-hunk-stage           actual=true expected=true ok=True
CHECK render-hunk-stage-applied actual=true expected=true ok=True
CHECK render-hunk-stage-status  actual=true expected=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff-stage-hunk.png`（新）：工作区差异浮层，hunk 头左侧“暂存此段”+“折叠”，其后才是 `@@ -1 +1,3 @@`；正文一行删除、三行新增，行号与竖线照旧；文件行 `已修改 a.txt +3 −1`。

这一刀最值得记的不是代码而是两处顺序：`StageWorkingHunk` 里必须先 `LoadLocalRepository` 再 `OpenWorkingDiff`，否则重开时读到的还是旧状态、刚暂存的段又“回来”了；以及状态栏会被 `OpenWorkingDiff` 的“已打开 … 的差异”覆盖，所以要在重开之后再写一次“已暂存 … 第 N 段”。两处都是自检里能看出、代码读一遍看不出的顺序问题。

已知限制：一次只能点一段（无多段勾选/批量暂存）；行级选择（`-U0` 拆行）未做；只支持工作区 diff，已暂存差异里不能反向“取消这一段”；补丁依赖 `git diff` 的默认格式（未加 `--binary`，二进制文件不在此路径）；`git apply` 失败时只在状态栏报错，不影响索引（git 自身是原子的）。

回归：`--local-repo-selftest` 157 条、`--ui-repo-render-selftest` 55 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第十四刀：多段勾选批量暂存）**

逐段点在三段以上就不够用了。这一刀加勾选框，一次把选中的多段一起放进索引：

1. **勾选只在可暂存的 hunk 头上出现**：提交详情、已暂存差异、未跟踪预览里既没有“暂存此段”也没有勾选框，来源判断仍由 `_stageableDiffPath` 一处决定。
2. **按序号从大到小依次应用**：每段都从最新的 `git diff` 重新抠补丁，先应用靠后的段，前面段的序号就不会被打乱；反过来（从小到大）会把后面要用的序号整体顶偏，这是最容易写错的一处。
3. **按钮文案自己说数量**：“暂存选中”在没勾选时禁用，勾一段就变“暂存选中 1 段”、两段变“暂存选中 2 段”，不用去数勾了几个。
4. **选择状态跟着视图重建复位**：暂存成功后浮层按最新工作区 diff 重建，旧的勾选自然丢弃；关闭浮层也清空选中计数。

| 位置 | 改动 |
| --- | --- |
| `ViewModels/DiffRowViewModel.cs` | 改为 `ObservableObject`；新增 `[ObservableProperty] IsSelected`（勾选框双向绑定） |
| `ViewModels/MainWindowViewModel.cs` | 新增 `StageSelectedHunksCommand`（取下界内勾选段 → `OrderByDescending(HunkIndex)` 逐段 `StageHunk` → 重读仓库 → 重开工作区 diff）；`SelectedHunkCount`/`CanStageSelectedHunks`/`StageSelectedLabel`/`HasStageableDiff`；行集合重建后订阅 `PropertyChanged` 并 `RefreshHunkSelection`；关闭浮层复位 |
| `Views/MainWindow.axaml` | 统计行加“暂存选中 N 段”（`ghost`，仅工作区 diff 显示）；hunk 头加勾选框（`IsVisible=CanStageHunk`，tooltip“勾选后可一次暂存多段”） |
| `Program` | `--local-repo-selftest` 157 → **168 条**（三 hunk 勾第一与第三：计数 1→2、文案“暂存选中 2 段”、执行后剩 1 段、索引含首尾段且不含中段、清理回 `0 处改动`）；`--ui-repo-render-selftest` 55 → **61 条**（勾选框存在、未勾时按钮禁用、勾上后计数与文案变化、按钮出现、出图） |

自检输出（`--local-repo-selftest`，exit=0，168 条全过，节选）：

```text
CHECK hunk-multi-count         actual=3 expected=3 ok=True
CHECK hunk-multi-disabled      actual=false expected=false ok=True
CHECK hunk-multi-count-one     actual=1 expected=1 ok=True
CHECK hunk-multi-count-two     actual=2 expected=2 ok=True
CHECK hunk-multi-label         actual=暂存选中 2 段 expected=暂存选中 2 段 ok=True
CHECK hunk-multi-remaining     actual=1 expected=1 ok=True
CHECK hunk-multi-index-first   actual=true expected=true ok=True
CHECK hunk-multi-index-third   actual=true expected=true ok=True
CHECK hunk-multi-index-lacks-middle actual=false expected=false ok=True
CHECK hunk-multi-cleanup       actual=0 处改动 · 1 个未跟踪 expected=0 处改动 · 1 个未跟踪 ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-hunk-select-box      actual=true expected=true ok=True
CHECK render-hunk-select-disabled actual=false expected=false ok=True
CHECK render-hunk-select-count    actual=1 expected=1 ok=True
CHECK render-hunk-select-label    actual=暂存选中 1 段 expected=暂存选中 1 段 ok=True
CHECK render-hunk-select-button   actual=true expected=true ok=True
SHOT docs\evidence\commit-diff-select-hunk.png
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff-select-hunk.png`（新）：统计行四件套“暂存选中 1 段 / 全部折叠 / 全部展开 / 只看改动”同排不挤；hunk 头为“勾选框 → 暂存此段 → 折叠 → `@@ -1 +1,3 @@`”，勾选态清晰。

已知限制：没有“全选/反选”，要一段段勾；勾选不跨文件累计（关掉浮层即丢）；勾了但没点按钮不会提示；行级选择仍未做；批量应用不是事务——第二段失败时第一段已经进索引（`git apply` 单段原子，跨段不原子），状态栏会写明失败原因，可用“取消暂存”整体回退。

回归：`--local-repo-selftest` 168 条、`--ui-repo-render-selftest` 61 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第十五刀：全选/反选 + 已暂存差异逐段撤回）**

勾选有了，就该能一次勾完，也该在两个方向都能用：

1. **同一个勾选面板管两个方向**：工作区 diff 的批量按钮写“暂存选中 N 段”，已暂存差异写“取消暂存选中 N 段”，方向由浮层来源决定（`_stageableDiffPath` / `_unstageableDiffPath`），界面上不出现第二个开关。
2. **撤回是反向补丁**：从 `git diff --cached` 抠该段，`git apply --cached --reverse` 只动索引，工作区文件一个字都不改；这也意味着撤回后文件会从“已暂存”变回“未暂存”，浮层自动换到工作区 diff。
3. **全选是开关不是一次性动作**：全勾上后按钮自己变成“清空选择”，点一下全撤；只有可操作方向的 hunk 头参与计数，文件头与纯上下文行不受影响。
4. **两个方向都是倒序应用**：逐段重取 diff、先处理靠后的段，前面段的行号才不会被顶偏——反向撤回同理，删掉靠前的 hunk 会改变后面 hunk 的索引侧偏移量。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `UnstageHunk`：读 `git diff --cached --unified=3` → `BuildSingleHunkPatch` → `RunWithInput(..., "apply", "--cached", "--reverse", "--whitespace=nowarn", "-")` |
| `ViewModels/DiffRowViewModel.cs` | 构造多接 `unstageHunk`；新增 `UnstageHunkCommand`、`CanUnstageHunk`、`CanSelectHunk`（= 可暂存或可撤回） |
| `ViewModels/MainWindowViewModel.cs` | `_unstageableDiffPath`/`HasUnstageableDiff`；`StageSelectedHunks` 升级为 `ApplySelectedHunks`（按模式暂存或撤回）；`RefreshHunkSelection` 产出方向化文案；`ToggleSelectAllHunksCommand` + `HasSelectableHunks`/`AllHunksSelected`/`SelectAllLabel`；`ReopenWorkingDiffAfterHunkEdit` 收拢“重读 → 找行 → 重开浮层 → 写回状态栏” |
| `Views/MainWindow.axaml` | 统计行新增“全选/清空选择”与方向化批量按钮；hunk 头新增“取消此段”（仅已暂存差异）；勾选框改绑 `CanSelectHunk` |
| `Program` | `--local-repo-selftest` 168 → **185 条**；`--ui-repo-render-selftest` 61 → **72 条** |

自检输出（`--local-repo-selftest`，exit=0，185 条全过，节选）：

```text
CHECK unstage-hunk-count        actual=3 expected=3 ok=True
CHECK unstage-hunk-mode         actual=true expected=true ok=True
CHECK unstage-hunk-label-idle   actual=取消暂存选中 expected=取消暂存选中 ok=True
CHECK unstage-select-all-count  actual=3 expected=3 ok=True
CHECK unstage-select-all-label  actual=取消暂存选中 3 段 expected=取消暂存选中 3 段 ok=True
CHECK unstage-select-all-toggle actual=清空选择 expected=清空选择 ok=True
CHECK unstage-clear-count       actual=0 expected=0 ok=True
CHECK unstage-multi-index-empty actual= expected= ok=True
CHECK unstage-multi-worktree-kept actual=true expected=true ok=True
CHECK unstage-multi-reopen-working actual=true expected=true ok=True
CHECK unstage-one-keeps-middle  actual=true expected=true ok=True
CHECK unstage-one-drops-first   actual=false expected=false ok=True
CHECK unstage-hunk-cleanup      actual=0 处改动 · 1 个未跟踪 expected=0 处改动 · 1 个未跟踪 ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-unstage-entry        actual=true expected=true ok=True
CHECK render-unstage-button       actual=true expected=true ok=True
CHECK render-unstage-box          actual=true expected=true ok=True
CHECK render-unstage-select-all   actual=true expected=true ok=True
CHECK render-unstage-count        actual=1 expected=1 ok=True
CHECK render-unstage-label        actual=取消暂存选中 1 段 expected=取消暂存选中 1 段 ok=True
CHECK render-unstage-toggle-label actual=清空选择 expected=清空选择 ok=True
SHOT docs\evidence\commit-diff-unstage-hunk.png
CHECK render-unstage-applied      actual=false expected=false ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff-unstage-hunk.png`（新）：标题下方为“已暂存改动（索引 vs HEAD）”，hunk 头是“勾选框 → 取消此段 → 折叠 → `@@ -1 +1,3 @@`”，统计行五件套“清空选择 / 取消暂存选中 1 段 / 全部折叠 / 全部展开 / 只看改动”同排未裁切。

已知限制：撤回与暂存都不是事务，多段中途失败时前面的段已生效（状态栏写明失败原因，可再用反方向整文件操作回退）；没有“只撤回未暂存部分”这类行级能力；已暂存差异里折叠态与勾选互不影响但折叠会隐藏勾选框（收起后才能批量勾选）；跨文件仍未累计选择。

回归：`--local-repo-selftest` 185 条、`--ui-repo-render-selftest` 72 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第十六刀：行级选择）**

段还是粗，一处 hunk 里往往夹着“想要的”和“不想要的”两行。这一刀把勾选细化到行：

1. **只认新增行和删除行**：上下文行、文件头、`\ No newline` 标记都不给勾选框，勾了也没意义的行不出现入口。
2. **行号用绝对值找行**：界面上的 diff 是 `-U3`（好读），落盘时重新取 `git diff -U0`（行号最小），按“旧文件行号 / 新文件行号”匹配——两边的绝对行号一致，不必让显示格式迁就写入格式。
3. **只选新增行时，插入点在这一组删除之前**：`-U0` 的 hunk 是“删除在前、新增在后”，若只勾新增行而跳过删除，锚点必须取 hunk 旧起点前一行；取“最后一条被删的行”会把内容插到错位置（本轮自检就是这样先红后绿的）。
4. **一次只应用一份补丁**：行级与段级选择合并展开成行集合，重算 hunk 头后合成一个 `-U0` 补丁，`git apply --cached --unidiff-zero` 一次应用。整补丁原子——不会出现“前一段落盘、后一段失败”，也不再需要上一刀那种“倒序逐段”的规避手法（段级批量随之改为同一路径）。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `GitDiffSelection(bool Removed, int Number)`；`ApplyLines(root, path, selection, reverse)`：取 `-U0` 原文 → `BuildLinePatch` 重算行号 → `apply --cached --unidiff-zero`（撤回加 `--reverse`）；`TryParseHunkRange` 解析缺省计数 |
| `ViewModels/DiffRowViewModel.cs` | 新增 `CanSelectLine`（仅新增/删除行且有操作方向）、`IsLineSelected` |
| `ViewModels/MainWindowViewModel.cs` | `ApplySelectedHunks` 改为汇总 `CollectSelectedLines()`（行勾选 + 段勾选展开）后单次 `ApplyLines`；`RefreshHunkSelection` 行优先显示“N 行”，`ToggleSelectAllHunks` 全选时清空行勾选 |
| `Views/MainWindow.axaml` | diff 行改 `24,34,34,1,Auto` 五列，第 0 列做统一勾选通道：hunk 头绑 `IsSelected`、增删行绑 `IsLineSelected` |
| `Program` | `--local-repo-selftest` 185 → **200 条**；`--ui-repo-render-selftest` 72 → **75 条** |

自检输出（`--local-repo-selftest`，exit=0，200 条全过，节选）：

```text
CHECK line-select-count        actual=2 expected=2 ok=True
CHECK line-select-idle         actual=false expected=false ok=True
CHECK line-select-one          actual=暂存选中 1 行 expected=暂存选中 1 行 ok=True
CHECK line-select-two          actual=暂存选中 2 行 expected=暂存选中 2 行 ok=True
CHECK line-select-index-first  actual=true expected=true ok=True
CHECK line-select-index-second actual=true expected=true ok=True
CHECK line-select-worktree-kept actual= expected= ok=True
CHECK line-unstage-row-staged-only actual=false expected=false ok=True
CHECK line-unstage-count       actual=2 expected=2 ok=True
CHECK line-unstage-label       actual=取消暂存选中 1 行 expected=取消暂存选中 1 行 ok=True
CHECK line-unstage-drops-first-added actual=false expected=false ok=True
CHECK line-unstage-keeps-second-added actual=true expected=true ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-line-box   actual=true expected=true ok=True
CHECK render-line-label actual=暂存选中 1 行 expected=暂存选中 1 行 ok=True
SHOT docs\evidence\commit-diff-select-line.png
CHECK shot-line-select  actual=true expected=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff-select-line.png`（新）：diff 左侧多出一条统一的勾选通道（hunk 头一个、每个新增/删除行一个），删除行勾上后统计行变“暂存选中 1 行”；行号列与竖线位置随之右移，正文不再被挤压。

已知限制：只选新增行而跳过同组删除，会得到“索引里保留旧行 + 多出新行”的中间态（合法但少见，本刀不阻止，界面上也不额外提示）；`\ No newline` 场景只有被选中行自身带标记时才保留标记，跨边界选择未验证；折叠段后其内部行勾选框随行一起隐藏（勾选状态保留）；仍未做“按行跳转/行选中高亮”与拖拽选择。

回归：`--local-repo-selftest` 200 条、`--ui-repo-render-selftest` 75 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第十七刀：未跟踪文件与重命名）**

改动清单里一直有两类行“只能看、不能动”：未跟踪的新文件没有写入口，重命名在解析时被压成“旧文件删除 + 新文件未跟踪”。这一刀把这两类行接进索引：

1. **未跟踪文件可以真的进索引**：`git add -- <path>` 对未跟踪文件本就合法，前几刀把它挡在 `CanStage` 之外只是保守。放开后暂存即变“新增”（`A `），`git restore --staged` 能原样退回“未跟踪”（`??`）。撤销工作区改动仍不开放——未跟踪文件没有索引基线可回滚。
2. **重命名只在索引侧存在**：工作区 `Move-Item` 之后 `git status --porcelain=v1` 给的是 ` D 旧` + `?? 新`（工作区不做重命名检测），只有 `git add -A` / `git mv` 之后才出现 `R  旧 -> 新`。所以重命名行只开放“取消暂存”：暂存与撤销都对不上它要动的那一侧。
3. **路径必须成对传**：`git restore --staged -- <旧> <新>`、`git diff -M -- <旧> <新>` 少给一个就只剩“旧文件被删”的假象。`BuildPathspec` 把“新路径 + 可选旧路径”收成一个路径参数数组，四个方法统一走它。
4. **一行显示两个路径**：`PathText` 在重命名时给 `新（原 旧）`，改动清单与浮层文件清单都改绑它；浮层副行写“重命名（索引里已改名，新旧路径一起显示）”，正文只有 `similarity index` 与 `rename from/to`，不给逐段/逐行入口（没有可比对的行）。
5. **取消暂存后自然裂开**：`R` 行撤回就回到 ` D 旧` + `?? 新` 两条，正好回到第 1 条能接手的状态，不额外做“还原文件名”动作。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | `GitFileStatus` 加 `OriginalPath`/`IsRename`/`PathText`/`Pathspec`；status 解析拆 `old -> new`；新增 `BuildPathspec`；`StagePath`/`UnstagePath`/`DiscardPath`/`ReadWorkingDiff` 加可选 `originalPath`；diff 加 `-M`；`CanStage`/`CanDiscard` 收紧到非重命名、`CanUnstage` 放开；标签“已重命名”改“重命名” |
| `ViewModels/RepositoryFileViewModel.cs` | 加 `PathText`，列表与浮层都绑它 |
| `ViewModels/MainWindowViewModel.cs` | 透传 `item.File.OriginalPath`；单文件撤销带 `DiscardTargetOriginalPath`；`OpenWorkingDiff` 加重命名分支（标题带旧路径、副行口径、逐段/逐行入口置空） |
| `Views/MainWindow.axaml` | 改动清单与浮层文件清单两处 `Path` → `PathText`；状态列 58 → 68 并加省略号，`重命名` 不再压到路径上 |
| `Program` | `--local-repo-selftest` 200 → **218 条**；`--ui-repo-render-selftest` 75 → **85 条** |

自检输出（`--local-repo-selftest`，exit=0，218 条全过，节选）：

```text
CHECK untracked-staged-code        actual=A  expected=A  ok=True
CHECK untracked-staged-meta        actual=已暂存改动（索引 vs HEAD） expected=已暂存改动（索引 vs HEAD） ok=True
CHECK untracked-back-code          actual=?? expected=?? ok=True
CHECK rename-path-text             actual=big-renamed.txt（原 big.txt） expected=big-renamed.txt（原 big.txt） ok=True
CHECK rename-can-stage             actual=false expected=false ok=True
CHECK rename-can-discard           actual=false expected=false ok=True
CHECK rename-no-hunk-entry         actual=false expected=false ok=True
CHECK rename-unstage-deleted       actual=true expected=true ok=True
CHECK rename-unstage-untracked     actual=true expected=true ok=True
CHECK rename-cleanup               actual=0 处改动 · 1 个未跟踪 expected=0 处改动 · 1 个未跟踪 ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-untracked-stage-button actual=true expected=true ok=True
SHOT docs\evidence\repo-untracked-staged.png
CHECK render-untracked-staged       actual=true expected=true ok=True
CHECK render-rename-row             actual=true expected=true ok=True
CHECK render-rename-title           actual=a-renamed.txt（原 a.txt） expected=a-renamed.txt（原 a.txt） ok=True
SHOT docs\evidence\repo-renamed.png
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-untracked-staged.png`（新）：点未跟踪行的“暂存”后该行变“新增 / untracked.txt / 取消暂存”，仓库卡统计变“1 处改动 · 0 个未跟踪”，状态栏“已暂存 untracked.txt”。
- `repo-renamed-list.png`（新）：`git mv` 后改动清单只有一行“重命名 / a-renamed.txt（原 a.txt）/ 取消暂存”，没有暂存与撤销。
- `repo-renamed.png`（新）：重命名浮层标题带原路径、副行“重命名（索引里已改名，新旧路径一起显示）”、文件行 `+0 −0`，正文只有 `similarity index 100%` 与 `rename from/to`，统计行没有“暂存选中 N 段”。

已知限制：重命名只支持“取消暂存”，不支持整文件暂存与撤销（语义上要同时动索引两侧和工作区文件名，本刀不做）；改名同时改内容时正文仍会列出 hunk，但不提供逐段/逐行入口；相似度低于阈值时 git 自己会退化成 `D` + `A` 两条，界面按普通改动处理；状态列固定 68 宽，标签超长省略。

回归：`--local-repo-selftest` 218 条、`--ui-repo-render-selftest` 85 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第十八刀：提交间比较）**

单条提交只能看“它相对父提交改了什么”，想回答“这两次之间差了什么”就得逐条翻。这一刀把任意两条提交接进同一个只读浮层：

1. **方向固定为“旧 → 新”**：提交列表按新→旧排列，勾选顺序与点击顺序都不可靠，所以执行时按列表位置判新旧（位置靠后的是旧提交），标题写成 `对比 <旧> → <新>`，副行写明“两次提交之间的差异（旧 → 新）”。
2. **只认两条**：第三条会把最早勾的那条自动取消，避免“勾了三条到底比哪两条”的歧义；不足两条时按钮禁用，列表本身不足两条时按钮不出现。
3. **走 `git diff A..B`**：与单条提交的 `git show` 分开两条命令，但结果收敛到同一个 `GitCommitDetail`，文件清单、逐文件 `+N −M`、行号、hunk 折叠、只看改动全部复用；`-M` 打开重命名检测，`--name-status` 里 `R100 old new` 解析成“新路径 + 旧路径”，清单直接显示 `新（原 旧）`。
4. **只读、无写入口**：对比浮层不出现逐段暂存、逐行勾选与“撤销改动”，它和提交详情、未跟踪预览一样是纯阅读面。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `ReadComparison(root, older, newer)`（`git diff A..B`）与三个共用解析：`ReadNameStatus`（含重命名/复制双列）、`ReadNumStat`、`ReadDiffText`（统一换行 + 20000 字符截断）；`ReadCommit` 改为复用同一组解析，行为不变 |
| `ViewModels/MainWindowViewModel.cs` | `RepositoryCommitViewModel` 升级为 `ObservableObject` 并加 `IsSelected`；新增 `SelectedCommitCount`/`CanCompareCommits`/`HasCommitSelection`/`CompareCommitsLabel`、`CompareCommitsCommand`、`OnCommitSelectionChanged`（FIFO 挤掉最早一条）、`RefreshCommitSelectionState`；`OpenCommitDetail` 的灌装逻辑抽成 `ApplyCommitDetail`，供 `OpenCommitComparison` 复用 |
| `Views/MainWindow.axaml` | 提交行改 `24,*` 两列：左列勾选框（`IsSelected`），右列原来的打开详情按钮；提交列表下方提示行右侧加“对比选中 2 条”ghost 按钮（`IsVisible=HasCommitSelection`、`IsEnabled=CanCompareCommits`） |
| `Program` | `--local-repo-selftest` 218 → **235 条**；`--ui-repo-render-selftest` 85 → **95 条** |

自检输出（`--local-repo-selftest`，exit=0，235 条全过，节选）：

```text
CHECK compare-label-one        actual=还需勾 1 条 expected=还需勾 1 条 ok=True
CHECK compare-disabled-one     actual=false expected=false ok=True
CHECK compare-label-two        actual=对比选中 2 条 expected=对比选中 2 条 ok=True
CHECK compare-max-two          actual=2 expected=2 ok=True
CHECK compare-drop-first-selected actual=false expected=false ok=True
CHECK compare-title            actual=对比 05933ae → ccaed93 expected=对比 05933ae → ccaed93 ok=True
CHECK compare-meta             actual=两次提交之间的差异（旧 → 新） expected=两次提交之间的差异（旧 → 新） ok=True
CHECK compare-diff             actual=true expected=true ok=True
CHECK compare-status           actual=true expected=true ok=True
RESULT OK failures=0
```

`--ui-repo-render-selftest`（真窗口）：

```text
CHECK render-compare-button   actual=true expected=true ok=True
CHECK render-compare-boxes    actual=2 expected=2 ok=True
CHECK render-compare-label    actual=对比选中 2 条 expected=对比选中 2 条 ok=True
SHOT docs\evidence\repo-commit-select.png
CHECK render-compare-title    actual=true expected=true ok=True
SHOT docs\evidence\commit-compare.png
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-commit-select.png`（新）：提交列表每行左侧多出勾选框，勾上最新两条后底部提示行右侧按钮变“对比选中 2 条”。
- `commit-compare.png`（新）：标题 `对比 7223143 → 191b8dd`、副行“两次提交之间的差异（旧 → 新）”、文件行 `+1 −3`，正文是完整 diff（含折叠按钮、旧/新行号与“只看改动”），没有任何写入口。

已知限制：只支持两条提交，不做多选区间（A...B 的 merge-base 比较）与“时间范围内全部提交”的批量比较；对比结果里不显示提交信息（只显示 hash 范围）；同名文件在两次提交间被删又被建时，`--name-status` 会给 `D` + `A` 两条，按普通改动处理；勾选状态在仓库重新加载后清空。

回归：`--local-repo-selftest` 235 条、`--ui-repo-render-selftest` 95 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第十九刀：按行跳转与当前行）**

diff 一屏几十行，长文件里既看不出“现在停在哪”，也没法从“同事说第 42 行”直接落到那一行。这一刀把“行”做成可指认的对象，仍然只读：

1. **点行即定位**：行容器挂 `Tapped`，点任意可见行就把它设为“当前行”——底色换成强调浅色、旧/新两个行号转强调色并加粗，统计行第二行写 `当前 新第 N 行（旧 M）`；同一时刻只有一行是当前行，被点的新行会先把旧当前行清掉。
2. **按行号跳转**：统计行左侧加“跳到行”输入框 + “定位”按钮（回车等同），优先按新文件行号匹配，找不到再退到旧行号；命中后把输入框回填成落点行号，状态栏写“已定位到第 N 行”。
3. **目标看不见就先把它变可见**：目标行所在 hunk 被折叠 → 自动展开这一段；被“只看改动”过滤掉（上下文行）→ 自动关掉过滤；两者都不成立 → 状态栏“第 N 行不在这段差异里”，不假装成功。非法输入（0、负数、非数字）拦在“行号要填正整数”。
4. **行集合重建后恢位**：当前行只记 `GitDiffLine.Number`（diff 内序号，跨重建稳定），折叠/展开/切“只看改动”导致 `CommitDetailLines` 重建时按序号恢位；关闭浮层清空状态。滚动靠行容器的 `BringIntoView`——`ItemsControl` 没有 `ScrollIntoView`，只能在视觉树里按 `DataContext` 找回容器。

| 位置 | 改动 |
| --- | --- |
| `ViewModels/DiffRowViewModel.cs` | 新增 `CanLocate`（新增/删除/hunk 头可定位）、`IsCurrent`（单选高亮）、`SelectCommand`；构造加可选 `select` 回调，行自己不持有仓库状态 |
| `ViewModels/MainWindowViewModel.cs` | 新增 `CurrentLineText`/`JumpLineInput`/`HasCurrentLine` 与 `_currentLineNumber`；`SelectDiffRow`（清旧行、写文案、回填行号、发 `DiffRowLocated`）、`JumpToLine`、`ClearCurrentLine`、`FindVisibleLine`、`ContainsLine`、`ExpandHunkContaining`、`DescribeLine`；`ApplyDiffFilter` 末尾按序号恢位当前行；`CloseCommitDetail` 清空四项状态 |
| `Views/MainWindow.axaml` | 统计行左列改成两行：摘要 + “跳到行 / 定位 / 当前 新第 N 行 / 取消定位”；diff 行容器加 `Classes.current` 与 `Tapped`；`ScrollViewer` 命名 `CommitDetailScroll` |
| `Views/MainWindow.axaml.cs` | `OnDiffRowTapped`（取行 DataContext 调 `SelectCommand`）、`OnJumpLineKeyDown`（回车定位）、订阅 `DiffRowLocated` 后在视觉树里找容器 `BringIntoView` |
| `Styles/AppStyles.axaml` | `Grid.diffCurrent`（强调浅底，定义在 `diffRemoved` 之后压过红绿底）+ `Grid.diffCurrent > TextBlock`（只打两个行号，正文颜色仍走增删色） |
| `Program` | `--ui-repo-render-selftest` 95 → **108 条**（`--local-repo-selftest` 235 条不变） |

自检输出（`--ui-repo-render-selftest`，exit=0，108 条全过，节选）：

```text
CHECK render-jump-empty          actual=false| expected=false| ok=True
CHECK render-jump-clicked        actual=true expected=true ok=True
CHECK render-jump-clicked-text   actual=true expected=true ok=True
CHECK render-jump-clicked-input  actual=1 expected=1 ok=True
CHECK render-jump-single-current actual=1 expected=1 ok=True
SHOT docs\evidence\commit-diff-jump.png
CHECK render-jump-invalid        actual=行号要填正整数 expected=行号要填正整数 ok=True
CHECK render-jump-missing        actual=true expected=true ok=True
CHECK render-jump-ok             actual=已定位到第 1 行 expected=已定位到第 1 行 ok=True
CHECK render-jump-ok-current     actual=true expected=true ok=True
CHECK render-jump-collapsed-hidden actual=false expected=false ok=True
CHECK render-jump-auto-expand    actual=true expected=true ok=True
CHECK render-jump-cleared        actual=false|0 expected=false|0 ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff-jump.png`（新）：对比浮层统计行第二行是“跳到行 [1] 定位 当前 新第 1 行 取消定位”，被定位的 `+one and more` 行底色转为强调浅色、左侧行号 `1` 变强调色加粗，其余行仍是原增删底色。

已知限制：不强制滚动到屏内的精确位置——只在视觉树里对该行容器 `BringIntoView`，超大 diff 里依赖它自身的最小滚动量；`ShowOnlyDiffChanges` 被跳转自动关掉后不会恢复；当前行不参与任何写操作（行级勾选仍是独立通道）；单击行与其内部的“折叠/暂存此段”按钮共用冒泡，点按钮也会顺带把该行设为当前行（只影响高亮）。

回归：`--local-repo-selftest` 235 条、`--ui-repo-render-selftest` 108 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第二十刀：拖拽批量选行）**

行级勾选原来只能一格一格点，想勾“第 3 到第 11 行”得点九次。这一刀把拖动接进同一套行级勾选，落盘路径完全不变：

1. **只在空白处起手**：按下落在按钮、勾选框上时让原控件照旧吃事件，不启动拖拽；落在行文本区域才记锚点并捕获指针，之后的移动事件都回到这一行。
2. **区间重算，不是累加**：按下时把已勾行的 `Line.Number` 存成基线，移动时“锚点到当前行之间”的可勾选行一律勾上、区间外恢复基线——因此反向拖、拖回去都能正确收缩，不会越拖越多。
3. **靠命中测试找当前行**：指针被捕获后事件源固定在按下那行，拿不到“指针压在哪”，所以按窗口坐标 `InputHitTest` 再向上找带 `DiffRowViewModel` 的控件，得到真实落点行。
4. **与其它交互并存**：按下不标记 `Handled`，单击依旧走 `Tapped` 设当前行；松开、丢捕获、关闭浮层都会清基线。上下文行、hunk 头、文件头不参与，但不会中断区间。

| 位置 | 改动 |
| --- | --- |
| `ViewModels/MainWindowViewModel.cs` | 新增 `_lineDragBaseline` 与 `BeginLineDrag`（记基线）/`ApplyLineDragRange`（区间重算，只对值真变的行赋值并写“拖拽选中 N 行”）/`EndLineDrag`；`CloseCommitDetail` 一并清基线 |
| `Views/MainWindow.axaml` | diff 行容器加 `PointerPressed`/`PointerMoved`/`PointerReleased`/`PointerCaptureLost` |
| `Views/MainWindow.axaml.cs` | `OnDiffRowPointerPressed`（命中行 + 排除按钮/勾选框 + 捕获指针）、`OnDiffRowPointerMoved`（`InputHitTest` 定位后调区间）、`OnDiffRowPointerReleased`/`OnDiffRowPointerCaptureLost` → `EndLineDrag`，配 `FindInteractiveAncestor`/`FindDiffRowAt` |
| `Program` | `--ui-repo-render-selftest` 108 → **117 条**（`--local-repo-selftest` 235 条不变） |

自检输出（`--ui-repo-render-selftest`，exit=0，117 条全过，节选）：

```text
CHECK render-drag-row       actual=true expected=true ok=True
CHECK render-drag-overlay   actual=true expected=true ok=True
CHECK render-drag-selectable actual=true expected=true ok=True
CHECK render-drag-all       actual=4 expected=4 ok=True
CHECK render-drag-label     actual=暂存选中 4 行 expected=暂存选中 4 行 ok=True
SHOT docs\evidence\commit-diff-drag-select.png
CHECK render-drag-reverse   actual=4 expected=4 ok=True
CHECK render-drag-shrink    actual=1 expected=1 ok=True
CHECK render-drag-cleared   actual=0 expected=0 ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff-drag-select.png`（新）：`b.txt` 工作区差异 4 行（`-two`、`+two changed`、`+drag one`、`+drag two`）被一次拖过全部勾上，统计行“暂存选中 4 行”，状态栏“拖拽选中 4 行”，hunk 头与 `\ No newline` 行保持未勾。

已知限制：只认左键与单指针，没有触屏长按与多选叠加键；拖到视口边缘不会自动滚动；只对工作区/已暂存差异生效（提交详情、对比浮层没有可勾选行）；拖拽只改勾选，不落盘，仍要按“暂存选中 N 行”。

回归：`--local-repo-selftest` 235 条、`--ui-repo-render-selftest` 117 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第二十一刀：整行替换成组提示）**

行级勾选放开后有个新坑：`-two` 换成 `+two changed / +drag one / +drag two` 这种“一段删、一段增”的整行替换，只勾删除侧就落盘，索引里会留下“删掉了但没补上”的半截结果，而界面此时看不出异常。这一刀把“只勾了一部分”的替换当场点出来：

1. **按 hunk 内相邻关系分组**：同一 hunk 里“连续删除块 + 紧随其后的连续新增块”算一次替换组；扫描时跨过夹在中间的 `\ No newline at end of file` 这类 Meta 行，否则这种替换永远配不上组（本仓库的 `b.txt` 正好是这种形态）。
2. **只提示“勾了一部分”**：组内勾选数为 0 或等于组内总行数都算正常，只有 0 < 勾选数 < 总数才计一处；统计行第二排显示“N 处替换只勾了一部分”并给出“勾齐成组”。
3. **一键补齐，不改落盘路径**：按钮把每个半勾组的删除侧与新增侧一次勾满，仍走原来的“暂存选中 N 行 → `BuildLinePatch` + `git apply --cached --unidiff-zero`”，不新增第二条写通道。
4. **枚举前先拍快照**：勾选会经 `OnDiffRowPropertyChanged` 回到 `RefreshHunkSelection`，进而重建 `_replaceGroups`；直接在 `foreach (var group in _replaceGroups)` 上遍历会撞上“集合已被修改”（第一版就这么挂了），因此先 `Select(g => g.ToArray()).ToArray()` 再遍历。

| 位置 | 改动 |
| --- | --- |
| `ViewModels/MainWindowViewModel.cs` | 新增 `_replaceGroups`、`UnpairedReplaceCount`/`HasUnpairedReplace`/`UnpairedReplaceText`、`RefreshReplaceGroups()`（在 `RefreshHunkSelection` 末尾调用）、`PairWholeReplace` 命令；`CloseCommitDetail` 清空分组与提示 |
| `Views/MainWindow.axaml` | “跳到行”那一排尾部加提示文本 `UnpairedReplaceText` 与 ghost 按钮 `PairWholeReplaceButton`（“勾齐成组”），都随 `HasUnpairedReplace` 显隐 |
| `Program` | `--ui-repo-render-selftest` 117 → **126 条**（`--local-repo-selftest` 235 条不变） |

自检输出（`--ui-repo-render-selftest`，exit=0，126 条全过，节选）：

```text
CHECK render-pair-hint        actual=true expected=true ok=True
CHECK render-pair-text        actual=1 处替换只勾了一部分 expected=1 处替换只勾了一部分 ok=True
SHOT docs\evidence\commit-diff-pair-hint.png
CHECK shot-pair-hint          actual=true expected=true ok=True
CHECK render-pair-fixed       actual=4 expected=4 ok=True
CHECK render-pair-hint-gone   actual=false expected=false ok=True
CHECK render-pair-status      actual=已按组补齐 1 处替换 expected=已按组补齐 1 处替换 ok=True
CHECK render-pair-hint-added  actual=true expected=true ok=True
CHECK render-pair-fixed-added actual=4 expected=4 ok=True
CHECK render-pair-hint-gone-added actual=false expected=false ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `commit-diff-pair-hint.png`（新）：`b.txt` 工作区差异里只勾了删除行 `-two`（新增侧三行未勾），统计行第二排出现“1 处替换只勾了一部分”与“勾齐成组”，按钮与“跳到行/定位”同排、同为 ghost 样式。

已知限制：分组只认可见行（折叠会重建行集合，勾选本就随之丢失），所以折叠态下不提示；只有“先删后增”的顺序算一组，先增后删或删除块与新增块之间隔着上下文行都不算；提示是整层的汇总计数，不指明具体是哪一处在 hunk 里的位置；“勾齐成组”只补不撤，一次把所有半勾组补齐，没有“只补删除侧 / 只补新增侧”的粒度。

回归：`--local-repo-selftest` 235 条、`--ui-repo-render-selftest` 126 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。
**桌面本地 Git 仓库（第二十二刀：重命名的整文件还原）**

重命名行原本只给“取消暂存”，而 `git restore --staged` 会把一次改名裂成 ` D 旧` + `?? 新` 两行，仓库立刻不干净，用户想的“撤销这次改名”没有落点。这一刀补上“还原旧名”：

1. **只做索引侧重命名（`R`）**：`git status --porcelain=v1` 对工作区侧改名不做 rename 检测（`Move-Item` 之后输出 ` D 旧` + `?? 新`，加 `-c status.renames=true` 也一样），所以 ` R` 这种工作区重命名行根本不存在；本刀只处理 `git mv` 之后的 `R ` 行，工作区侧那对文件不做启发式配对。
2. **一次搬文件 + 一次退索引**：`RestoreRename(root, newPath, originalPath)` 先核验 `status --porcelain -- 旧 新` 里确有 `R` 行、旧路径不存在且新文件存在，再 `File.Move` 把文件搬回旧名（父目录 `CreateDirectory`），然后 `git restore --staged -- 旧 新` 把两条路径在索引里退回 HEAD，最后复核这两条路径在 `status` 里为空。
3. **要么全成、要么不动**：索引退回失败时把文件搬回原位再抛错，不给“文件搬了、索引没退”的半截状态。
4. **确认框复用，但文案分叉**：仍走 `IsDiscardConfirmOpen` 那一层，用 `DiscardTargetIsRename` 区分分支；标题/说明/按钮文案改成 `DiscardConfirmTitle`/`DiscardConfirmHint`/`DiscardConfirmActionLabel` 三个可观察属性动态切换（重命名：`还原旧名？` / “只把文件名改回去并撤掉索引里的改名，文件内容不动；还原后这一行会消失。” / `还原旧名`），撤销改动仍显示原来的“撤销改动？”那套。
5. **文案必须走属性、不能写字段**：第一版直接给 `_discardConfirmTitle` 等字段赋值，绕过了生成的 setter，`PropertyChanged` 不发，界面上一直是旧的“撤销改动？”——截图里当场露馅；改成给生成属性赋值后才联动。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `GitFileStatus.CanRestoreRename`（`IsRename && Code=="R"`）与 `RestoreRename(root, newPath, originalPath)` |
| `ViewModels/RepositoryFileViewModel.cs` | 构造加第 6 个参数 `restoreRename`，新增 `RestoreRenameCommand`、`ShowRestoreRename` |
| `ViewModels/MainWindowViewModel.cs` | 新增 `DiscardTargetIsRename`、`RequestRestoreRename`、`ConfirmDiscard` 分支调用 `RestoreRename`、三个确认框文案属性；`RequestDiscard`/`LoadLocalRepository` 两处复位 |
| `Views/MainWindow.axaml` | 文件行第 3 列加红字 `还原旧名` 按钮（随 `ShowRestoreRename` 显隐）；确认框标题/提示/按钮文案改绑定；状态列 68 → 60、两个行动按钮收窄，路径按钮 tooltip 改绑 `PathText`（原为固定“查看这个文件的差异”） |
| `Program` | `--local-repo-selftest` 235 → **246 条**；`--ui-repo-render-selftest` 126 → **136 条** |

自检输出（节选）：

```text
CHECK rename-restore-visible actual=true expected=true ok=True
CHECK rename-restore-plain-hidden actual=false expected=false ok=True
CHECK rename-restore-old-back actual=true expected=true ok=True
CHECK rename-restore-new-gone actual=false expected=false ok=True
CHECK rename-restore-clean actual=0 处改动 · 1 个未跟踪 expected=0 处改动 · 1 个未跟踪 ok=True
RESULT OK failures=0
```

```text
CHECK render-restore-row actual=true expected=true ok=True
CHECK render-restore-button actual=true expected=true ok=True
CHECK render-restore-confirm-title actual=还原旧名？ expected=还原旧名？ ok=True
CHECK render-restore-confirm-button actual=true expected=true ok=True
CHECK render-restore-row-gone actual=false expected=false ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-rename-restore-list.png`（新）：改动清单里一行“重命名 / a-renamed.txt（原 a.txt）/ 取消暂存 / 还原旧名”，红字入口只在这类索引侧改名行出现。
- `repo-rename-restore-confirm.png`（新）：确认框标题“还原旧名？”、正文写明“把 a-renamed.txt 改回 a.txt，并把索引里的改名一起撤掉（文件内容不动）”、按钮“取消 / 还原旧名”。

已知限制：只认索引侧 `R` 行（工作区侧改名 git 本身识别不了，那里仍是 ` D` + `??` 两行，未做配对）；不做内容合并，旧路径上若已被别的东西占住会直接报错不动；路径列在“取消暂存 + 还原旧名”两个按钮并存时仍可能截断（完整文本走 tooltip）。

回归：`--local-repo-selftest` 246 条、`--ui-repo-render-selftest` 136 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。
**桌面本地 Git 仓库（第二十三刀：从共同祖先起比较）**

已有的“对比选中 2 条”是 `git diff A..B`——两次快照直接比。一旦两条提交分叉（比如另一条分支上的提交刚好还在列表里可达），对方的改动会整片倒灌进来，看不出“这条线自分叉点起改了什么”。这一刀补三点语义：

1. **先取共同祖先，再比**：勾上“从共同祖先起”后走 `git merge-base A B`，把基线换成这个祖先，再算 `祖先..新`；标题改成 `对比 A…B（从共同祖先起）`，浮层副行写明 `从共同祖先起的差异（merge-base → 新）`，状态栏也跟着换成“已按共同祖先对比”。
2. **拿不到祖先就说清楚**：`merge-base` 退出码 1（没有共同祖先）时直接报“这两条提交没有共同祖先，无法按‘从共同祖先起’比较”，不悄悄退回两点比较，避免用户以为看到的是三点结果。
3. **口径只影响下一次点击**：勾选框只改 `ReadComparison(..., fromMergeBase)` 的参数，已经打开的浮层不动；列表底部左侧那行提示跟着勾选在“两次快照直接比（A..B）”和“从共同祖先起（merge-base → 新）”之间切换，用户点按钮前就知道自己要看到什么。
4. **仍是一条只读通道**：三点比较复用同一套 `ReadNameStatus`/`ReadNumStat`/`ReadDiffText` 与同一个浮层渲染，不新增写入口，也不改提交选择规则（仍是最多两条、FIFO）。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | `ReadComparison(..., bool fromMergeBase = false)`；新增 `ResolveMergeBase`（`git merge-base`，无祖先时明确报错）；`ShortHash` 改成实际比较的 `基线..新` |
| `ViewModels/MainWindowViewModel.cs` | 新增 `CompareFromMergeBase`、`CompareModeHint` 与 `OnCompareFromMergeBaseChanged`；`OpenCommitComparison` 按模式切标题/副行/状态栏 |
| `Views/MainWindow.axaml` | 提交列表底部改为 `*,Auto,Auto`：左侧提示改绑 `CompareModeHint`（带两点/三点口径 tooltip）+ 勾选框“从共同祖先起” + 原“对比选中 2 条”按钮 |
| `Program` | `--local-repo-selftest` 246 → **257 条**（建 `side` 分支做分叉，验证两点含 `side.txt`、三点不含且等于 `基线..HEAD` 的 diff）；`--ui-repo-render-selftest` 136 → **141 条** |

自检输出（节选）：

```text
CHECK mergebase-two-meta actual=两次提交之间的差异（旧 → 新） expected=两次提交之间的差异（旧 → 新） ok=True
CHECK mergebase-three-meta actual=从共同祖先起的差异（merge-base → 新） expected=从共同祖先起的差异（merge-base → 新） ok=True
CHECK mergebase-two-has-side actual=true expected=true ok=True
CHECK mergebase-three-no-side actual=false expected=false ok=True
CHECK mergebase-three-count actual=1 expected=1 ok=True
CHECK mergebase-three-same-as-two-dot-on-branch actual=true expected=true ok=True
CHECK mergebase-differs actual=different expected=different ok=True
RESULT OK failures=0
```

```text
CHECK render-mergebase-box actual=true expected=true ok=True
CHECK render-mergebase-hint actual=从共同祖先起（merge-base → 新） expected=从共同祖先起（merge-base → 新） ok=True
CHECK render-mergebase-title actual=true expected=true ok=True
CHECK render-mergebase-meta actual=从共同祖先起的差异（merge-base → 新） expected=从共同祖先起的差异（merge-base → 新） ok=True
CHECK shot-compare-mergebase actual=true expected=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-commit-select.png`（更新）：提交列表底部现在是“两次快照直接比（A..B）｜从共同祖先起｜对比选中 2 条”，勾选框与按钮同排。
- `commit-compare-merge-base.png`（新）：浮层标题 `对比 7e770a5…8662c79（从共同祖先起）`、副行“从共同祖先起的差异（merge-base → 新）”，状态栏“已按共同祖先对比 …”。

已知限制：只按“较旧 → 较新”的方向取祖先，不支持反向或指定基线；一条提交的祖先就是它自己时与两点结果相同（渲染自检里的线性仓库即如此，语义正确但看不出差别）；分叉两侧都有改动时，只显示新侧自分叉点的差异，不含另一侧的改动；没有把 `git log A..B` 的提交清单列出来，只给 diff。

回归：`--local-repo-selftest` 257 条、`--ui-repo-render-selftest` 141 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。
**桌面本地 Git 仓库（第二十四刀：本地分支切换）**

前面十几刀都在一条线上做读写，仓库卡上的分支名一直只是只读文本——切分支得回命令行。这一刀把“换一条线”搬进界面，并把边界定死在工作区干净这一条上：

1. **只列本地分支**：`git branch --format=%(refname:short)` 只给本地分支，远程分支不混进来，避免把 `origin/x` 这种名字当成可直接切的目标；分支多于一条、且不在游离 HEAD 时下拉才出现。
2. **脏工作区一律拒绝**：切换前先跑 `status --porcelain=v1 --untracked-files=no`，有任何未暂存/已暂存改动就报“工作区还有未提交的改动，先提交或撤销再切分支”。git 本身会把未提交改动原样带到新分支上，用户看不出自己换了线，这条边界不能靠 git 的默认行为。
3. **失败就把下拉退回去**：切换失败（分支不存在、未跟踪文件挡路、git 报错）时状态栏给原文，`SelectedBranch` 直接回退成当前分支名，界面不会停在“看起来切了其实没切”的状态；成功则立刻重读仓库，提交列表、改动清单、分支名一起换。
4. **不新增第二条写通道**：走 `git switch`，不碰索引与工作区内容；未跟踪文件不参与拦截（git 自己会在会被覆盖时拒绝），也不做“自动 stash 再切”的隐式动作。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `ReadBranches`（只读本地分支名，排序后返回）与 `SwitchBranch`（分支存在性 + 干净工作区两道校验，`git switch`，失败抛 git 原文） |
| `ViewModels/MainWindowViewModel.cs` | 新增 `RepositoryBranches`、`SelectedBranch`、`HasBranchChoices`、`_suppressBranchChange`；`LoadLocalRepository` 读分支并回填选中项；`OnSelectedBranchChanged` 执行切换/回退 |
| `Views/MainWindow.axaml` | 仓库卡分支行改为 `*,Auto,Auto`：分支名 + 本地分支下拉（`IsVisible=HasBranchChoices`，tooltip 说明“工作区有未提交改动时不允许切换”）+ 状态文本 |
| `Program` | `--local-repo-selftest` 257 → **266 条**；`--ui-repo-render-selftest` 141 → **147 条** |

自检输出（`--local-repo-selftest`，节选）：

```text
CHECK branch-choices actual=true expected=true ok=True
CHECK branch-list actual=alt,work expected=alt,work ok=True
CHECK branch-selected actual=work expected=work ok=True
CHECK branch-dirty-refused actual=true expected=true ok=True
CHECK branch-dirty-reverted actual=work expected=work ok=True
CHECK branch-dirty-still actual=work expected=work ok=True
CHECK branch-switched actual=alt expected=alt ok=True
CHECK branch-status actual=已切到分支 alt expected=已切到分支 alt ok=True
CHECK branch-switched-back actual=work expected=work ok=True
RESULT OK failures=0
```

```text
CHECK render-branch-box actual=true expected=true ok=True
CHECK render-branch-choices actual=true expected=true ok=True
CHECK render-branch-switched actual=alt expected=alt ok=True
CHECK render-branch-selected actual=alt expected=alt ok=True
CHECK render-branch-back actual=work expected=work ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-branch-switch.png`（新）：仓库卡分支行“alt｜[alt ▾]｜0 处改动 · 1 个未跟踪”，提交列表只剩 3 条（alt 停在 `HEAD~1`），状态栏“已切到分支 alt”。

已知限制：只做本地分支切换，没有新建/删除/重命名分支，也没有检出远程分支（不做 `track`）；不支持游离 HEAD 的目标（下拉直接隐藏）；脏工作区不做“暂存后切、切回再恢复”的隐式处理；切换不触发服务端任何调用。

回归：`--local-repo-selftest` 266 条、`--ui-repo-render-selftest` 147 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第二十五刀：远端清单与只读连接测试）**

仓库卡上的远端一直是空白：改动能暂存能提交，但“这条本地线对应哪个远端、凭据通不通”全靠命令行。这一刀只做**探测**，不推送、不抓取、不写配置：

1. **清单只读**：`git remote -v` 解析出远端名与拉取/推送地址；推拉地址不同时单独显示推送行；清单为空时给一句“用 `git remote add origin <url>` 添加”，不弹“新建远端”表单（写 `.git/config` 属另一类操作，尚未定确认流程）。
2. **测试连接只读**：点“测试连接”跑 `git ls-remote --heads <name>`，只列分支引用，不改本地引用、不碰工作区；成功回报“连接正常，可见 N 个分支”。
3. **不弹凭据框**：子进程强制 `GIT_TERMINAL_PROMPT=0` 与 `GCM_INTERACTIVE=never`，凭据缺失时立刻失败而不是挂着等输入——桌面进程一旦卡在 stdin 上，界面就成假死；凭据交给系统凭据助手（GCM / libsecret / osxkeychain），应用不存令牌。
4. **失败分四类**，同一句“操作失败”没法指导用户：`Permission denied` / `Authentication failed` / `could not read Username` → 认证失败；`host key verification failed` / `REMOTE HOST IDENTIFICATION HAS CHANGED` → 主机指纹未确认（先去命令行 `ssh -T`）；`Could not resolve host` / `Failed to connect` / `timed out` / `unable to access` → 网络不通；`repository not found` / `does not appear to be a git repository` / `not found` → 仓库不存在或当前账号无权限。
5. **地址脱敏**：URL 里的 `user:token@` 整段换成 `***@`，界面、状态栏、错误原文都过一遍；令牌拼进远端 URL 是明确红线，探测失败时 git 会把整条 URL 回显出来，不脱敏就直接漏在界面上。
6. **不卡界面**：探测放线程池，`IsProbing` 期间按钮禁用并显示“测试中…”，超时 20 秒即杀进程树并回报超时。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `GitRemoteInfo`、`GitRemoteProbe`、`ReadRemotes`、`TestRemote`、`RedactUrl`、`ClassifyRemoteError`、`RunNetwork`（禁终端交互 + 20 秒超时） |
| `ViewModels/RemoteViewModel.cs`（新） | 一条远端：脱敏地址、推送地址行、`ProbeText`/`IsProbing`/`TestLabel`、`TestCommand` |
| `ViewModels/MainWindowViewModel.cs` | 新增 `RepositoryRemotes`、`HasRemotes`、`RepositoryRemotesText`；`LoadLocalRepository` 读远端；`ProbeRemoteAsync`（线程池）/ `ProbeRemoteNow`（自检）/ `ApplyRemoteProbe` |
| `Views/MainWindow.axaml` | 仓库根下方加远端区：标题行 + 每行“名字 / 脱敏地址 / 测试连接”，结果行只在该条探测后出现 |
| `Program` | `--local-repo-selftest` 266 → **281 条**；`--ui-repo-render-selftest` 147 → **153 条** |

自检输出（`--local-repo-selftest`，节选）：

```text
CHECK remote-count actual=2 expected=2 ok=True
CHECK remote-names actual=backup,origin expected=backup,origin ok=True
CHECK remote-url actual=C:\Users\Administrator\AppData\Local\Temp\gitdesk-remote-27736c47967c4348a6acba04e6be63eb expected=... ok=True
CHECK remote-redacted actual=redacted expected=redacted ok=True
CHECK remote-redacted-shape actual=https://***@example.invalid/x.git expected=https://***@example.invalid/x.git ok=True
CHECK remote-probe-ok actual=true expected=true ok=True
CHECK remote-probe-message actual=连接正常，可见 1 个分支 expected=连接正常，可见 1 个分支 ok=True
CHECK remote-probe-status actual=远端 origin：连接正常，可见 1 个分支 expected=... ok=True
CHECK remote-probe-fail actual=false expected=false ok=True
CHECK remote-probe-fail-class actual=true expected=true ok=True
CHECK remote-none actual=false expected=false ok=True
RESULT OK failures=0
```

```text
CHECK render-remote-visible actual=true expected=true ok=True
CHECK render-remote-count actual=1 expected=1 ok=True
CHECK render-remote-button actual=true expected=true ok=True
CHECK render-remote-probe actual=true expected=true ok=True
CHECK render-remote-probe-text actual=连接正常，可见 1 个分支 expected=... ok=True
CHECK shot-remotes actual=true expected=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-remotes.png`（新）：仓库卡“远端 1 个 · 测试连接只读，不改仓库”，一行 `origin` + 本地 bare 路径 + “测试连接”，下行“连接正常，可见 1 个分支”，状态栏同步。

已知限制：只读探测，没有 fetch/push，也没有 `remote add/remove/set-url`（写 `.git/config` 未定确认流程）；`--heads` 只看分支，远端无分支的空仓库回报“可见 0 个分支”；认证失败只给分类与 git 原文，不代用户取凭据、不弹登录框；`ls-remote` 会走真实网络，离线/代理环境下等 20 秒超时；服务端不参与，不存远端凭据。

回归：`--local-repo-selftest` 281 条、`--ui-repo-render-selftest` 153 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第二十六刀：抓取远端，只动远端跟踪分支）**

连接测通了，下一步是让本地看见远端。这一刀只做 `fetch`：

1. **只动 `refs/remotes/*`**：`git fetch <remote>` 按 `remote.<name>.fetch` 的 refspec 更新远端跟踪分支，不碰本地分支、索引、工作区——工作区脏着也能抓，抓完 `status` 不变。
2. **不 prune、不合并**：删远端引用（`--prune`）和合并（`merge`/`pull`）都是另一类破坏性动作，这一刀不掺；抓完只告诉用户“更新了几个远端分支”。
3. **成功怎么数**：`git fetch` 把进度与引用变化写在 stderr（`   abc..def main -> origin/main`），只数带 `->` 的行；为 0 就说“远端没有新内容”，不说“成功”。
4. **失败复用四类分类**：与“测试连接”共用 `ClassifyRemoteError`，前缀改“抓取失败：”，认证/指纹/网络/仓库不存在各有各的话。
5. **超时放宽到 60 秒**：真实远端包比 `ls-remote` 大，仍禁 `GIT_TERMINAL_PROMPT`，到点杀进程树。
6. **界面同一条通道**：每行加“抓取”按钮，`IsBusy`（探测或抓取中）时两个按钮一起禁用并显示“抓取中…”，结果行与状态栏同步。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `GitFetchResult`、`FetchRemote`；`RunNetwork` 加超时参数（探测 20s、抓取 60s） |
| `ViewModels/RemoteViewModel.cs` | 新增 `FetchCommand`、`FetchText`/`HasFetchText`、`IsFetching`/`FetchLabel`、`IsBusy` |
| `ViewModels/MainWindowViewModel.cs` | 新增 `FetchRemote` / `FetchRemoteAsync`（线程池）/ `FetchRemoteNow`（自检）/ `ApplyRemoteFetch` |
| `Views/MainWindow.axaml` | 远端行右侧改两个 ghost 按钮（测试连接 / 抓取），结果区多一行抓取结果 |
| `Program` | `--local-repo-selftest` 281 → **294 条**；`--ui-repo-render-selftest` 153 → **158 条** |

自检输出（`--local-repo-selftest`，节选）：

```text
CHECK remote-fetch-first actual=true expected=true ok=True
CHECK remote-fetch-first-count actual=1 expected=1 ok=True
CHECK remote-fetch-first-text actual=已抓取，更新 1 个远端分支（本地分支与工作区未动） expected=... ok=True
CHECK remote-fetch-tracked actual=true expected=true ok=True
CHECK remote-fetch-clean-tree actual= expected= ok=True
CHECK remote-fetch-branch-kept actual=work expected=work ok=True
CHECK remote-fetch-again-count actual=0 expected=0 ok=True
CHECK remote-fetch-again-text actual=已抓取，远端没有新内容（本地分支与工作区未动） expected=... ok=True
CHECK remote-fetch-fail actual=false expected=false ok=True
CHECK remote-fetch-fail-class actual=true expected=true ok=True
RESULT OK failures=0
```

```text
CHECK render-remote-fetch-button actual=true expected=true ok=True
CHECK render-remote-fetch actual=true expected=true ok=True
CHECK render-remote-fetch-text actual=已抓取，更新 1 个远端分支（本地分支与工作区未动） expected=... ok=True
CHECK shot-fetch actual=true expected=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-fetch.png`（新）：远端行“origin｜本地 bare 路径｜测试连接 / 抓取”，下行“连接正常，可见 1 个分支”“已抓取，更新 1 个远端分支（本地分支与工作区未动）”，状态栏同步；改动清单仍是 1 个未跟踪（工作区未动）。
- `repo-remotes.png`（更新）：同一面板加了“抓取”按钮。

已知限制：没有 `--prune`（远端删掉的分支本地仍留着）、没有 `--all`/多远端批量、没有 `pull`（fetch + merge）与“领先/落后 N 个提交”的计数——后者要和 push 一起定；抓取成功不自动刷新提交列表（本地 HEAD 没变，刷新没有意义）。

回归：`--local-repo-selftest` 294 条、`--ui-repo-render-selftest` 158 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第二十七刀：推送，先拦后退）**

抓取解决的只是“看见”，这一刀才把提交送出去。推送会改动远端、影响别人，所以先把拒绝条件摆前面：

1. **没有上游不推**：`rev-parse --abbrev-ref @{u}` 拿不到上游就禁用按钮，提示 `git push -u <remote> <branch>`；界面里不做“新建远端分支”表单。
2. **落后不推**：`rev-list --left-right --count @{u}...HEAD` 左边算落后、右边算领先；落后 > 0 直接拒绝并提示先抓取合并——而不是让 git 抛一个 non-fast-forward 让用户自己猜。
3. **不 force、不带 `+`**：这一刀只有一条 `git push`，没有 `--force`/`--force-with-lease` 入口，远端拒绝就停在原地。
4. **先确认再发**：点“推送”弹浮层写清目标上游与提交数（“将把 1 个提交推上去……不会 force，失败即停”），确认后才走进程；取消即什么都不做。
5. **失败按类翻译**：`non-fast-forward`/`fetch first`/`rejected` → “远端有更新的提交（非快进被拒）”；`protected branch`/`pre-receive hook declined` → 策略拒绝；认证/权限 → 检查 key 与令牌作用域；其余复用四类分类。超时 120 秒。
6. **推完重读**：成功后 `LoadLocalRepository()`，领先数归零、按钮自动禁用；未提交改动不进推送，浮层里写明。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `GitPushStatus`（`HasUpstream`/`CanPush`）、`GitPushResult`、`ReadPushStatus`（`@{u}` + `rev-list --left-right --count`）、`Push`（无上游/落后/ahead=0 三道判断，`git push` 120s）、`ClassifyPushError` |
| `ViewModels/MainWindowViewModel.cs` | 新增 `_pushStatus`、`PushStatusText`、`PushHintText`、`CanPush`、`IsPushing`、`IsPushConfirmOpen`、`PushConfirmTitle/Hint`、`PushLabel`；`RequestPush`/`CancelPush`/`ConfirmPush`、`PushRepositoryAsync`、`PushNow`、`DescribePushHint` |
| `Views/MainWindow.axaml` | 远端区底部加推送行（上游 + 领先/落后 + 提示 + 推送按钮），新增推送确认浮层（标题/说明/两条边界/取消·推送） |
| `Program` | `--local-repo-selftest` 294 → **319 条**；`--ui-repo-render-selftest` 158 → **168 条** |

自检输出（`--local-repo-selftest`，节选）：

```text
CHECK push-no-upstream actual=当前分支没有上游分支 expected=... ok=True
CHECK push-upstream-text actual=origin/work · 领先 0 · 落后 0 expected=... ok=True
CHECK push-ahead-text actual=origin/work · 领先 1 · 落后 0 expected=... ok=True
CHECK push-confirm-title actual=推送到 origin/work？ expected=... ok=True
CHECK push-ok actual=true expected=true ok=True
CHECK push-count actual=1 expected=1 ok=True
CHECK push-remote-has actual=push one expected=push one ok=True
CHECK push-rejected-class actual=true expected=true ok=True
CHECK push-behind-text actual=origin/work · 领先 1 · 落后 1 expected=... ok=True
CHECK push-behind-message actual=推送失败：远端有 1 个本地没有的提交，先抓取并合并，再推送。 ok=True
RESULT OK failures=0
```

```text
CHECK render-push-text actual=origin/work · 领先 1 · 落后 0 expected=... ok=True
CHECK render-push-button actual=true expected=true ok=True
CHECK render-push-confirm actual=true expected=true ok=True
CHECK render-push-ok actual=true expected=true ok=True
CHECK render-push-ahead-zero actual=origin/work · 领先 0 · 落后 0 expected=... ok=True
CHECK shot-push-confirm actual=true expected=true ok=True
CHECK shot-pushed actual=true expected=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-push-confirm.png`（新）：确认浮层“推送到 origin/work？”，“将把 1 个提交推上去。推送会改动远端，本工具不会 force，失败即停。”，按钮“取消 / 推送”，背后推送行是“领先 1 · 落后 0｜将推送 1 个提交 · 不 force”。
- `repo-pushed.png`（新）：推完推送行变“领先 0 · 落后 0｜没有待推送的提交”、按钮置灰，状态栏“已推送 1 个提交到 origin/work”，提交列表顶部是 `render push`。

已知限制：只推当前分支到它的上游，不选远端/不改上游、不做 `--force-with-lease`、不推 tag；没有 `pull`/`--rebase`（落后只能命令行合并）；推送成功后不自动 fetch 校验远端状态；服务端仍不参与、不存凭据。

回归：`--local-repo-selftest` 319 条、`--ui-repo-render-selftest` 168 条均 `RESULT OK`；桌面工程 0 错误；服务端与数据库未变。

**桌面本地 Git 仓库（第二十八刀：拉取，冲突就回到拉取前）**

上一刀把“落后”判成死路，这一刀给它出口：`fetch` + `merge`，**从不 rebase**。

1. **落后才可点**：`CanPull` = 有上游 + 落后 > 0；领先/落后计数复用 `ReadPushStatus`，拉完自动重读、落后归零。
2. **工作区必须干净**：`status --porcelain --untracked-files=no` 非空直接拒绝；merge 会在脏树上留下半截修改，这个边界不能交给 git 临场判断。
3. **冲突先列再退**：merge 失败且 `MERGE_HEAD` 存在时，先读 `diff --name-only --diff-filter=U` 拿到冲突文件清单，再 `merge --abort`；消息写“拉取产生冲突：1 个文件（b.txt），已回退合并（仓库回到拉取前）；冲突需在命令行解决”。**宁可全不动，也不留半个合并态** —— 还没有冲突解决界面，留着只会让下一次操作更难解释。
4. **两种成功分开说**：拉之前领先 = 0 → “已拉取 N 个提交（快进）”；领先 > 0 → “已拉取 N 个提交（已生成合并提交）”，别把 merge commit 说成快进。
5. **确认框再发**：浮层写清“远端有 N 个提交将合入 work；工作区必须干净；冲突自动回退”，并注明不 rebase、不 force。
6. **fetch 失败不往下走**：先单独 `fetch`，失败按四类分类回报，不尝试 merge 一个没更新的上游。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | 新增 `GitPullResult`、`Pull`（干净校验 → `fetch` → `merge --no-edit` → 冲突读清单并 `merge --abort`） |
| `ViewModels/MainWindowViewModel.cs` | 新增 `CanPull`、`IsPulling`、`IsPullConfirmOpen`、`PullConfirmTitle/Hint`、`PullLabel`；`RequestPull`/`CancelPull`/`ConfirmPull`、`PullRepositoryAsync`、`PullNow`、`ApplyPullResult` |
| `Views/MainWindow.axaml` | 推送行改 `*,Auto,Auto`：拉取 + 推送两个按钮；新增拉取确认浮层（标题/说明/边界/取消·拉取） |
| `Program` | `--local-repo-selftest` 319 → **342 条**；`--ui-repo-render-selftest` 168 → **178 条** |

自检输出（`--local-repo-selftest`，节选）：

```text
CHECK pull-enabled-on-behind actual=true expected=true ok=True
CHECK pull-dirty-message actual=拉取失败：工作区还有未提交的改动，先提交或撤销再拉取。 ok=True
CHECK pull-confirm-title actual=从 origin/work 拉取？ expected=从 origin/work 拉取？ ok=True
CHECK pull-conflict-message actual=拉取产生冲突：1 个文件（b.txt），已回退合并（仓库回到拉取前）；冲突需在命令行解决。 ok=True
CHECK pull-conflict-aborted actual= expected= ok=True
CHECK pull-conflict-clean actual= expected= ok=True
CHECK pull-ff-message actual=已拉取 1 个提交（快进） ok=True
CHECK pull-ff-ahead-zero actual=origin/work · 领先 0 · 落后 0 ok=True
CHECK pull-merge-message actual=已拉取 1 个提交（已生成合并提交） ok=True
CHECK pull-merge-parents actual=3 expected=3 ok=True
CHECK pull-merge-ahead actual=origin/work · 领先 2 · 落后 0 ok=True
RESULT OK failures=0
```

```text
CHECK render-pull-behind actual=origin/work · 领先 0 · 落后 1 expected=... ok=True
CHECK render-pull-button actual=true expected=true ok=True
CHECK render-pull-confirm actual=true expected=true ok=True
CHECK render-pull-message actual=已拉取 1 个提交（快进） ok=True
CHECK render-pull-behind-zero actual=origin/work · 领先 0 · 落后 0 ok=True
CHECK shot-pull-confirm actual=true expected=true ok=True
CHECK shot-pulled actual=true expected=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-pull-confirm.png`（新）：浮层“从 origin/work 拉取？”，“远端有 1 个本地没有的提交，将合入 work。工作区必须干净；出现冲突会自动回退。”，背后推送行“领先 0 · 落后 1｜落后 1 个，先抓取并合并”。
- `repo-pulled.png`（新）：拉完“领先 0 · 落后 0｜没有待推送的提交”，提交列表顶部是 `remote ff`（来自另一克隆），状态栏“已拉取 1 个提交（快进）”。

已知限制：只拉当前分支的上游，不 `--rebase`、不选远端、不自动 stash；冲突只做“列清单 + 回退”，没有冲突解决界面（要解决回命令行）；拉取成功不自动推送合并结果；服务端仍不参与。
**桌面本地 Git 仓库（第二十九刀：多行提交信息与改写最后一条提交）**

提交区从“一行字 + 一个按钮”变成“标题 + 正文 + 一个改写入口”。改写（`--amend`）是这一刀最危险的动作，边界先立在服务层：

1. **多行信息**：换行统一成 LF、去掉尾部空行；**第一行是标题**，必填且不超过 200 字；整段不超过 2000 字、40 行。输入框下方的实时提示给出“标题 N 字 · 正文 M 行 · 共 K 字”，标题为空时直接说“第一行为空，提交会被拒绝”，不让人点下去才知道。
2. **Enter 换行，Ctrl+Enter 提交**：多行输入里回车就是回车，提交只认 Ctrl+Enter 或按钮。
3. **改写两种语义分开说**：输入框空着 → `--amend --no-edit`，**原提交信息不变**，只把已暂存内容并进去；输入框有内容 → `--amend -m`，**替换标题与正文**。按钮文案跟着变：「并入最后一次提交」/「改写最后一条提交」，不让人猜。
4. **已推送的最后一条直接拒绝**：`ReadAmendBlock` 先找 HEAD，再读 `@{u}`；`rev-list --count @{u}..HEAD == 0` 说明 HEAD 就是远端那条 → “最后一条提交已经在 origin/work 上，改写它会让远端和本地分叉；本工具不改写已推送的历史。” 点按钮只落在状态栏，**确认框都不弹**，也不留 force 后门。
5. **空仓库不假装能改**：没有 HEAD 时提示“仓库还没有提交，没有可以改写的对象。”
6. **确认框**写清三件事：改写哪一条（短哈希 + 原标题）、提交数量不变、已推送的会被拒绝；按钮「取消 / 改写」。

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | `CommitStaged(..., bool amend = false)`；新增 `ReadAmendBlock`、`NormalizeCommitMessage`、`ValidateCommitMessage`、`EnsureAmendable` |
| `ViewModels/MainWindowViewModel.cs` | 新增 `HasCommitMessageStat`/`CommitMessageStatText`/`CanAmend`/`IsAmendConfirmOpen`/`AmendConfirmTitle`/`AmendConfirmHint`/`AmendLabel`/`IsCommitting`；`OnCommitMessageChanged`、`RequestAmend`/`CancelAmend`/`ConfirmAmend`、`AmendLastCommit` |
| `Views/MainWindow.axaml` | 提交信息框改多行（`AcceptsReturn`、64 高）；统计行 `*,Auto,Auto`：标题/正文摘要 + 「并入/改写」ghost + 提交；新增改写确认浮层（470 宽） |
| `Views/MainWindow.axaml.cs` | `OnCommitMessageKeyDown`：Enter 换行、Ctrl+Enter 提交 |
| `Program` | `--local-repo-selftest` 342 → **375 条**；`--ui-repo-render-selftest` 178 → **193 条** |

自检输出（`--local-repo-selftest`，节选）：

```text
CHECK amend-multiline-subject actual=amend subject ok=True
CHECK amend-multiline-body actual=body one\nbody two ok=True
CHECK amend-multiline-count actual=4 expected=4 ok=True
CHECK amend-nothing-refused actual=没有已暂存的文件，先点“暂存”再提交。 ok=True
CHECK amend-keep-subject actual=amend subject ok=True
CHECK amend-keep-count actual=4 expected=4 ok=True
CHECK amend-keep-clean actual= ok=True
CHECK amend-replace-subject actual=amend replaced ok=True
CHECK amend-replace-body actual=new body ok=True
CHECK amend-subject-too-long actual=true ok=True
CHECK amend-empty-subject actual=第一行是提交标题，不能为空。 ok=True
CHECK amend-too-many-lines actual=true ok=True
CHECK amend-stat-text actual=true ok=True
CHECK amend-label-typed actual=改写最后一条提交 ok=True
CHECK amend-confirm-hint actual=true ok=True
CHECK amend-vm-status actual=true ok=True
CHECK amend-blocked-has-upstream actual=true ok=True
CHECK amend-blocked-refused actual=true ok=True
CHECK amend-blocked-no-dialog actual=false ok=True
CHECK amend-no-head actual=仓库还没有提交，没有可以改写的对象。 ok=True
RESULT OK failures=0
```

```text
CHECK render-amend-ahead actual=origin/work · 领先 1 · 落后 0 ok=True
CHECK render-amend-commit-button actual=true ok=True
CHECK render-amend-multiline actual=true ok=True
CHECK render-amend-stat-text actual=true ok=True
CHECK render-amend-confirm actual=true ok=True
CHECK render-amend-subject actual=amend subject ok=True
CHECK render-amend-count actual=5 expected=5 ok=True
CHECK render-amend-list actual=amend subject ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-amend-confirm.png`（新）：浮层“改写最后一条提交？”，“将用输入框里的信息替换 f97fecf local amend commit 的提交信息，并把已暂存内容一并写进这条提交。这会改写本地历史（提交数量不变）。”；背后输入框显示“amend subject / body line”，统计行“标题 13 字 · 正文 1 行 · 共 24 字”，右侧「改写最后一条提交」+「提交」。
- `repo-amended.png`（新）：改写后 HEAD `5ea9401 amend subject`，提交列表第一条换标题、条数不变，推送行“领先 1 · 落后 0｜将推送 1 个提交 · 不 force”，状态栏“已改写提交 f97fecf → 5ea9401（信息已替换，数量不变）”。

踩坑（本刀真实发生）：第一版把两个按钮塞进 `Grid.Column="1"` 的 `StackPanel`，渲染里**提交按钮整块消失**（像素采样确认右列只有 ghost）；改成与推送行同款的 `*,Auto,Auto` 单行后正常。教训：这个工程里横向排按钮一律用 `*,Auto,Auto` 的三列 Grid，不要用 `*` 列 + 竖排 StackPanel 混排。

已知限制：改写只认最后一条（不支持改中间某条或批量重写历史）；不提供 `--amend` + 新文件路径、不自动把未暂存内容推进去（必须显式暂存）；已推送的提交没有任何绕过入口，远端改写仍不在工具范围内。
**桌面本地 Git 仓库（第三十刀：冲突解决入口）**

上一刀的拉取只能“冲突即回退”。这一刀给它第二条路：**勾选保留现场后，停在冲突里，在应用内解决**。

1. **默认仍然安全**：拉取确认框里多一个复选框“冲突时保留合并现场”。不勾就是上一刀的行为（列文件 → `merge --abort`）；勾了才停在 `MERGE_HEAD` 里。默认不勾，破坏性最小。
2. **冲突面板只在有 MERGE_HEAD 时出现**：标题“合并进行中 · N 个冲突文件”，副行“被合入 <短哈希> · 解决完后点「完成合并」”；每行是路径 + 状态人话（UU 双方都改、AA 双方都新增、DU 本地删/远端改…）+「查看 / 用我的 / 用对方的」。
3. **冲突文件不许走直线**：`GitFileStatus.IsConflicted` 让冲突行的 `CanStage/CanUnstage/CanDiscard` 全为 false，界面上没有暂存与撤销按钮；「全部暂存」「全部撤销」在冲突期间直接拒绝（“还有 N 个冲突文件没解决，先在冲突面板里逐个处理”）。否则一次批量暂存就会把带 `<<<<<<<` 标记的内容标成已解决。
4. **三方预览只读**：`git show :2:` / `:1:` / `:3:` 取 HEAD / 共同祖先 / 待合入三列，超过 20000 字截断并明说“解决仍按整份文件处理”。**不做自动合并猜测**，也不假装能编辑。
5. **整份替换才算解决**：`checkout --ours/--theirs -- <path>` 覆盖工作区，再 `add` 标记已解决，最后复核 `--diff-filter=U` 为空；任一步失败抛出原文。解决后按钮立刻变成可用的「完成合并」。
6. **完成合并 / 放弃合并**：`commit --no-edit` 生成合并提交（信息沿用 git 预置的 Merge 信息），冲突没清零就拒；`merge --abort` 走确认框，文案写明“丢掉已经做出的冲突解决和这次合并现场，已提交内容不受影响”。
7. **消息口径**：保留现场时返回 `ConflictKept=true`，`ApplyPullResult` 对“Ok 或 ConflictKept”都刷新仓库，状态栏“拉取产生冲突：1 个文件（a.txt），已保留合并现场；在冲突面板里逐个解决后再完成合并。”

| 位置 | 改动 |
| --- | --- |
| `Services/LocalGitService.cs` | `Pull(..., bool keepConflict = false)` 与 `GitPullResult.ConflictKept`；新增 `GitMergeState`/`GitConflictedFile`/`GitConflictPreview`、`ReadMergeState`/`ReadConflictPreview`/`ResolveConflictWithSide`/`CompleteMerge`/`AbortMerge`、`IsUnmergedCode`/`ReadStage`/`Truncate`；`GitFileStatus.IsConflicted` 收窄 `CanStage/CanUnstage/CanDiscard` |
| `ViewModels/ConflictFileViewModel.cs`（新） | 冲突行：路径、状态人话、查看/用我的/用对方的三个命令 |
| `ViewModels/MainWindowViewModel.cs` | 冲突组：`MergeConflicts`/`HasMergeConflict`/`MergeConflictText`/`MergeTargetText`/`CanCompleteMerge`/`KeepPullConflict`/`IsMergeBusy`/`IsAbortMergeConfirmOpen`/`IsConflictPreviewOpen`/`ConflictPreviewTitle|Note`/`ConflictOurs|Base|TheirsText`/`HasConflictBase`；`RefreshMergeState`/`PreviewConflict`/`ResolveConflict`/`CompleteMergeNow`/`Request|Cancel|ConfirmAbortMerge`；批量暂存在冲突期间拒绝 |
| `Views/MainWindow.axaml` | 拉取浮层加复选框；仓库卡新增冲突面板（标题两行 + 放弃/完成 + 冲突行）；新增三方预览浮层（760 宽，三列只读）与放弃合并确认框 |
| `Program` | `--local-repo-selftest` 375 → **416 条**；`--ui-repo-render-selftest` 193 → **206 条** |

自检输出（`--local-repo-selftest`，节选）：

```text
CHECK merge-clean-state actual=false ok=True
CHECK merge-kept-flag actual=true expected=true ok=True
CHECK merge-kept-message actual=true ok=True
CHECK merge-marker actual=true ok=True
CHECK merge-conflict-code actual=双方都改 expected=双方都改 ok=True
CHECK merge-file-no-stage actual=true expected=true ok=True
CHECK merge-stage-all-refused actual=还有 1 个冲突文件没解决，先在冲突面板里逐个处理。 ok=True
CHECK merge-complete-refused actual=还有 1 个冲突文件没解决：b.txt。 ok=True
CHECK merge-preview-ours actual=true ok=True
CHECK merge-preview-theirs actual=true ok=True
CHECK merge-resolve-ours-marker actual= ok=True
CHECK merge-resolve-ours-content actual=local line ok=True
CHECK merge-resolve-ours-can-complete actual=true ok=True
CHECK merge-completed-parents actual=3 expected=3 ok=True
CHECK merge-resolve-theirs-content actual=remote abort ok=True
CHECK merge-abort-marker actual= ok=True
CHECK merge-abort-restored actual=local abort ok=True
CHECK merge-abort-status actual=已放弃合并，仓库回到拉取前 ok=True
RESULT OK failures=0
```

```text
CHECK render-merge-kept actual=true ok=True
CHECK render-merge-count actual=1 expected=1 ok=True
CHECK render-merge-no-stage actual=true ok=True
CHECK render-merge-preview actual=true ok=True
CHECK render-merge-resolved actual=0 expected=0 ok=True
CHECK render-merge-can-complete actual=true ok=True
CHECK render-merge-done actual=false ok=True
CHECK render-merge-status actual=true ok=True
RESULT OK failures=0
```

证据（`docs/evidence/`）：

- `repo-merge-conflict.png`（新）：冲突面板“合并进行中 · 1 个冲突文件 / 被合入 0614b6a 解决完后点「完成合并」”，行内 `a.txt 双方都改 查看 用我的 用对方的`；下方改动清单里 `冲突 a.txt` 没有暂存与撤销按钮。
- `repo-conflict-preview.png`（新）：三方预览三列——我的 `local render conflict`、共同祖先 `one and more`、对方的 `remote render conflict`。
- `repo-conflict-blocks.png`（新）：编辑器里是 `<<<<<<< HEAD` 整份合并文件（5 行 · 91 字），下方“冲突块 还有 1 处要选边”与「全部用我的 / 全部用对方的」，第 1 处列出我的 `local render conflict` / 对方的 `remote render conflict` 与「用我的 / 用对方的」。
- `repo-conflict-save-blocked.png`（新）：正文仍是带标记的合并文件时点“保存并标记已解决”，编辑区下方出现红条“还有 1 处冲突块没选边（正文里残留冲突标记），先选完或手动删掉标记再保存”，统计行同步写“还残留 1 处冲突标记，保存会被拦下”，文件未写盘、冲突清单仍 1 条。
- `repo-force-push-confirm.png`（新）：分叉态（`origin/work · 领先 1 · 落后 1`）下点红字「安全强制推送」，确认框写明“会用本地历史覆盖远端那 1 个提交”“只走 force-with-lease”“远端那部分提交会从分支上消失（仍可在 reflog 里找回）”，按钮为取消 / 确认覆盖。
- `repo-conflict-edit.png`（新）：预览浮层下半区“解决结果”编辑框已填成对方的 `remote render conflict`，统计“1 行 · 23 字”，右侧「填入我的 / 填入对方的」+“保存并标记已解决”。
- `repo-conflict-edited.png`（新）：同一浮层里把解决结果手改成 `resolved: keep both`，统计变“1 行 · 21 字”，保存后冲突面板清零、`CanCompleteMerge` 打开。
- `repo-merge-completed.png`（新）：合并提交 `9a3633c Merge remote-tracking branch…`，领先 3，状态栏“已完成合并 9a3633c，仓库已刷新”。
- `repo-reword-open.png`（新）：点提交行「改信息」，560 宽浮层“改写这条提交的信息”，目标 `479ed45 reword render 1`，输入框预填原文、统计“1 行 · 15 字”，提示“这是从最新往前的第 2 条提交，改完后面的 1 条会被重放到改写后的提交上”；列表里只有还没推送的两条带「改信息」，已推送的 `amend subject`/`remote ff`/`render push` 三行没有入口。
- `repo-reword-done.png`（新）：改完浮层关闭，列表里原提交变成 `dbadd9e reword render 1 (renamed)`、上一条 `reword render 2` 哈希跟着变（被重放），状态栏“已改写提交 767f381 的信息 → dbadd9e，后续提交已重放到它上面（代码未动）”，领先仍 2。
- `repo-worktree-rename-list.png`（新）：把 `a.txt` 用资源管理器式 `Move-Item` 改名成 `a-moved.txt` 后，改动清单只出一行 `重命名 a-moved.txt（原 a.txt）`，右侧同时给「暂存」与「还原旧名」；未跟踪的 `untracked.txt` 仍是独立一行，摘要写“1 处改动 · 1 个未跟踪”。
- `repo-worktree-rename-confirm.png`（新）：点「还原旧名」出确认框“还原旧名？”，正文“将把 a-moved.txt 改回 a.txt（这次改名还没进索引，索引不会动，文件内容也不动）”，按钮取消 / 还原旧名。
- `repo-worktree-rename-modified.png`（新）：把 `a.txt` 改名成 `a-edited.txt` 同时又加了一行，清单仍是一行 `重命名 a-edited.txt（原 a.txt）`，没有裂成“删除 + 未跟踪”。
- `repo-worktree-rename-modified-confirm.png`（新）：同一行的还原确认框写明“内容也改过，旧新相似度 67%；这次改名还没进索引，索引不会动”。
已知限制：三方预览下半区可编辑解决结果（默认载入带标记的合并文件，可逐块选边、可一键换任一侧、可自由改；正文里还有冲突标记时保存会被拦下，不再带着 `<<<<<<<` 写盘 + `git add`），但没有跨文件批量的“全部按某侧选”、没有三方自动合并建议，二进制/删除改名类冲突仍只能整份取一侧；冲突期间禁止批量暂存/撤销是硬边界，没有逐文件豁免；合并提交信息用 git 默认英文 Merge 文案；不处理 rebase/cherry-pick 的冲突现场（只看 `MERGE_HEAD`）。

---

## 2. REST 契约

### 2.1 创建

```http
POST /api/workspaces
Content-Type: application/json

{
  "name": "上海研发工作区",
  "description": "GitDesk 首个团队工作区"
}
```

响应 `201`：

```json
{
  "name": "上海研发工作区",
  "description": "GitDesk 首个团队工作区",
  "isActive": true,
  "isDeleted": false,
  "creationTime": "2026-11-18T11:37:11.9299075+08:00",
  "id": "54156354-29b7-f0ce-8a71-3a24fee7b5c7"
}
```

### 2.2 列表

```http
GET /api/workspaces?skipCount=0&maxResultCount=10&sorting=name
```

可选参数：`keyword` 同时匹配名称与描述、大小写不敏感；`sorting` 只接受 `name` / `creationTime` / `lastModificationTime`，`-` 前缀降序，其它值回退名称升序。

```http
GET /api/workspaces?keyword=支付&sorting=-creationTime&skipCount=0&maxResultCount=30
```

响应 `200`：

```json
{
  "totalCount": 1,
  "items": [
    {
      "id": "54156354-29b7-f0ce-8a71-3a24fee7b5c7",
      "name": "上海研发工作区",
      "isActive": true
    }
  ]
}
```

### 2.3 更新

```http
PUT /api/workspaces/{id}
Content-Type: application/json

{
  "name": "上海研发工作区-已更新",
  "description": "更新验证",
  "isActive": true
}
```

### 2.4 删除

```http
DELETE /api/workspaces/{id}
```

响应 `204`，数据库行保留并标记 `IsDeleted=1`。

### 2.5 资源注册

| 方法 | 路径 | 成功状态 | 说明 |
| --- | --- | --- | --- |
| `GET` | `/api/workspaces/{workspaceId}/resources/{id}` | 200 | 资源详情 |
| `GET` | `/api/workspaces/{workspaceId}/resources` | 200 | 分页列表，支持 `type` 筛选 |
| `POST` | `/api/workspaces/{workspaceId}/resources` | 201 | 创建资源，返回 `Location` |
| `PUT` | `/api/workspaces/{workspaceId}/resources/{id}` | 200 | 更新资源 |
| `DELETE` | `/api/workspaces/{workspaceId}/resources/{id}` | 204 | 软删除资源 |

创建示例：

```http
POST /api/workspaces/{workspaceId}/resources
Content-Type: application/json

{
  "type": 1,
  "name": "GitDesk 主仓库",
  "endpoint": "https://github.com/example/gitdesk",
  "metadataJson": "{\"provider\":\"github\",\"defaultBranch\":\"main\"}",
  "tags": ["git", "core"]
}
```

响应 `201`：

```json
{
  "workspaceId": "57479652-735e-7599-d57d-3a24ff301732",
  "type": 1,
  "name": "GitDesk 主仓库",
  "endpoint": "https://github.com/example/gitdesk",
  "metadataJson": "{\"provider\":\"github\",\"defaultBranch\":\"main\"}",
  "tags": ["core", "git"],
  "isEnabled": true,
  "id": "5aed9815-29ed-060c-1114-3a24ff301968"
}
```

类型筛选：

```http
GET /api/workspaces/{workspaceId}/resources?type=1
```

其余查询参数可任意组合：

```http
GET /api/workspaces/{workspaceId}/resources?keyword=build&tag=core&type=3&sorting=-name&skipCount=0&maxResultCount=20
```

`keyword` 同时匹配名称与地址、大小写不敏感；`tag` 为精确匹配；`sorting` 只接受 `name` / `type` / `creationTime` / `lastModificationTime`，`-` 前缀降序，其它值回退名称升序。

---

## 3. 验证证据

| 验证项 | 结果 |
| --- | --- |
| 解决方案编译 | 0 错误；增量构建 6 警告 |
| 迁移生成 | `20261118033507_InitialWorkspace`、`20261118045524_InitialWorkspaceResources` |
| 迁移应用 | `Workspaces`、`WorkspaceResources` 表存在 |
| `POST /api/workspaces` | 201 |
| `GET /api/workspaces` | 200，`totalCount=1` |
| `GET /api/workspaces/{id}` | 200 |
| `PUT /api/workspaces/{id}` | 200，名称更新成功 |
| `DELETE /api/workspaces/{id}` | 204 |
| `POST` 四类资源 | 201，`GitRepository`/`Database`/`SshHost`/`DockerEndpoint` 均创建成功 |
| `GET` 资源列表 | 200，`totalCount=4` |
| `GET` 资源列表 `?type=1` | 200，`totalCount=1` |
| `GET` 资源详情 | 200，`metadataJson` 正确返回 |
| `PUT` 资源（含标签） | 200，名称与标签更新成功 |
| `DELETE` 资源 | 204 |
| `DELETE` 工作区 | 204 |
| Swagger | 已收录 `/api/workspaces`、`/api/workspaces/{id}`、`/api/workspaces/{workspaceId}/resources`、`/api/workspaces/{workspaceId}/resources/{id}` |
| Swagger Bearer | `securitySchemes.Bearer` 与全局 `security` 已输出；UI 可输入 OpenIddict `access_token` |
| 匿名请求 | `GET /api/workspaces` 返回 `401` |
| OpenIddict 客户端 | `GitDesk_App`、`GitDesk_Swagger` 已配置并完成种子 |
| admin 令牌 | password grant 获取成功；`GET /api/workspaces` 200，`POST` 201，`DELETE` 204 |
| 无权限用户 | `viewer` 令牌 `GET /api/workspaces` 返回 `403`，验证后已删除 |
| 领域单元测试 | 7 通过 / 0 失败（工作区 3 + 资源 4） |
| 应用层集成测试 | 4 通过 / 0 失败（资源 CRUD 3 + 权限定义 1） |
| Web 端到端测试 | 13 通过 / 0 失败（环境守卫、权限种子、工作区 401/200/403、资源 CRUD/401/403、校验 400/409 四例） |
| 重名失败路径 | 真实 SQL Server：首次 201、同名 409、删除 204、同名重建 201、清理 204 |
| 唯一过滤索引 | `IX_Workspaces_TenantId_Name_Unique`，`is_unique=1`、`has_filter=1`、`([IsDeleted]=(0))` |
| 迁移历史 | `20261119031500_UniqueWorkspaceName` 已写入 |
| 资源重名失败路径 | `GitDesk_Dev`：同工作区重名 409（`DuplicateResourceName`）、跨工作区同名 200、改名撞名 409、删除后同名重建 200 |
| 资源唯一过滤索引 | `IX_WorkspaceResources_WorkspaceId_Name_Unique`，`is_unique=1`、`has_filter=1`、`([IsDeleted]=(0))` |
| 非法输入 | 非法 JSON / 25 个标签 / `type=99` / 超长元数据 均 `400`，`code=GitDesk.Workspace:InvalidInput` |
| 并发冲突 | 8 路并发同名创建：资源 `1×201 + 7×409`；工作区冷启动连测三轮均 `1×201 + 7×409`，无 `500`、无 `403` |
| 开发库隔离 | 新建 `GitDesk_Dev`，45 张表；迁移历史含 5 条（含两个唯一索引迁移） |
| 全量测试 | Domain 7 + Application 11 + EntityFrameworkCore 6 + Web 23 = 47 通过 / 0 失败 |
| 资源标签独立表 | `WorkspaceResourceTags` 表 + 唯一索引 `IX_WorkspaceResourceTags_ResourceId_Name_Unique`；`WorkspaceResources.TagsJson` 列已删除；迁移历史 6 条 |
| 标签检索 | 真实 HTTP：`?tag=core` 2 条、`?tag=git` 1 条、`?tag=nope` 0 条；更新标签后 `core` 1 条 / `updated` 1 条；删除工作区后标签行 0 条 |
| 列表分页下推 | 真实 HTTP 6 资源：三页各 2 条且 `totalCount=6`；`sorting=-name` 首条 `分页资源-06`；`tag=core` 时 `totalCount=3`；非法排序回退名称升序 |
| 桌面资源标签筛选 | `--ui-resource-filter-selftest`：全量 3 条（git/db/ssh 各 1）→ `core` 2 条（ssh 0）→ `nope` 空态标题正确 → 清除回 3 条；桌面 0 错误 0 警告 |
| 工作区列表分页下推 | 真实 HTTP 5 工作区：两页各 2 条无重叠且 `totalCount=5`；`sorting=-name` 首条 05；非法排序回退 01；清理后 0 |
| 桌面资源列表分页 | `--ui-resource-paging-selftest`：25 条 → 第 1 页 20 条（下一页可用）→ 第 2 页 5 条（下一页禁用、上一页可用）→ 回第 1 页 20 条 |
| 资源关键字搜索 | HTTP：`build`→1、`GITHUB`→1（不敏感）、`开发`→1、`nope`→0、`GitDesk+core`→2；桌面 `--ui-resource-search-selftest` 五条断言全绿 |
| 工作区关键字搜索 | HTTP：`keyword` 小写命中 5 条（库里大写）、描述「支付」命中 1 条、`nope` 0 条；与分页叠加时 `totalCount` 不变；清理后 0 |
| 桌面工作区搜索与分页 | `--ui-workspace-search-selftest`：31 条 → 第 1 页 30 条（下一页可用）→ 第 2 页 1 条（下一页禁用）→ 描述命中 1 → 名称前缀命中 31 → 无结果空态 → 清除回 31 |
| 桌面列表排序 | `--ui-sort-selftest`：工作区名称升/降序、创建时间升/降序、回名称升序首条均正确；资源名称升/降序、创建时间升/降序同理；`RESULT OK failures=0` |
| 桌面本地仓库只读 | `--local-repo-selftest` exit=0：分支 `work`、状态 `0 处改动 · 1 个未跟踪`、2 次提交、改文件后 `1 处改动`、子目录打开成功且根路径回填、非仓库与不存在路径两条中文提示、重开一致；`RESULT OK failures=0` |
| 本地仓库改动清单与提交差异 | 同一自检扩到 27 条：改动文件 2 条（已修改/未跟踪）、提交详情文件 `b.txt`、diff 含 `diff --git` 与 `+two`、关闭后浮层复位；`RESULT OK failures=0` |
| 真实窗口渲染（Git 面板与 diff 浮层） | `--ui-repo-render-selftest` exit=0：`render-commit-row`（视觉树里找到提交按钮）、`render-overlay-state`、`render-diff-text` 全 True；导出 `docs/evidence/repo-panel.png`、`commit-diff.png` |
| 界面裁切修复 | 截图发现并修：提交行被全局 `Button Height=30` 裁切 → 44；搜索行 6 控件溢出 → 中间列 420 + 拆两行；标题说明挤压“新建”按钮 → `MaxWidth=240` |
| diff 行级高亮与只看改动 | `--local-repo-selftest` 扩到 42 条：3 次提交、文件 `a.txt` 的 `+1 −1`、行分类含 Added/Removed/Hunk/Context、summary `1 个文件 · +1 −1`、只看改动后 Context 归零且行数减少、取消后恢复 10 行、关闭后集合清空；`RESULT OK failures=0` |
| 行级高亮真实渲染 | `--ui-repo-render-selftest` 9 条断言全 True：`render-diff-added/removed/hunk` 在视觉树里命中样式类；两张截图重出覆盖 |
| 单文件暂存（首个写操作） | `--local-repo-selftest` 扩到 51 条：`a.txt` 从 ` M` 变 `M `、操作后只有“取消暂存”、状态栏含“已暂存”、反向操作回 ` M`；未跟踪文件暂存后标签转“新增”、`2 处改动 · 0 个未跟踪`，撤销后回“未跟踪”；`RESULT OK failures=0` |
| 暂存按钮真实点击 | `--ui-repo-render-selftest` 14 条全 True：按钮存在且 `Command` 非空，点击后视觉树里出现“取消暂存”、状态栏含“已暂存”；导出 `docs/evidence/repo-staged.png` |
| 提交已暂存内容（第二写操作） | `--local-repo-selftest` 扩到 62 条：无暂存时提交被拒（提交数仍 3，状态栏含“没有已暂存”）、空信息被拒（含空白串）、暂存后提交成功（3→4、首条 `selftest commit`、输入清空、暂存数 0、提示“没有已暂存的文件”、状态栏含“已提交”、工作区 `0 处改动 · 1 个未跟踪`）；`RESULT OK failures=0` |
| 提交按钮真实点击 | `--ui-repo-render-selftest` 扩到 19 条全 True：提交按钮存在且 `Command` 非空，点击后首条提交为 `render commit`、输入框清空；导出 `docs/evidence/repo-committed.png` |
| 撤销工作区改动（首个破坏性操作） | `--local-repo-selftest` 扩到 76 条：点撤销只出确认框（改动未动、文件内容仍在）、取消后保留、确认后内容回 HEAD（`zeta` 消失、`delta` 回来）、状态回 `0 处改动 · 1 个未跟踪`、未跟踪行无撤销按钮；`RESULT OK failures=0` |
| 撤销确认框真实渲染 | `--ui-repo-render-selftest` 扩到 24 条全 True：撤销按钮存在且 `Command` 非空，点击后确认框可见、取消后关闭；导出 `docs/evidence/repo-discard-confirm.png` |
| 全部暂存 / 取消全部暂存（批量索引） | `--local-repo-selftest` 扩到 89 条：全部暂存后暂存数 2、`2 处改动 · 0 个未跟踪`、未跟踪文件标签转“新增”、所有行出现“取消暂存”；取消全部暂存后回 `1 处改动 · 1 个未跟踪`、暂存数 0、标签回“未跟踪”、所有行回“暂存”；`RESULT OK failures=0` |
| 批量按钮真实渲染 | `--ui-repo-render-selftest` 扩到 28 条全 True：`render-stage-all-button` / `render-unstage-all-button` 存在且 `Command` 非空；`repo-panel.png` 重出 |
| 全部撤销工作区改动（批量破坏性） | `--local-repo-selftest` 扩到 103 条：按钮可见 → 点开只出确认框（状态仍 `1 处改动 · 1 个未跟踪`）→ 取消后清单不变 → 确认后 `0 处改动 · 1 个未跟踪`、`a.txt` 内容回索引、`untracked.txt` 仍在、按钮隐藏；`RESULT OK failures=0` |
| 批量撤销按钮与确认框真实渲染 | `--ui-repo-render-selftest` 扩到 33 条全 True：`render-discard-all-button/command/confirm/cancelled`；截图发现“全部撤销”被卡片右缘裁切 → 批量行改两行后重出 `repo-panel.png` |
| diff 行号栏（只读显示） | `--local-repo-selftest` 扩到 112 条：上下文 1/1 与 2/2、删除行 `3/null`、新增行 `null/3`、文件头两列空串、`只看改动` 后新增行仍是 `null/3` 不重排；`RESULT OK failures=0` |
| 行号栏真实渲染 | `--ui-repo-render-selftest` 扩到 35 条全 True：行容器为 `Grid`（`diffAdded/diffRemoved/diffHunk` 类挂在 Grid 上）、旧列 `1` 与新列 `3` 的 TextBlock 均渲染；`commit-diff.png` 重出 |
| hunk 折叠（只读显示） | `--local-repo-selftest` 扩到 128 条：折叠隐藏 6 行正文、提示 `…已折叠 6 行`、按钮文案翻“展开”、摘要含“折叠 1 段”、只看改动下折叠仍生效、展开回 11 行、重开复位；多 hunk 场景（首尾各改一行）折叠第一段后 hunk 数仍 2、第二段正文完好；`RESULT OK failures=0` |
| hunk 折叠真实渲染 | `--ui-repo-render-selftest` 扩到 41 条全 True：按钮可见且 `Command` 非空、点击后正文消失且出现提示、再点回 11 行；新出 `commit-diff-collapsed.png`、重出 `commit-diff.png` |
| 全部折叠 / 全部展开 | `--local-repo-selftest` 扩到 135 条：两段一次折起、正文清空、摘要“折叠 2 段”、重复点幂等、展开回 16 行且摘要去掉后缀；`RESULT OK failures=0` |
| 批量折叠真实渲染 | `--ui-repo-render-selftest` 扩到 46 条全 True：两按钮可见、点“全部折叠”后行数减少、点“全部展开”回 11 行；新出 `commit-diff-collapse-all.png` |
| 点文件名看工作区差异（只读） | `--local-repo-selftest` 扩到 148 条：工作区 diff 打开、标题 `a.txt`、口径“工作区未暂存改动”、含 `-beta`/`+delta`、摘要 `1 个文件 · +1 −1`、hunk 可折叠；未跟踪走预览（1 行新增 +“预览”）；已暂存后改读 cached diff 并含 `+delta`；`RESULT OK failures=0` |
| 工作区差异真实渲染 | `--ui-repo-render-selftest` 扩到 50 条全 True：文件名按钮存在、点击后浮层打开、`+one and more` 渲染出来；新出 `repo-working-diff.png` |
| 只暂存一段 hunk（写操作） | `--local-repo-selftest` 扩到 157 条：两段 diff 点第一段 → 剩 1 段、工作区保留第二段、`git diff --cached` 只有第一段、状态栏与“已暂存 1 个文件”正确、清理回 `0 处改动 · 1 个未跟踪`；`RESULT OK failures=0` |
| 逐段暂存真实渲染 | `--ui-repo-render-selftest` 扩到 55 条全 True：`暂存此段` 可见、点击后 `git diff --cached --name-only` 含该文件、状态栏含“已暂存”；新出 `commit-diff-stage-hunk.png` |
| 多段勾选批量暂存 | `--local-repo-selftest` 扩到 168 条：三 hunk 勾第一与第三 → 计数 1→2、文案“暂存选中 2 段”、执行后剩 1 段、索引含首尾段且不含中段、清理回 `0 处改动`；`RESULT OK failures=0` |
| 勾选与批量按钮真实渲染 | `--ui-repo-render-selftest` 扩到 61 条全 True：勾选框存在、未勾时按钮禁用、勾上后计数/文案/按钮同步、四件套同排不裁切；新出 `commit-diff-select-hunk.png` |
| 已暂存逐段撤回 | `--local-repo-selftest` 扩到 185 条：已暂存三 hunk 全选 → 计数 3、文案“取消暂存选中 3 段”→ 一次撤回后索引为空、工作区仍保留改动；再单勾第一段撤回 → 索引留中/尾段、首段消失；`RESULT OK failures=0` |
| 已暂存逐段撤回真实渲染 | `--ui-repo-render-selftest` 扩到 72 条全 True：`取消此段` 可见、勾选框可见、`全选` 可点、全选后计数与文案切换、执行后索引不再含该文件、状态栏含“已从索引撤回”；新出 `commit-diff-unstage-hunk.png` |
| 行级选择与落盘 | `--local-repo-selftest` 扩到 200 条：插入两行新内容只勾一行 → 索引只多这一行、工作区 diff 为空；再对已暂存两行只撤回第一行 → 索引留下第二行；`RESULT OK failures=0` |
| 行级勾选真实渲染 | `--ui-repo-render-selftest` 扩到 75 条全 True：新增/删除行左侧勾选框可见、勾一行后按钮变“暂存选中 1 行”；新出 `commit-diff-select-line.png` |
| 未跟踪文件加入索引 | `--local-repo-selftest` 扩到 218 条：未跟踪行 `??` 暂存后变 `A `、浮层口径“已暂存改动”、撤回回 `??`；`RESULT OK failures=0` |
| 重命名（索引侧） | 同批 18 条新断言：`git mv` 后 `OriginalPath=big.txt`、`PathText` 带原路径、只开取消暂存、浮层口径“重命名”、无逐段入口、正文含 `rename to`、撤回裂成 ` D` + `??`、清理回 `0 处改动 · 1 个未跟踪` |
| 未跟踪暂存与重命名真实渲染 | `--ui-repo-render-selftest` 扩到 85 条全 True：点未跟踪行“暂存”后 `git diff --cached` 含该文件；重命名行显示“重命名 / a-renamed.txt（原 a.txt）/ 取消暂存”，浮层标题与口径正确；新出 `repo-untracked-staged.png`、`repo-renamed-list.png`、`repo-renamed.png` |
| 提交间比较 | `--local-repo-selftest` 扩到 235 条：勾一条时按钮禁用且文案“还需勾 1 条”，勾两条后“对比选中 2 条”，第三条自动挤掉最早一条，执行后标题为 `对比 旧hash → 新hash`、副行“两次提交之间的差异（旧 → 新）”、`+gamma` 只出现在新侧；`RESULT OK failures=0` |
| 提交间比较真实渲染 | `--ui-repo-render-selftest` 扩到 95 条全 True：提交行勾选框可取到两个、勾上后按钮文案与可用性同步、点击后浮层标题含 `→`；新出 `repo-commit-select.png`、`commit-compare.png` |
| 按行跳转与当前行 | `--ui-repo-render-selftest` 95 → 108 条：点行后只有一行 `IsCurrent`、文案 `当前 新第 1 行`、输入框回填 `1`；跳 `0` 拦在“行号要填正整数”、跳 `9999` 报“不在这段差异里”、跳命中行写“已定位到第 N 行”；全部折叠后目标行不可见，跳转自动展开并落回当前行；`取消定位` 后归零 |
| 按行跳转真实渲染 | `--ui-repo-render-selftest` 108 条全 True：统计行第二行可取到“跳到行 / 定位 / 当前 新第 1 行 / 取消定位”；新出 `commit-diff-jump.png`（当前行强调底色 + 行号强调色加粗） |
| 拖拽批量选行 | `--ui-repo-render-selftest` 108 → 117 条：`b.txt` 工作区差异 4 行可勾选，一次拖过全部勾上且文案“暂存选中 4 行”，反向拖同一区间仍为 4，回缩到起点只剩 1，清空回 0；`RESULT OK failures=0` |
| 拖拽选行真实渲染 | 同批 117 条全 True：overlay 为工作区差异、可勾选行 ≥2；新出 `commit-diff-drag-select.png`（4 行全勾 + 统计行“暂存选中 4 行” + 状态栏“拖拽选中 4 行”） |
| 整行替换成组提示 | `--ui-repo-render-selftest` 117 → 126 条：只勾 `b.txt` 的删除行 `-two` 时提示“1 处替换只勾了一部分”、`HasUnpairedReplace=true`；“勾齐成组”把删除侧 1 行与新增侧 3 行一次勾满（4 行）、提示消失、状态栏“已按组补齐 1 处替换”；反向只勾新增侧同样提示并补齐；`\ No newline` 这类 Meta 行没挡住分组；`RESULT OK failures=0` |
| 成组提示真实渲染 | 同批 126 条全 True：统计行第二排可取到提示文本与 `PairWholeReplaceButton`；新出 `commit-diff-pair-hint.png`（删除行已勾、新增行未勾、提示与按钮同排显示） |
| 重命名整文件还原 | `--local-repo-selftest` 235 → 246 条：`git mv` 之后 `R` 行给“还原旧名”，确认后文件搬回旧名、`big-renamed.txt` 消失、`status` 对两条路径为空（`0 处改动 · 1 个未跟踪`），普通未跟踪行不出现该入口；`RESULT OK failures=0` |
| 还原旧名真实渲染 | `--ui-repo-render-selftest` 126 → 136 条：改动清单取到“还原旧名”按钮（DataContext 为该行）与确认框标题/按钮文案；点确认后 `a.txt` 回来、`a-renamed.txt` 消失；新出 `repo-rename-restore-list.png`、`repo-rename-restore-confirm.png` |
| 从共同祖先起比较 | `--local-repo-selftest` 246 → 257 条：`side` 分支自分叉点加 `side.txt` 后，两点比较含 `side.txt`，三点比较不含且与 `merge-base..HEAD` 的 diff 逐字相同，`ShortHash` 记为 `基线..新`；`RESULT OK failures=0` |
| 三点比较真实渲染 | `--ui-repo-render-selftest` 136 → 141 条：列表底部取到“从共同祖先起”勾选框，勾上后提示与标题/副行切到 merge-base 口径；新出 `commit-compare-merge-base.png`，`repo-commit-select.png` 更新 |
| 本地分支切换 | `--local-repo-selftest` 257 → 266 条：`git branch alt HEAD~1` 后下拉列出 `alt,work`；工作区有改动时切 `alt` 被拒、选中项回退 `work`、分支名不变；干净后切过去分支名变 `alt`，再切回 `work`；`RESULT OK failures=0` |
| 分支下拉真实渲染 | `--ui-repo-render-selftest` 141 → 147 条：仓库卡取到本地分支下拉（含 `work` 与 `alt`），选中 `alt` 后分支名与下拉同步、提交列表随分支变化；新出 `repo-branch-switch.png` |
| 远端清单与连接测试 | `--local-repo-selftest` 266 → 281 条：本地 bare 冒充 `origin`，清单列出 `backup,origin`；`ls-remote` 探测成功回报“可见 1 个分支”；指向不存在路径的远端回报“仓库不存在或当前账号无权限”；带 token 的地址被脱敏成 `https://***@...`；移除后界面回到“还没有远端”；`RESULT OK failures=0` |
| 远端测试真实渲染 | `--ui-repo-render-selftest` 147 → 153 条：仓库卡出现远端区、“测试连接”按钮可命中，探测后结果行与状态栏同步；新出 `repo-remotes.png` |
| 远端抓取 | `--local-repo-selftest` 281 → 294 条：删掉 `refs/remotes/origin/work` 后抓取回报“更新 1 个远端分支”，跟踪引用重新出现；再抓一次回报“远端没有新内容”；抓取前后 `status --untracked-files=no` 为空、本地分支仍是 `work`；远端不存在时回报“抓取失败：仓库不存在…”；`RESULT OK failures=0` |
| 抓取真实渲染 | `--ui-repo-render-selftest` 153 → 158 条：远端行出现“抓取”按钮，抓取后结果行与状态栏同步；新出 `repo-fetch.png`，`repo-remotes.png` 同步更新 |
| 推送 | `--local-repo-selftest` 294 → 319 条：没有上游时按钮禁用并提示建跟踪；设上游后推送 1 个提交成功、远端 bare 收到 `push one`、领先归零；另一克隆推一条后本地推送被“非快进”拒绝，抓取后变“领先 1 · 落后 1”并被“先抓取并合并”拦住；`RESULT OK failures=0` |
| 推送确认与结果真实渲染 | `--ui-repo-render-selftest` 158 → 168 条：领先 1 时按钮可点，确认浮层标题“推送到 origin/work？”，推完领先归零、按钮置灰；新出 `repo-push-confirm.png`、`repo-pushed.png` |
| 拉取 | `--local-repo-selftest` 319 → 342 条：脏工作区拒绝；两边同改 `b.txt` 时冲突列出文件并 `merge --abort`（`MERGE_HEAD` 为空、工作区干净）；快进路径回报“已拉取 1 个提交（快进）”；真分叉生成合并提交（HEAD 三个 parent 字段）且领先变 2；`RESULT OK failures=0` |
| 拉取确认与结果真实渲染 | `--ui-repo-render-selftest` 168 → 178 条：落后 1 时拉取按钮可点，确认浮层“从 origin/work 拉取？”，拉完落后归零、列表顶部出现 `remote ff`；新出 `repo-pull-confirm.png`、`repo-pulled.png` |
| 多行提交信息 | `--local-repo-selftest` 342 → 375 条：`amend subject\n\nbody one\nbody two` 写入后 `%s`/`%b` 逐字一致且提交数不变；标题超 200 字、首行为空、超 40 行分别被拒；`RESULT OK failures=0` |
| 改写最后一条提交 | `--local-repo-selftest` 375 条：空信息走 `--no-edit`（标题与数量不变、暂存内容进 HEAD）；有信息则替换标题正文；`push` 后 `ReadAmendBlock` 报“已经在 origin/work 上”、`CommitStaged(amend)` 抛错、VM 不弹确认框只写状态栏；空仓库报“没有可以改写的对象”。`--ui-repo-render-selftest` 178 → 193 条：多行框 `AcceptsReturn`、提交按钮与「并入/改写」同在、确认浮层与改写后标题；新出 `repo-amend-confirm.png`、`repo-amended.png` |
| 冲突解决入口 | `--local-repo-selftest` 375 → 416 条：保留现场后 `MERGE_HEAD` 在、面板 1 个 `b.txt`（双方都改）、冲突行无暂存/撤销、批量暂存被拒、`CompleteMerge` 冲突未清时拒；三方预览 ours/theirs/base 内容正确；用我的解决后 U 清单为空且可完成合并（合并提交 3 段 parent）；第二轮用对方内容解决再 `merge --abort`，文件回到 `local abort`、`MERGE_HEAD` 为空；`RESULT OK failures=0` |
| 冲突面板与三方预览真实渲染 | `--ui-repo-render-selftest` 193 → 206 条：面板出现且 1 行、冲突文件无暂存按钮、预览三列内容正确、解决后 `CanCompleteMerge` 真、完成合并后状态栏“已完成合并…”；新出 `repo-merge-conflict.png`、`repo-conflict-preview.png`、`repo-merge-completed.png` |
| 冲突行级编辑真实渲染 | `--ui-repo-render-selftest` 206 → 211 条：预览打开后 `ConflictEditText` 预填“我的”、`FillConflictTheirs` 换内容、手改后统计行“1 行 …”、保存后 `MergeConflicts=0` 且 `a.txt` 落盘为编辑内容；新出 `repo-conflict-edit.png`、`repo-conflict-edited.png`。 |
| 冲突块逐处选边真实渲染 | `--ui-repo-render-selftest` 211 → 216 条：打开预览时编辑器已是带 `<<<<<<<` 的合并文件、`ConflictBlocks` 1 处且提示“还有 1 处”、点“用对方的”后标记消失且正文变成对方内容、块数归零；新出 `repo-conflict-blocks.png`。 |
| 冲突块全部按侧 | `--local-repo-selftest` 451 → 460 条：两块文本一次全选对方后正文为 `head/R1/mid/R2/tail`（块外保留）、块数归零、状态栏报 2 处；单块全选“我的”等于对方整份；无块时提示不改正文。 |
| 冲突保存前硬拦 | `--local-repo-selftest` 460 → 475 条：带 1 处标记时保存被拦、文件与索引原样（`--diff-filter=U` 仍为 `a.txt`）、清单仍 1 条、红条与状态栏同文案；块内换侧后红条自动收起；标记被改坏（认不出完整块）同样被拦。渲染加 `render-merge-guard` 与 `repo-conflict-save-blocked.png`，216 → 218 条。 |
| 安全强制推送 | `--local-repo-selftest` 475 → 497 条：分叉时按钮才亮、普通推送仍被拒、确认框文案与取消、强制后远端 `rev-parse work` 等于本地 HEAD、无上游抛“没有上游分支”、别人抢先推送后 `stale info` 拦下且远端哈希不变。渲染 218 → 225 条，出 `repo-force-push-confirm.png`。 |
| 改写中间提交的信息 | `--local-repo-selftest` 497 → 522 条：已推送目标拒绝、脏工作区拒绝、空标题拒绝（三次之后 HEAD 未动）、中间行可点且已推送行无入口、浮层目标/预填/统计/提示/可确认、置空后禁点禁点、改完 `HEAD~1` 标题已换、提交数不变、`oldHead..HEAD` 无代码差异、作者三元组未变、HEAD 已换、列表已刷新、状态栏与领先数正确。渲染 225 → 233 条，出 `repo-reword-open.png`、`repo-reword-done.png`。 |
| 工作区侧改名配对 | `--local-repo-selftest` 522 → 546 条：` D`+`??` 内容一致配成一条重命名行（路径/标签/计数正确）、可暂存、无撤销、给还原入口、内容不同不配对、确认框文案、还原后旧文件在/新文件没了/清单清空/`git status` 干净、配对行暂存后变索引侧 `R `。渲染 233 → 244 条，出 `repo-worktree-rename-list.png`、`repo-worktree-rename-confirm.png`。 |
| 改名同时改内容配对 | `--local-repo-selftest` 546 → 552 条：改 6 行里 1 行仍配成一条、相似度落在 50-100、只出一行、确认框带“相似度”、还原后旧名在且改过的内容还在、两条完全不同的文件仍不配对。渲染 244 → 250 条，出 `repo-worktree-rename-modified.png`、`repo-worktree-rename-modified-confirm.png`。 |
| 新建仓库 / 克隆 / 最近打开 | `--local-repo-selftest` 552 → 582 条：地址推目录名三例、非法目录名、`git init` 建仓库后 `.git` 在且能打开（工作区干净、0 改动）、重复 init 被拒、克隆出目录含文件与分支、目标已存在被拒、克隆后能直接打开、最近清单去重/顺序/上限 10/落盘/移出。渲染 250 → 258 条，出 `repo-create-panel.png`。 |
| 本地仓库改动后编译与冷启动 | 桌面工程 0 错误；GUI 冷启动存活 5 秒，新增仓库卡片行与绑定加载正常；五条既有 UI 自检 `RESULT OK` |
| 排序改动后编译 | 桌面工程 0 错误；7 警告（全部是既有 `_workspaceTotalCount` 直引告警） |
| 多租户解析链 | 启动日志 `enabled=true, resolvers=[Header, QueryString, Route, Cookie]`；`CurrentUserTenantResolveContributor` 已移除 |
| 桌面端租户头 | `--tenant-selftest` 带租户登录：`total=1 names=[UI-TENANT-VISIBLE]`；host：`total=0`；桌面工程 0 错误 0 警告 |
| 5xx 降级 | 错误库实例（`GitDesk_Dev_Missing`）上 `app-config`/`token`/`workspaces` 均为 `503`，body 为 `{"error":{"code":"GitDesk.Server:ServiceUnavailable",...}}`；不泄漏堆栈 |
| 5xx 修复后回归 | 正常实例 `application-configuration` 200、列表 200、创建 201、同名 409（`DuplicateName`）、删除 204 |
| 桌面租户切换 | `--ui-selftest`：默认租户 `badge=默认租户 empty=True`；切换 `action=切换并重载` 且预填当前租户；目标租户 `empty=False`；回默认租户 `badge=默认租户 action=登录`；桌面工程 0 错误 0 警告 |
| 全解决方案编译 | 0 错误；增量 6 警告 |
| 单文件历史（25aa） | `--local-repo-selftest` / `--ui-repo-render-selftest` 均 `RESULT OK`：`log --follow` 跨改名仍跟、620 宽浮层「a.txt · 2 条提交」；出 `repo-file-history.png`（明细见 25aa） |
| 分支新建/删除/合并（25ab） | 自检 `RESULT OK`：新建、四策略合并、可删已合并、删除；出 `repo-branch-panel.png`、`repo-branch-merge-preview.png`（明细见 25ab） |
| 分支起点/脏工作区/合并预演（25ac） | 自检 `RESULT OK`：起点下拉与脏工作区三选一、合并信息可编辑、预演确认区；出图同上两节（明细见 25ac） |
| BRANCH-02/04 收口（25ad） | 自检 `RESULT OK`：切不切提示、上游设置、远程起点、名字实时校验、子模块状态行、可删提示（明细见 25ad） |
| Stash（25ae） | 自检 `RESULT OK`：存含未跟踪、列出、预览两份 new file、应用/弹出/删除；出 `repo-stash-panel.png`（明细见 25ae） |
| 最近仓库（25af） | 自检 `RESULT OK`：时间戳、状态补全、失效项「不可用 / 重新定位」、20 条上限与落盘（明细见 25af） |
| 打开仓库与诊断（25ag） | 自检 `RESULT OK`：向上找 `.git`、非仓库落异常条并能就地初始化、损坏仓库判坏并可看 fsck；出 `repo-open-issue.png`、`repo-open-diagnosis.png`（明细见 25ag） |
| 逐行 blame（25ah） | 自检 `RESULT OK`：只看不改、两忽略开关、大文件二次确认；出 `repo-blame-panel.png`（明细见 25ah） |
| 提交历史搜索（25ai） | `--local-repo-selftest` 769 条、`--ui-repo-render-selftest` 349 条均 `RESULT OK`；出 `repo-commit-search.png`（106,398 B） |
| 提交工作流收口（25aj） | `--local-repo-selftest` 808 条、`--ui-repo-render-selftest` 363 条均 `RESULT OK`；出 `repo-commit-hook.png`（91,324 B）、`repo-undo-commit.png`（94,666 B） |
| 变基与重置（25ak） | `--local-repo-selftest` 889 条、`--ui-repo-render-selftest` 376 条均 `RESULT OK`；出 `repo-rebase-panel.png`（81,540 B）、`repo-reset-confirm.png`（88,872 B） |

> 验证后测试数据已删除；当前 `Workspaces`、`WorkspaceResources` 无业务数据。

---

## 4. 尚未完成（进入下一刀前必须处理）

1. **失败路径（已闭合）**：工作区与资源的缺名、超长字段、重名、删除后同名重建、改名冲突、跨工作区同名放行、资源非法 JSON / 标签超限 / 未知枚举、并发同名冲突、跨租户同名隔离（应用层 + HTTP 端到端）、5xx 降级均已验证。
2. **资源标签检索（已完成）**：标签已从 `TagsJson` 拆为独立表 `WorkspaceResourceTags`，支持 `?tag=` 精确过滤；应用层与 HTTP 端到端均验证更新、删除的标签行同步。列表分页下推见第 3 条。
3. **资源列表分页（已完成）**：`GetListAsync` 的过滤、计数、排序与分页均已下推到数据库，只回当前页实体；排序字段有白名单，非法值回退名称升序。工作区侧同样下推，桌面两种列表都已接排序下拉（见第 5 章第 11 条）。
4. **模块测试**：Workspace 已有领域测试、应用层集成测试、Web 授权/资源/校验/非法输入测试；仍缺 EFCore 迁移集成测试（本轮在 `GitDesk_Dev` 上验证了索引与迁移历史）。
5. **其他五模块**：EFCore 仍只有 `Volo.Abp.EntityFrameworkCore`，未加 SQL Server 提供程序与 Design；DbContext 仍为空。
6. **模块包化**：六个模块尚未生成 `.abppkg`，未登记到 `MingXin.GitDesk.abpmdl`。
7. **HttpApi.Client**：未按模块创建。
8. **桌面删除后状态与焦点复验**：已修复“工作区删除后详情残留”和“删除确认弹窗焦点逃逸”，并补了工作区与资源两处重名 409 的编辑器提示。真实界面复验仍未完成（桌面控制被用户取消）。
9. **旧库已清理**：经确认后 `DROP DATABASE [GitDesk]` 已执行（删除前库内为 45 表、5 个工作区、3 个资源、1 个 admin 用户、4 条迁移历史，均为测试数据）。当前实例上只保留 `GitDesk_Dev`。
10. **环境变量陷阱**：用户级 `ConnectionStrings__Default` 指向 `sdsm_rcs_mt`，所有启动命令必须显式覆盖，建议后续改造为独立配置键。
11. **并发 403 已关闭**：根因是唯一索引冲突在 UoW 提交阶段抛出、绕过控制器 catch，被 ABP 默认映射成 403；已用显式 `SaveChangesAsync` + `AbpExceptionHttpStatusCodeOptions` 修复，冷启动连测三轮均为 `201 + 7×409`。
12. **本地仓库能力的下一段缺口**：已完成改动/未跟踪**逐文件清单 + 点文件名看工作区差异 + 逐段暂存 + 多段勾选批量暂存 + 已暂存差异逐段撤回 + 全选/清空 + 行级选择**、**提交文件清单 + diff**、**diff 行级高亮 + 只看改动 + 逐文件增删 + 旧/新两列行号 + hunk 单段/全部折叠**、**单文件暂存/取消暂存**、**提交已暂存内容**、**单文件撤销工作区改动（带确认框）**、**全部暂存/取消全部暂存**、**全部撤销工作区改动（批量破坏性，带范围清单确认）**、**未跟踪文件加入索引 + 重命名的索引与撤销**、**提交间比较（任意两条，旧 → 新 / 从共同祖先起 A...B）**、**按行跳转与当前行高亮**、**拖拽批量选行**、**整行替换成组提示**、**重命名的整文件还原（还原旧名）**、**本地分支切换**、**远端清单与只读连接测试**、**抓取远端**、**推送（先拦无上游/落后，永不 force）**、**拉取（fetch + merge，冲突可保留现场）**、**冲突解决入口（三方预览 → 整份取一侧 / 编辑后保存 → 逐块或“全部按侧”选边 → **保存前拦下残留标记** → 完成/放弃合并）**、**安全强制推送（`--force-with-lease` 单独入口，永不 force）**、**改写中间提交的信息（reword，只改信息不动代码、已推送即拒绝）**、**工作区侧改名的启发式配对与还原旧名（内容一致或相似度 ≥50% 才配对，可暂存可搬回）**、**从零开始（`git init` 建仓库 / `git clone` 拉一份 / 最近打开清单）**（见第 5 章第 13～25z 条、第 3 章证据）。仍缺：交互式 rebase 批量改写——属下一步，不要当成已交付。

---

## 5. 下一刀建议

优先级从高到低：

1. **复验桌面写路径界面**：删除工作区后详情清空、面包屑回默认；删除确认弹窗默认焦点、Tab 不逃逸、Enter 直接确认；工作区重名保存提示。需要用户重新授权桌面控制后补截图证据。
2. **新建库后桌面端联调**：桌面通过 REST 访问后端，无需改连接串；需在干净库上确认列表、详情、写路径与重名提示完整可用。
3. **租户切换 UI（已完成）**：登录层/详情头部/空态卡均有"切换租户"入口，预填当前租户、留空回默认租户，空态文案按租户生成；`--ui-selftest` 覆盖五步。剩真实截图证据。
4. **资源标签升级（已完成）**：`TagsJson` 已拆为 `WorkspaceResourceTags`，`?tag=` 可用；REST 契约与桌面 DTO 不变。
5. **桌面资源面板标签筛选（已完成）**：`?tag=` 已接入客户端与界面（输入 + 筛选/清除、空态文案、切换工作区重置），`--ui-resource-filter-selftest` 覆盖四条路径。离线重试与资源详情局部失败仍未做。
6. **资源列表数据库分页下推（已完成）**：过滤、计数、排序、分页均已下推，新增排序白名单与非法值回退；HTTP 与单测覆盖。
7. **工作区列表分页下推（已完成）**：计数、排序、分页下推；与资源列表共用 `SortingWhitelist`，非法排序字段统一回退名称升序；Application 新增分页/降序/回退用例。
8. **桌面资源列表分页（已完成）**：页大小 20，翻页按服务端 `totalCount` 推导页码与末页禁用；筛选/切换工作区回到第 1 页；`--ui-resource-paging-selftest` 覆盖三页路径。
9. **资源关键字搜索（已完成）**：服务端 `?keyword=` 双字段（名称/地址）下推 LIKE，大小写由 `LOWER` 统一；桌面筛选行升级为“关键字 + 标签 + 搜索/清除”，两者可叠加；HTTP 与桌面自检双覆盖。
10. **工作区关键字搜索与桌面工作区分页（已完成）**：`SortingWhitelist` 之外新增共用 `SearchKeyword`；`/api/workspaces?keyword=` 匹配名称与描述；桌面页大小 30、搜索/清除/翻页按钮与回车触发，计数与空态改用服务端 `totalCount`；`--ui-workspace-search-selftest` 六条断言。
11. **桌面列表排序（已完成）**：工作区与资源都能按名称/创建时间/最近修改排序并切换升降序，排序值走服务端白名单；工作区加载加了请求序号，连点时只认最后一次结果；`--ui-sort-selftest` 覆盖八条断言。
12. **桌面本地 Git 仓库只读（已完成）**：左栏可填路径打开本地仓库，展示分支、工作区状态（改动/未跟踪计数）、HEAD 与最近 5 次提交；打开子目录会回填真实仓库根；非仓库、路径不存在、git 缺失均有中文提示；全程只读，不依赖服务端登录。证据见第 3 章。
13. **本地仓库改动清单与提交差异（已完成）**：工作区改动逐文件列出（中文状态标签 + 路径），点提交打开只读浮层看文件清单与 diff（超长截断）；新增 `--local-repo-selftest` 27 条断言与 `--ui-repo-render-selftest` 真窗口渲染自检，后者用 `RenderTargetBitmap` 导出 `docs/evidence/{repo-panel,commit-diff}.png`。顺带修掉三处只在真实渲染里才看得见的裁切缺陷。
14. **本地仓库 diff 行级高亮与只看改动（已完成）**：diff 逐行渲染，新增/删除/hunk/文件头四种样式类走主题 token；提交浮层顶部显示 `1 个文件 · +1 −1`，文件行右侧显示该文件 `+N −M`；勾选“只看改动”隐藏上下文与头信息，summary 同步标注；`--local-repo-selftest` 扩到 42 条，`--ui-repo-render-selftest` 在视觉树里验证样式类真的挂上，并重出两张截图。
15. **本地仓库单文件暂存（已完成，首个写操作）**：改动清单每行带“暂存 / 取消暂存”按钮，只执行 `git add -- <path>` 与 `git restore --staged -- <path>`，只改索引、可反向撤回；路径双重校验；操作后按同一仓库根重读，计数与按钮同步；`--local-repo-selftest` 扩到 51 条，渲染自检点按钮并断言界面翻转 + 出错 `repo-staged.png`。
16. **本地仓库提交已暂存内容（已完成，第二个写操作）**：仓库卡加提交信息输入与“提交”按钮，只执行 `git commit -m`（不带 `-a`/`--amend`/路径）；信息 `Trim` 后非空、≤200 字符、单行；无暂存内容先被 `git diff --cached --quiet` 拦下；成功后清空输入、按同一仓库根重读、状态栏写“已提交 <短哈希>”；`--local-repo-selftest` 扩到 62 条，渲染自检点“提交”并断言首条提交与输入清空，出错 `repo-committed.png`。
17. **本地仓库撤销工作区改动（已完成，首个破坏性操作）**：改动清单行加红字“撤销改动”，只执行 `git restore -- <path>`；对已跟踪文件按 porcelain 第二列开放，未跟踪/忽略/重命名/仅索引改动不显示按钮；执行前 `git diff --quiet -- <path>` 二次确认有改动；必须先过确认框（写明不可恢复），取消保留、确认后重读；`--local-repo-selftest` 扩到 76 条，渲染自检点按钮出确认框并取消，出错 `repo-discard-confirm.png`。
18. **本地仓库全部暂存 / 取消全部暂存（已完成）**：改动清单标题行右侧加“全部暂存 / 取消全部暂存”，只执行 `git add -A` 与 `git restore --staged .`，只动索引、可整体撤回；没有 HEAD 时明确拒绝取消全部暂存；`--local-repo-selftest` 扩到 89 条，渲染自检断言两个按钮与命令。
19. **本地仓库全部撤销工作区改动（已完成，批量破坏性）**：批量行加红字“全部撤销”，只执行 `git restore .`（工作区回索引，已暂存内容与未跟踪文件都不动，不做 `git clean`）；执行前 `git diff --quiet` 判空；必须先过确认框，框内逐条列出受影响文件（>10 条收成“共 N 个”）并写明不可恢复与范围；`--local-repo-selftest` 扩到 103 条，渲染自检断言按钮/命令/确认/取消并出 `repo-discard-all-confirm.png`；顺带修掉三个批量按钮同行被裁切的问题。
20. **本地仓库 diff 行号栏（已完成）**：按 hunk 头推旧/新两侧行号，删除行只显示旧号、新增行只显示新号，文件头与 `\ No newline` 行两列留空；行容器改成 `Grid ColumnDefinitions="34,34,1,*"`，两列右对齐 + 1px 竖线，对齐交给布局而不是空格；顺带修掉“`\ No newline` 打断 hunk 导致后面的 +/− 行丢行号”的真实缺陷；`--local-repo-selftest` 扩到 112 条，渲染自检 35 条并重出 `commit-diff.png`。
21. **本地仓库 hunk 折叠（已完成）**：`@@` 头常驻、正文可折叠，按钮文案“折叠/展开”、折叠后提示 `…已折叠 6 行`、摘要追加“折叠 N 段”；`ApplyDiffFilter` 先算行归属再跳过正文，`\ No newline` 计入正文；行模板列定义改回 `34,34,1,Auto` 并把握手按钮放进正文列最左侧，保住长行横向滚动；`--local-repo-selftest` 扩到 128 条（含多 hunk 隔离 5 条），渲染自检 41 条并新出 `commit-diff-collapsed.png`。
22. **本地仓库全部折叠 / 全部展开（已完成）**：统计行右侧加两个 `ghost` 按钮，一次折起所有有正文的 hunk 或全部还原；重复点击幂等，摘要里的“折叠 N 段”由状态集合推导；没有可折叠段时按钮一起隐藏；`--local-repo-selftest` 扩到 135 条，渲染自检 46 条并新出 `commit-diff-collapse-all.png`。
23. **本地仓库点文件名看工作区差异（已完成，只读）**：改动清单的路径变成可点按钮，弹只读浮层；按文件状态选口径（未跟踪→内容预览 200 行、仅索引改动→`git diff --cached`、其余→`git diff`），副行直接写明口径；复用提交浮层的行号/高亮/折叠/只看改动；空 diff 给明确结论；`--local-repo-selftest` 扩到 148 条，渲染自检 50 条并新出 `repo-working-diff.png`。这一步也为“只提交部分 hunk”铺好了取 diff 的通道。
24. **本地仓库逐段暂存 hunk（已完成，首个“部分提交”写操作）**：工作区差异浮层的每个 hunk 头带“暂存此段”，从 `git diff` 原文抠“文件头 + 该段”拼补丁，走 `git apply --cached --whitespace=nowarn -` 只写索引；成功后重读仓库并把浮层换成最新工作区 diff，已进索引的段消失；提交详情、已暂存差异与预览里不出现该按钮；`--local-repo-selftest` 扩到 157 条，渲染自检 55 条并新出 `commit-diff-stage-hunk.png`。
25. **本地仓库多段勾选批量暂存（已完成）**：hunk 头加勾选框，统计行“暂存选中 N 段”随勾选数与文案联动；执行时按 `HunkIndex` 从大到小逐段 `git apply --cached`，避免后段序号被前段顶偏；成功后重读并重建浮层、勾选复位；`--local-repo-selftest` 扩到 168 条，渲染自检 61 条并新出 `commit-diff-select-hunk.png`。
25b. **本地仓库全选/清空 + 已暂存差异逐段撤回（已完成）**：同一勾选面板按浮层来源切方向（“暂存选中 N 段” / “取消暂存选中 N 段”）；`LocalGitService.UnstageHunk` 用 `git apply --cached --reverse` 只撤索引不动工作区；新增“全选/清空选择”开关与 `CanSelectHunk` 判据；`--local-repo-selftest` 到 185 条、渲染自检 72 条，新出 `commit-diff-unstage-hunk.png`。
25c. **本地仓库行级选择（已完成）**：勾选细化到新增/删除行，界面 `-U3` 读、落盘 `-U0` 写，用绝对行号匹配；行级与段级选择合并重算 hunk 头，合成一份补丁 `git apply --cached --unidiff-zero` 一次应用（原子）；`--local-repo-selftest` 到 200 条、渲染自检 75 条，新出 `commit-diff-select-line.png`。
25d. **本地仓库未跟踪文件入索引与重命名（已完成）**：未跟踪行放开“暂存”（`git add -- <path>`），暂存后 `A `、可撤回 `??`；重命名行只开“取消暂存”，`BuildPathspec` 把新旧路径成对传给 `restore --staged` / `diff -M`，撤回后自然裂成 ` D` + `??`；`PathText` 显示 `新（原 旧）`；`--local-repo-selftest` 到 218 条、渲染自检 85 条，新出 `repo-untracked-staged.png`、`repo-renamed-list.png`、`repo-renamed.png`。
25e. **本地仓库提交间比较（已完成，只读）**：提交行加勾选框（最多两条，FIFO 挤掉最早一条），`ReadComparison` 走 `git diff A..B`，方向按列表位置归一到“旧 → 新”，复用提交详情浮层的文件清单/行号/折叠/只看改动；`ReadCommit` 与对比共用 `ReadNameStatus`/`ReadNumStat`/`ReadDiffText`；`--local-repo-selftest` 到 235 条、渲染自检 95 条，新出 `repo-commit-select.png`、`commit-compare.png`。
25f. **本地仓库按行跳转与当前行（已完成，只读）**：行容器挂 `Tapped` 单选高亮（底色 + 行号强调色加粗），统计行给“跳到行 / 定位 / 取消定位”；`JumpToLine` 优先匹配新行号、退到旧行号，目标在折叠段里自动展开、被“只看改动”挡掉时自动关过滤，命不中就说“不在这段差异里”；当前行按 `GitDiffLine.Number` 在行集合重建后恢位；`--ui-repo-render-selftest` 到 108 条，新出 `commit-diff-jump.png`。
25g. **本地仓库拖拽批量选行（已完成）**：行容器捕获指针，按下时记勾选基线、移动时按“锚点到当前行”区间重算（区间外恢复基线，反向拖/回缩都正确），命中测试用窗口坐标 `InputHitTest` 找落点行，按钮/勾选框上的按下不启动拖拽；`--ui-repo-render-selftest` 到 117 条，新出 `commit-diff-drag-select.png`。
25h. **本地仓库整行替换成组提示（已完成）**：同一 hunk 内“连续删除块 + 紧随连续新增块”算一次替换组（跨过 `\ No newline` 之类的 Meta 行），组内勾选数在 `(0, 总数)` 之间时统计行提示“N 处替换只勾了一部分”并给“勾齐成组”；一键把两侧勾满，落盘仍走行级补丁通道；分组因勾选会回调 `RefreshHunkSelection` 而重建，遍历前必须先拍快照；`--ui-repo-render-selftest` 到 126 条，新出 `commit-diff-pair-hint.png`。
25i. **本地仓库重命名的整文件还原（已完成）**：`git status --porcelain=v1` 对工作区侧改名不做 rename 检测（`Move-Item` 之后只有 ` D` + `??`），所以只处理 `git mv` 的索引侧 `R` 行；“还原旧名”先 `File.Move` 把文件搬回旧名、再 `git restore --staged -- 旧 新` 退索引，任何一步失败都把文件搬回原位；确认框复用撤销那层并换文案；文案必须写生成属性（写字段不发 `PropertyChanged`，界面不刷新，第一版就栽在这）；`--local-repo-selftest` 到 246 条、渲染自检 136 条，新出 `repo-rename-restore-list.png`、`repo-rename-restore-confirm.png`。
25j. **本地仓库从共同祖先起比较（已完成，只读）**：`git diff A..B` 是两次快照直接比，分叉后会把对方的改动一起算进来；勾上“从共同祖先起”后先 `git merge-base` 取基线再比 `基线..新`，标题改成 `A…B（从共同祖先起）`；拿不到祖先直接报错、不退回两点；`--local-repo-selftest` 到 257 条、渲染自检 141 条，新出 `commit-compare-merge-base.png`。
25k. **本地仓库分支切换（已完成，写操作但有边界）**：`git branch` 只列本地分支，下拉出现在分支多于一条时；切换前强制要求工作区干净（`--untracked-files=no` 的 `status` 为空），否则拒绝并回退选中项；走 `git switch`，失败时把 git 原文写进状态栏、界面停在真实分支上；`--local-repo-selftest` 到 266 条、渲染自检 147 条，新出 `repo-branch-switch.png`。
25l. **本地仓库远端清单与只读连接测试（已完成，只读）**：`git remote -v` 出远端名与推拉地址，仓库卡按行显示“名字 / 脱敏地址 / 测试连接”；测试走 `git ls-remote --heads`，只列分支不改引用，子进程强制 `GIT_TERMINAL_PROMPT=0` + `GCM_INTERACTIVE=never`，凭据缺失立刻失败不挂界面；失败分认证 / 主机指纹 / 网络 / 仓库不存在四类，URL 里 `user:token@` 一律脱敏成 `***@`；`--local-repo-selftest` 到 281 条、渲染自检 153 条，新出 `repo-remotes.png`。
25m. **本地仓库抓取远端（已完成，只动远端跟踪分支）**：`git fetch <remote>` 按 refspec 更新 `refs/remotes/*`，不碰本地分支、索引、工作区；不加 `--prune`、不做 `pull`；成功按 stderr 里带 `->` 的行数报“更新 N 个远端分支”，为 0 说“没有新内容”；失败复用四类分类并前缀“抓取失败：”；超时 20s→60s（`RunNetwork` 加超时参数）；界面每行加“抓取”，`IsBusy` 时两个按钮一起禁用；`--local-repo-selftest` 到 294 条、渲染自检 158 条，新出 `repo-fetch.png`。
25n. **本地仓库推送（已完成，写远端但有硬边界）**：`ReadPushStatus` 用 `@{u}` + `rev-list --left-right --count` 算上游与领先/落后；没有上游、落后 > 0、领先 = 0 三种情况分别提示并禁用按钮；`git push` 不带 force、超时 120 秒，失败按“非快进 / 分支保护 / 认证权限 / 其余四类”翻译；点推送先弹确认浮层（写清上游与提交数），确认后才发，成功重读仓库把领先归零；`--local-repo-selftest` 到 319 条、渲染自检 168 条，新出 `repo-push-confirm.png`、`repo-pushed.png`。
25o. **本地仓库拉取（已完成，冲突即回退）**：`fetch` + `merge --no-edit`，从不 rebase；落后才可点、工作区必须干净；冲突时先列 `--diff-filter=U` 文件清单再 `merge --abort`，宁可不留半个合并态；成功区分“快进 / 已生成合并提交”；确认浮层写清合入目标与回退规则；`--local-repo-selftest` 到 342 条、渲染自检 178 条，新出 `repo-pull-confirm.png`、`repo-pulled.png`。
25p. **多行提交信息与改写最后一条提交（已完成，已推送即拒绝）**：标题 + 正文（首行必填 ≤200 字、总长 ≤2000 字、≤40 行），Enter 换行、Ctrl+Enter 提交；`--amend` 空信息走 `--no-edit` 保留原文案、有信息则替换，按钮文案随输入切换；`ReadAmendBlock` 用 `@{u}..HEAD` 计数为 0 判定“已推送”，直接拒绝且不弹确认框；`--local-repo-selftest` 到 375 条、渲染 193 条，新出 `repo-amend-confirm.png`、`repo-amended.png`。
25q. **冲突解决入口（已完成，默认仍回退）**：拉取浮层加“冲突时保留合并现场”，勾了才停在 `MERGE_HEAD`；冲突面板列出路径 + 状态人话 + 查看/用我的/用对方的；三方预览只读（`:1:/:2:/:3:`，超 20000 字截断）；解决 = `checkout --ours/--theirs` + `add` + 复核 U 清单为空；`commit --no-edit` 完成合并、`merge --abort` 放弃（带确认）；冲突期间冲突行与批量暂存/撤销一律不开放。`--local-repo-selftest` 416 条、渲染 206 条，新出 `repo-merge-conflict.png`、`repo-conflict-preview.png`、`repo-merge-completed.png`。
25r. **冲突行级编辑（已完成）**：三方预览浮层下半区是可编辑“解决结果”，最初默认填“我的”整份内容（25s 起改为默认载入带标记的合并文件）；「填入我的 / 填入对方的」一键换成任一侧，改完点“保存并标记已解决”，服务端校验合并中 + 路径在冲突清单里 + 仓库根前缀后才 `File.WriteAllText(UTF-8 无 BOM)` + `git add`，再复核 U 清单为空；编辑器实时报“N 行 · M 字”，见到 `<<<<<<<`/`>>>>>>>` 时追加“还残留冲突标记（保存后这些标记会进提交）”。保存成功后关预览、刷新冲突面板与改动清单，状态栏“已用编辑后的内容解决 a.txt（N 行）”。`--local-repo-selftest` 431 条、渲染 211 条，新出 `repo-conflict-edit.png`、`repo-conflict-edited.png`。
25s. **冲突块逐处选边（已完成）**：编辑器默认载入工作区里带标记的合并文件（`ReadConflictMerged`，超 20 万字截断并提示；文件不存在则回落到“我的”整份），`ParseConflictBlocks` 逐行扫描 `<<<<<<< / ||||||| / ======= / >>>>>>>`，两段式与 diff3 三段式都认，标记残缺的块不计；浮层多一块“冲突块”列表，每处给“我的 / 对方的”首行摘要、行数与「用我的 / 用对方的」，替换时按当前正文重新解析坐标（手改后不错位），选完标记即消失、统计行同步退回普通行数；`--local-repo-selftest` 431 → 451 条、渲染 211 → 216 条，新出 `repo-conflict-blocks.png`。
25t. **冲突块一次全选同一侧（已完成）**：块表头加「全部用我的 / 全部用对方的」，一次把所有 `<<<<<<<` 块替换成同一侧、块外的公共内容逐字节保留（按块位置升序拼回，不重排正文）；没有块时直接提示“正文里没有冲突块可以选边”，不改正文。`--local-repo-selftest` 451 → 460 条（两块的按侧全选、单块全选、无块拒绝、块数与提示），渲染仍 216 条并更新 `repo-conflict-blocks.png`（表头两个按钮）。
25u. **保存前残留标记硬拦（已完成）**：`SaveConflictEdit` 写盘前先 `ParseConflictBlocks` 复核——还有完整冲突块时报“还有 N 处冲突块没选边（正文里残留冲突标记），先选完或手动删掉标记再保存”，有标记但认不出完整块时报“正文里残留冲突标记但认不出完整块，先手动删掉标记再保存”，两种情况都直接 return，不写文件、不 `git add`、不清冲突清单，`HasConflictSaveBlocked`/`ConflictSaveBlockedText` 驱动编辑区下方红条；正文一改干净红条自动收起。统计行从“提醒”升级为“拦下”：`N 行 · M 字 · 还残留 K 处冲突标记，保存会被拦下`。自检 460 → 475 / 216 → 218，另出 `repo-conflict-save-blocked.png`。
25v. **安全强制推送 `--force-with-lease` 单独入口（已完成）**：`GitPushStatus.CanForcePush`（有上游 + 领先>0 + 落后>0，只有真分叉才亮）；服务层 `ForcePush` 三种拒绝——无上游报“没有上游分支，不能强制推送”、本地缺 `refs/remotes/<上游>` 报“先抓取一次（否则没有可校验的基准）”、无独有提交报“没有可以覆盖远端的内容”；放行时只发 `git push --force-with-lease`，**不自动 fetch**（lease 的期望值就是上次抓取时的远端跟踪分支，正好拦住别人在那之后推的提交），永不发裸 `--force`。失败分类新增 `stale info` → “远端在你上次抓取之后又有了新提交，lease 校验不通过，先抓取确认再决定要不要覆盖”。界面在拉取/推送行加红字「安全强制推送」（仅分叉时可点），确认框 500 宽：写明“会用本地历史覆盖远端那 N 个提交”“只走 force-with-lease”“远端那部分提交会从分支上消失（仍可在 reflog 里找回）”，按钮为「取消 / 确认覆盖」。`PushHintText` 分叉时改为“分叉：领先 X · 落后 Y，普通推送会被拒；改写过度时可用安全强制推送”。自检 475 → **497** / 218 → **225**（新增分叉基线、按钮可用性、普通推送仍被拒、确认框文案与取消、强制后远端 head 等于本地 head、无上游拒绝、别人抢先推送后 lease 拦下且远端哈希不变）。
25w. **改写中间提交的信息（reword，已完成，只改信息不动代码）**：提交行第三列加 ghost「改信息」，只对**还没推送到上游**的提交显示（按 `ReadPushStatus().Ahead` 判断，前 N 条才给入口；没有上游一条都不给），浮层 560 宽：显示目标 `短哈希 + 标题`、预填完整原始信息、实时统计“N 行 · M 字”、首行为空即禁点，提示行写清“这是从最新往前的第 N 条提交，改完后面的 N-1 条会被重放到改写后的提交上”。服务层 `RewordCommit` 的拒绝顺序固定：有 `MERGE_HEAD` → 有 `.git/rebase-merge|rebase-apply` → 工作区不干净（`status --porcelain --untracked-files=no` 非空，“改写要在干净的工作区上做”）→ 信息不合法 → 目标不是提交 → 没有上游（判断不了哪些还没推送）→ 目标不在当前分支历史上 → **目标已经在 `<upstream>` 上**（“改写会重写已发布的历史；真要改就得改完再安全强制推送，本工具不替你做这个决定”）→ 不是单父提交（合并提交/根提交都不收）。放行时走 `commit-tree <tree> -p <parent> -m <msg>`：复用原树、复用原作者姓名/邮箱/作者时间（`GIT_AUTHOR_NAME/EMAIL/DATE`），提交者自然记成当前用户；再用 `git rebase --onto <新提交> <目标> <分支>` 把后面的提交重放上去，rebase 失败立刻 `rebase --abort` 回滚并抛“改写失败，已回滚到改写前”。为带环境变量调用，`Run` 拆成 `Run` / `RunWithEnv` / `RunCore`（逐项写 `ProcessStartInfo.Environment`）。自检 497 → **522** 条（列表首条、已推送拒绝、脏工作区拒绝、空标题拒绝、三次拒绝后 HEAD 未动、中间行可点、浮层目标/预填/统计/提示/可确认、置空后禁点、改完浮层关闭、`HEAD~1` 标题已换、提交数不变、`oldHead..HEAD` 无代码差异、作者三元组未变、HEAD 已换、列表已刷新、状态栏文案、仍“领先 3 · 落后 0”、已推送行无入口），渲染 225 → **233** 条，新出 `repo-reword-open.png`、`repo-reword-done.png`。
25x. **工作区侧改名的启发式配对与还原旧名（已完成）**：`git status --porcelain=v1` 对工作区里的改名只报“ D 旧 + ?? 新”，25i 只能覆盖 `git mv` 的索引侧；这一刀在 `Read` 里补了配对：把 ` D` 行用 `git ls-files -s -z -- <删除路径>` 取索引 blob，再把 `??` 行一次性 `git hash-object -- <新路径>` 求内容哈希，**内容完全一致才算同一次改名**（最多 50 对，数量对不上或命令失败就整段放弃，宁可显示成删除 + 未跟踪也不猜），配对后两条合成一条 `重命名  新（原 旧）`，`IsWorktreeRename` 标出来，计数把未跟踪数减掉、改动数保留。这一行同时给「暂存」（`git add -- 旧 新`，git 自己认出改名，刷新后变成索引侧 `R`）和「还原旧名」（`RestoreWorktreeRename`：复核 ` D`/`??` 两条状态都在 → 新文件存在、旧路径空着 → `File.Move` 搬回 → 再查一次 `status` 必须为空；全程不碰索引）。确认框复用撤销那层但换文案：“这次改名还没进索引，索引不会动，文件内容也不动”，`RestoreRenameTip` 让悬停说明也按索引侧/工作区侧分叉。顺带把“取消暂存索引侧改名后裂成 D + ??”的旧行为升级成一条配对行，断言随之改成 `rename-unstage-paired`/`rename-unstage-pair-single`。自检 522 → **546** 条（配对成功、单行、路径与标签、可暂存、无撤销、还原入口、状态计数、内容不同不配对、确认框文案、搬回后旧文件在/新文件没了/清单清空/`git status` 干净、配对行暂存后变 `R `），渲染 233 → **244** 条，新出 `repo-worktree-rename-list.png`、`repo-worktree-rename-confirm.png`。踩坑：第一版标签写“重命名（未入库）”，展示列宽 60 直接截断成“重命名（…”——标签固定列宽只能放三个字，改回「重命名」，靠“暂存 + 还原旧名”按钮组合与悬停说明区分两侧；`CanStage` 改写时误把 `??` 挡掉，连带 `untracked-can-stage`、`batch-unstage-all-stage` 一起挂，改成“`IsWorktreeRename` 或原条件”后才恢复。
25y. **改名同时改内容的配对（已完成，相似度 ≥50%）**：25x 只认“内容完全一致”，可改名时顺手改几行是常事，于是 `PairWorktreeRenames` 加了第二遍：先 `git cat-file -s` 看 blob 大小、再 `git cat-file blob` 取索引内容，工作区文件读文本，两边去掉空行后按行多重集算 `2 × 公共行 ÷ 总行`，**≥50% 就认成同一次改名**并记下 `RenameSimilarity`。边界：只处理文本（含 NUL 视为二进制）、单文件 ≤256KB、拿不到内容就不配；空行不算证据（否则“两个文件都只有一个空行”会假配成 100%）。界面路径与标签不变，相似度写进「还原旧名」的悬停说明与确认框正文：“内容也改过，旧新相似度 67%；这次改名还没进索引，索引不会动”；还原仍然只搬文件、不动内容（改过的内容跟着文件回去），也不碰索引。自检 546 → **552** 条（改 6 行里 1 行 → 配成一条、相似度在 50-100 之间、只出一行、确认框带“相似度”、还原后旧名在且改动内容还在、两条完全不同仍不配），渲染 244 → **250** 条，新出 `repo-worktree-rename-modified.png`、`repo-worktree-rename-modified-confirm.png`。踩坑：第一版把末尾空行也算进多重集，`worktree rename body` 与 `totally different` 因为“都有一行空行”算出 50%，把 old test 的“不得配对”直接配上了；改成只数非空行才回到 0%。
25z. **从零开始：新建本地仓库 / 克隆远端 / 最近打开（已完成，先解决“连仓库都没有”）**：此前所有本地仓库能力都要求用户先手输一个已存在的路径，空机器上第一步就走不通。这一刀补三件事——
服务层：`Clone(parentDirectory, url, folderName, timeoutMs=180000)` 先校验父目录存在、地址非空，目录名留空就 `SuggestFolderName` 从地址末段推（去掉 `.git`，推不出来回 `repo`），目标目录已存在直接拒（不覆盖、不合并），再 `RunNetwork` 跑 `git clone --progress`；失败先 `RedactUrl` 把 `user:token@` 抹成 `***@`，再走 `ClassifyRemoteError` 翻成认证/主机指纹/网络/仓库不存在四类中文；成功后 `rev-parse --is-inside-work-tree` 复核一遍才返回规范化路径。`Init(directory)` 只建一层目录（上一级必须已存在，不递归造树）、已在仓库内直接抛“这里已经是 Git 仓库”、`git init` 后再复核；`IsValidFolderName` 拦住空、>64 字、`\ / : * ? " < > |`。
最近清单：新增 `Services/RecentRepositoryStore.cs`，JSON 存 `%LOCALAPPDATA%\GitDesk\recent-repos.json`（构造可换路径，自检不污染真实文件），上限 10 条、去重忽略大小写、最新在最前、越界截断，读写异常一律吞掉——清单坏了也不能拖垮启动。
界面与 VM：`LoadLocalRepository` 成功分支顺手 `RememberRepository(根)`；新增 `RecentRepositories`（名字 + 父目录 + 打开/移出）、`IsCreatePanelOpen`、`CreateRepositoryParent`（默认 `%USERPROFILE%\source`）、`CreateRepositoryName`（默认 `new-repo`）、`CloneUrl`、`CloneParent`、`CloneFolderName`、`CreateStatusText`、`IsCreatingRepository`；新建与克隆都 `Task.Run` 出去做，成功回填路径并按同一根打开、收起面板，失败只写状态行不动当前仓库。「移出」只删清单条目、磁盘上的仓库不动。
自检：`--local-repo-selftest` 552 → **582** 条（`suggest-name-https/ssh/empty`、`folder-name-slash`、`init-created/init-git-dir/init-again-rejected`、`init-open/init-open-clean/init-open-empty`、`recent-first/recent-has-root/recent-visible`、`clone-dir/clone-file/clone-branch/clone-existing-rejected`、`clone-open/clone-open-branch`、`store-dedupe/store-order/store-cap/store-persisted`、`recent-forget`），克隆源用本地临时仓库路径——同一条 `Clone` 代码路径，但不碰网络握手；渲染自检 250 → **258** 条（`render-create-toggle/panel/parent/button/clone-url/recent-row`、`shot-create-panel`、`render-create-panel-closed`），新出 `repo-create-panel.png`。
踩坑：① 第一版把「新建 / 克隆」塞进路径行第四列，`*` 输入框被压到 240px、最近行名字 190px 直接溢出成两行糊在一起——只有出图才看得出来；改成“`从零开始 / 最近打开` 标签行 + 右侧「收起」按钮”，路径框回原宽，最近行名字 `MaxWidth=150`、父目录 `MaxWidth=160` 且都加 `TextTrimming`，按钮文案随面板开合在「新建 / 克隆」⇄「收起」之间切。② 自检里的 `RecentRepositoryStore` 必须指向临时 json，否则 30 条断言会把一堆临时目录写进用户真实清单；渲染自检末尾还要 `ForgetRecent` 清掉自己造的三条。③ `LoadLocalRepository` 返回 `bool`，不能直接当 `Action<string>` 传，必须 lambda——这是第二次踩。

26. 下一步候选：交互式 rebase 多选改写（reword 已单条落地，批量仍属高风险，需单独设计）、成组提示的“只补删除侧 / 只补新增侧”粒度、配对阈值可调（现在固定 50%，二进制与 >256KB 文件仍不配）；R0 剩余刀次（文件历史 / Blame / 分支管理 / tag / stash / 提交前钩子校验）尚未开工；GUI 复验其余页面（删除后焦点、重名提示）仍依赖桌面控制授权；空租户态是否再补独立“租户选择页”待拍板；六模块 `.abppkg` 包化与 `HttpApi.Client`；搜索输入防抖。

---

## 6. 关键文件索引

```text
src/abp/Modules/Workspace/
├─ MingXin.GitDesk.Workspace.Domain.Shared/
│  ├─ TeamWorkspaceConsts.cs
│  ├─ WorkspaceResourceConsts.cs
│  ├─ WorkspaceResourceType.cs
│  ├─ WorkspaceNameAlreadyExistsException.cs
│  ├─ WorkspaceResourceNameAlreadyExistsException.cs
│  ├─ Permissions/WorkspacePermissions.cs
│  └─ Localization/
│     ├─ WorkspaceLocalizationResource.cs
│     └─ Workspace/{en,zh-Hans}.json
├─ MingXin.GitDesk.Workspace.Domain/
│  ├─ TeamWorkspace.cs
│  ├─ WorkspaceResource.cs
│  ├─ WorkspaceResourceTag.cs
│  └─ Data/WorkspacePermissionDataSeedContributor.cs
├─ MingXin.GitDesk.Workspace.Application.Contracts/
│  ├─ TeamWorkspaceDto.cs
│  ├─ CreateTeamWorkspaceDto.cs
│  ├─ UpdateTeamWorkspaceDto.cs
│  ├─ ITeamWorkspaceAppService.cs
│  ├─ WorkspaceResourceDto.cs
│  ├─ CreateWorkspaceResourceDto.cs
│  ├─ UpdateWorkspaceResourceDto.cs
│  ├─ WorkspaceResourceListInput.cs
│  ├─ TeamWorkspaceListInput.cs              # 工作区列表：关键字 + 分页/排序
│  ├─ IWorkspaceResourceAppService.cs
│  ├─ WorkspaceApplicationContractsModule.cs
│  └─ Permissions/WorkspacePermissionDefinitionProvider.cs
├─ MingXin.GitDesk.Workspace.Application/
│  ├─ TeamWorkspaceAppService.cs            # 名称/描述关键字过滤 + 计数/排序/分页下推
│  ├─ WorkspaceResourceAppService.cs        # 资源与标签同步；筛选/计数/排序/分页下推
│  ├─ SortingWhitelist.cs                   # 两个列表共用的排序字段白名单
│  └─ SearchKeyword.cs                      # 两个列表共用的关键字规范化
├─ MingXin.GitDesk.Workspace.EntityFrameworkCore/
│  ├─ WorkspaceDbContext.cs
│  └─ Migrations/
│     ├─ 20261118033507_InitialWorkspace.cs
│     ├─ 20261118045524_InitialWorkspaceResources.cs
│     ├─ 20261119031500_UniqueWorkspaceName.cs
│     ├─ 20261201090000_UniqueWorkspaceResourceName.cs
│     ├─ 20261202022122_ResourceTags.cs        # 标签拆表 + OPENJSON 回填 + 删列
│     └─ WorkspaceDbContextModelSnapshot.cs
├─ MingXin.GitDesk.Workspace.HttpApi/
│  ├─ TeamWorkspacesController.cs
│  ├─ WorkspaceResourcesController.cs
│  └─ WorkspaceProblemFactory.cs          # 400/409 统一响应体与中文映射

src/abp/MingXin.GitDesk.EntityFrameworkCore/EntityFrameworkCore/
└─ EntityFrameworkCoreGitDeskDbSchemaMigrator.cs   # 注入 ILogger，迁移前打印 applied/pending

src/abp/MingXin.GitDesk.Web/
├─ Program.cs                # WarmUpPermissionsAsync：启动阶段单线程预热权限定义与权限存储
├─ GitDeskWebModule.cs       # 多租户解析链修正（移除 CurrentUser、Header 前置）；最外层 503 兜底中间件；AbpExceptionHttpStatusCodeOptions 409 映射；异常详情仅 Development 下发
├─ appsettings.json          # Database=GitDesk_Dev
└─ appsettings.Development.json

src/abp/MingXin.GitDesk.DbMigrator/appsettings.json   # Database=GitDesk_Dev

src/modules/Desk/MingXin.GitDesk.Desktop/
├─ Services/GitDeskApiClient.cs    # ApplyHeaders 统一注入 Bearer + __tenant；工作区 keyword/sorting/skip/take；资源 keyword/tag/sorting/skip/take
├─ Services/RecentRepositoryStore.cs  # 最近打开的仓库清单：JSON 存 %LOCALAPPDATA%\GitDesk\recent-repos.json，上限 10 条、去重忽略大小写、读写异常吞掉
├─ Services/LocalGitService.cs      # 本地仓库只读采样（rev-parse / log / status / show）+ 单文件索引操作（add / restore --staged，路径校验）+ 全部暂存（add -A）/ 取消全部暂存（先验 HEAD 再 restore --staged .）+ 提交已暂存内容（CommitStaged：信息校验 → diff --cached --quiet 判空 → commit -m → rev-parse --short HEAD）+ 撤销工作区改动（DiscardPath：diff --quiet 判空 → restore --）+ 全部撤销（DiscardAll：diff --quiet 判空 → restore .）；diff 行分类与 --numstat 统计 + 旧/新两列行号（ParseDiff 解析 @@ 头推号，\ No newline 不打断 hunk）；ReadWorkingDiff（工作区/索引 diff、未跟踪预览）+ StageHunk（抠单段补丁 → apply --cached）；中文标签，10s 超时；UnstageHunk（`git apply --cached --reverse`，只撤索引）+ ApplyLines/BuildLinePatch（`-U0` 行级补丁，`--unidiff-zero`）；GitDiffSelection；未跟踪可暂存（add -- path）；重命名带 OriginalPath/IsRename/PathText，BuildPathspec 成对传路径，UnstagePath/ReadWorkingDiff 加 -M，只开取消暂存；ReadComparison（diff A..B，-M）+ ReadNameStatus/ReadNumStat/ReadDiffText 共用解析；Clone（父目录/地址/目录名三重校验 → clone --progress → 失败脱敏+四类翻译 → rev-parse 复核）/ Init（只建一层、已在仓库内即拒、init 后复核）/ SuggestFolderName / IsValidFolderName
├─ ViewModels/RecentRepositoryViewModel.cs # 最近仓库行：Name + ParentText + 打开/移出命令（移出只删清单，不动磁盘）
├─ ViewModels/RepositoryFileViewModel.cs # 改动清单行：标签/路径/PathText（重命名显示“新（原 旧）”） + 暂存/取消暂存/撤销改动命令与显隐（自带 Command，模板不跨层；OpenDiffCommand 只读看差异；撤销只发起请求）
├─ ViewModels/DiffRowViewModel.cs      # diff 行包装：透传行内容与行号 + hunk 序号 + 折叠状态/按钮文案/隐藏提示/IsSelected（勾选）/CanUnstageHunk/CanSelectHunk、StageHunkCommand/CanStageHunk、UnstageHunkCommand、ToggleCommand、IsLineSelected/CanSelectLine；定位：CanLocate/IsCurrent/SelectCommand（select 回调）
├─ ViewModels/MainWindowViewModel.cs   # 登录层租户输入；TenantBadge；EmptyStateHint；SwitchTenant；工作区关键字/分页/排序；ResourceKeyword/ResourceTagFilter/资源排序；资源分页；本地仓库 Open/Refresh/OpenWorkingDiff（点文件名看差异）/StageWorkingHunk（逐段暂存）/UnstageWorkingHunk（逐段撤回）/ApplySelectedHunks（行/段批量，双向）/CollectSelectedLines（行号汇总）/ToggleSelectAllHunks（全选/清空）、改动清单、RepositoryCommitViewModel、提交 diff 浮层、CommitDetailLines/ShowOnlyDiffChanges/ApplyDiffFilter（按 hunk 分组 + 折叠）、CollapseAllHunks/ExpandAllHunks/_collapsibleHunks、ToggleHunk/_collapsedHunks、Stage/Unstage、CommitMessage/RepositoryStagedCount/RepositoryStagedText/CommitStaged、IsDiscardConfirmOpen/DiscardTargetPath/RequestDiscard/ConfirmDiscard/CancelDiscard、StageAllChanges/UnstageAllChanges/ApplyBatchIndexChange、HasDiscardableFiles/IsDiscardAllConfirmOpen/DiscardAllConfirmText/DiscardAllFilesText/RequestDiscardAll/ConfirmDiscardAll/CancelDiscardAll/BuildFileListText；提交行 IsSelected + SelectedCommitCount/CanCompareCommits/CompareCommitsLabel/CompareCommitsCommand/OnCommitSelectionChanged/RefreshCommitSelectionState/ApplyCommitDetail/OpenCommitComparison；按行跳转：SelectDiffRow/CurrentLineText/JumpLineInput/HasCurrentLine/_currentLineNumber/JumpToLine/ClearCurrentLine/FindVisibleLine/ContainsLine/ExpandHunkContaining/DescribeLine/DiffRowLocated；拖拽选行：BeginLineDrag/ApplyLineDragRange/EndLineDrag/_lineDragBaseline
├─ Views/MainWindow.axaml              # 租户输入框 + 状态栏租户位 + 空态/详情头部“切换租户” + 本地仓库路径行/仓库卡/改动清单（批量行 + 暂存/取消暂存/撤销按钮，状态列 68 + PathText）/提交信息行/提交按钮 + 撤销确认浮层 + 批量撤销确认浮层（计数 + 可滚动词框 + 范围说明） + 工作区搜索与排序两行/翻页行 + 资源筛选行 + 只读 diff 浮层（行容器 Grid `34,34,1,Auto`：旧/新行号两列 + 分隔线 + 正文列内折叠按钮/行文本/折叠提示；逐行高亮 + 逐文件统计 + 只看改动 + hunk 单段/全部折叠）；提交行 24,* 勾选 + 底部“对比选中 2 条”；统计行第二行“跳到行/定位/当前 新第 N 行/取消定位”，diff 行加 Classes.current + Tapped + PointerPressed/Moved/Released/CaptureLost，ScrollViewer 命名 CommitDetailScroll
├─ Styles/AppStyles.axaml              # 全局样式；Grid.diffAdded/diffRemoved/diffHunk/diffMeta 及其子 TextBlock 四条 diff 行样式（保留 TextBlock.diff*）+ Grid.diffCurrent（强调浅底，压过红绿底）/ Grid.diffCurrent > TextBlock（行号强调色加粗）
├─ Views/MainWindow.axaml.cs           # OnWorkspaceSearchKeyDown / OnRepositoryPathKeyDown / OnDiffRowTapped（点行定位）/ OnJumpLineKeyDown（回车定位）/ OnDiffRowLocated + BringDiffRowIntoView（按 DataContext 找容器滚进视口）/ OnDiffRowPointerPressed/Moved/Released/CaptureLost + FindInteractiveAncestor/FindDiffRowAt（拖拽选行）
├─ App.axaml.cs                        # WindowReady 回调（仅渲染自检用）
└─ Program.cs                          # --tenant-selftest / --ui-selftest / 五条资源与工作区自检 / --ui-sort-selftest / --local-repo-selftest / --ui-repo-render-selftest

test/MingXin.GitDesk.Domain.Tests/Workspace/
├─ TeamWorkspaceTests.cs
└─ WorkspaceResourceTests.cs

test/MingXin.GitDesk.Application.Tests/Workspace/
├─ WorkspaceApplicationTestModule.cs
├─ TeamWorkspaceAppServiceTests.cs            # 工作区列表分页 / 降序 / 非法排序回退 / 关键字过滤
├─ WorkspaceResourceAppServiceTests.cs
├─ WorkspaceTenantIsolationTests.cs          # 跨租户同名隔离 + 列表隔离
└─ WorkspacePermissionDefinitionTests.cs

test/MingXin.GitDesk.Web.Tests/
├─ GitDeskWebTestBase.cs
├─ GitDeskWebTestModule.cs
└─ Workspace/
   ├─ WorkspaceAuthorizationEndpointTests.cs
   ├─ WorkspaceListEndpointTests.cs          # 工作区列表 ?keyword= 名称/描述/无结果
   ├─ WorkspaceResourceEndpointTests.cs
   ├─ WorkspaceResourceInvalidInputEndpointTests.cs
   ├─ WorkspaceResourceValidationEndpointTests.cs
   └─ WorkspaceValidationEndpointTests.cs

global.json
```

复跑用脚本（`%TEMP%`）：

```text
gitdesk-restart.ps1              # 严格杀进程 → 等端口 → 启动 → 就绪 → 取 token
gitdesk-5xx-verify.ps1           # 正常冒烟 200/201/409/204 + 错误库 503
gitdesk-tenant-e2e.ps1           # A/B 租户同名 201、重复 409、可见性、清理
gitdesk-desktop-tenant-selftest.ps1   # 建租户与工作区 → --tenant-selftest → 清理
gitdesk-ui-selftest.ps1          # 建租户与工作区 → --ui-selftest（切换/回默认）→ 清理
gitdesk-tag-e2e.ps1              # 建 3 资源 → ?tag= 三条查询 → 更新/删除后复核 → 清理
gitdesk-paging-e2e.ps1           # 建 6 资源 → 三页分页 / 降序 / tag+分页 / 非法排序回退 → 清理
```

本轮工作区排序/分页与关键字过滤的 HTTP 验证都用内联 PowerShell 片段（建 5～6 个工作区 → 分页 / 降序 / 非法排序回退 / 关键字命中 → 逐条删除），未单独落脚本。

界面证据与渲染自检：

```text
docs/evidence/repo-panel.png     # 仓库卡：分支/状态/仓库根/改动清单（批量三按钮独占一行 + 每行暂存/撤销）/提交信息行/提交列表
docs/evidence/repo-discard-all-confirm.png # 批量撤销确认框：计数 + 文件清单框 + 范围说明 + 取消/红字全部撤销
docs/evidence/repo-staged.png    # 点击“暂存”后：a.txt 变“取消暂存”，状态栏“已暂存 a.txt”
docs/evidence/repo-committed.png # 点击“提交”后：0 处改动 · 1 个未跟踪，首条 “render commit”，状态栏“已提交 2a2cb43”
docs/evidence/repo-discard-confirm.png # 点“撤销改动”后的确认框：说明不可恢复 + 路径 + 取消/红字撤销
docs/evidence/commit-diff.png    # 提交浮层（展开态）：文件行 +N −M + 统计行 + 只看改动 + 旧/新两列行号 + 分隔线 + 逐行高亮 diff + hunk 行“折叠”按钮 + 关闭
docs/evidence/commit-diff-collapsed.png # 折叠态：hunk 行“展开 @@ … @@ …已折叠 6 行”，正文只留文件头，摘要“折叠 1 段”
docs/evidence/commit-diff-collapse-all.png # 全部折叠：统计行右侧“全部折叠/全部展开”+“只看改动”，diff 只剩文件头与折叠态 hunk 头
docs/evidence/repo-working-diff.png # 点文件名后的只读工作区差异：标题 a.txt + 口径副行 + 文件行 +1 −3 + 折叠/行号/高亮
docs/evidence/commit-diff-stage-hunk.png # 工作区差异浮层：hunk 头“暂存此段 + 折叠 @@ …”，点它只把这一段放进索引
docs/evidence/commit-diff-select-hunk.png # 勾选态：hunk 头勾选框 + “暂存此段”，统计行“暂存选中 1 段”与折叠/展开/只看改动同排
docs/evidence/commit-diff-select-line.png # 行级勾选：左侧统一勾选通道，删除行勾上后统计行“暂存选中 1 行”，行号列整体右移
docs/evidence/commit-diff-unstage-hunk.png # 已暂存差异：hunk 头勾选框 + “取消此段”，统计行“清空选择 / 取消暂存选中 1 段 / 全部折叠 / 全部展开 / 只看改动”
docs/evidence/repo-untracked-staged.png # 未跟踪行点“暂存”：变“新增 / untracked.txt / 取消暂存”，状态栏“已暂存 untracked.txt”
docs/evidence/repo-renamed-list.png # 重命名行：状态“重命名”、路径“a-renamed.txt（原 a.txt）”、只有“取消暂存”
docs/evidence/repo-renamed.png    # 重命名浮层：标题带原路径 + 口径副行 + 文件行 +0 −0 + 只有 similarity/rename from-to
docs/evidence/repo-commit-select.png # 提交行勾选：两条已勾，底部提示行右侧“对比选中 2 条”
docs/evidence/commit-compare.png # 提交间比较：标题“对比 7223143 → 191b8dd” + 口径副行 + 文件行 +1 −3 + 完整 diff（无写入口）
docs/evidence/commit-diff-jump.png # 按行跳转：统计行“跳到行 [1] 定位 当前 新第 1 行 取消定位”，当前行强调底色 + 行号强调色加粗
docs/evidence/commit-diff-drag-select.png # 拖拽选行：b.txt 工作区差异 4 行一次拖过全勾，统计行“暂存选中 4 行”，状态栏“拖拽选中 4 行”，hunk 头与 `\ No newline` 行未勾
docs/evidence/commit-diff-pair-hint.png          # 成组提示：只勾删除行 -two，统计行“1 处替换只勾了一部分” + “勾齐成组”
docs/evidence/repo-rename-restore-list.png # 还原旧名入口：重命名行“a-renamed.txt（原 a.txt）/ 取消暂存 / 还原旧名”
docs/evidence/repo-rename-restore-confirm.png # 还原旧名确认框：标题“还原旧名？” + 正文写明改回旧名并撤掉索引改名 + 按钮“还原旧名”
docs/evidence/commit-compare-merge-base.png # 三点比较：标题“对比 A…B（从共同祖先起）”、副行 merge-base 口径、状态栏“已按共同祖先对比”
docs/evidence/repo-branch-switch.png # 分支切换：分支行“alt｜[alt ▾]｜干净”，提交列表随分支只剩 3 条，状态栏“已切到分支 alt”
docs/evidence/repo-remotes.png # 远端：仓库卡“远端 1 个 · 测试连接只读”，origin + 脱敏地址 + 测试连接 / 抓取，结果“连接正常，可见 1 个分支”
docs/evidence/repo-fetch.png # 抓取：同一行再报“已抓取，更新 1 个远端分支（本地分支与工作区未动）”，改动清单仍只有 1 个未跟踪
docs/evidence/repo-push-confirm.png # 推送确认：浮层“推送到 origin/work？”，背后推送行“领先 1 · 将推送 1 个提交 · 不 force”
docs/evidence/repo-pushed.png # 推送结果：推送行“领先 0 · 没有待推送的提交”按钮置灰，状态栏“已推送 1 个提交到 origin/work”
docs/evidence/repo-pull-confirm.png # 拉取确认：浮层“从 origin/work 拉取？”，背后“领先 0 · 落后 1 · 落后 1 个，先抓取并合并”
docs/evidence/repo-pulled.png # 拉取结果：领先 0 · 落后 0，列表顶部 `remote ff`，状态栏“已拉取 1 个提交（快进）”
docs/evidence/repo-amend-confirm.png # 改写确认：浮层“改写最后一条提交？”，背后多行输入框 + 统计行“标题 13 字 · 正文 1 行”
docs/evidence/repo-amended.png # 改写结果：HEAD `5ea9401 amend subject`、条数不变、领先 1，状态栏“已改写提交 f97fecf → 5ea9401”
docs/evidence/repo-merge-conflict.png # 冲突面板：合并进行中 · 1 个冲突文件（查看 / 用我的 / 用对方的）
docs/evidence/repo-conflict-preview.png # 三方预览：我的 / 共同祖先 / 对方的 三列只读
docs/evidence/repo-conflict-blocks.png # 带标记的合并文件 + “冲突块 第 1 处”两侧摘要与用我的 / 用对方的
docs/evidence/repo-force-push-confirm.png # 分叉时的安全强制推送确认框（force-with-lease，红字风险说明）
docs/evidence/repo-conflict-save-blocked.png # 带标记时保存被拦下：红条 + 统计行 + 冲突清单不变
docs/evidence/repo-conflict-edit.png # 解决结果编辑区：块选对方的之后 1 行 · 23 字、标记已消失
docs/evidence/repo-conflict-edited.png # 手改成 resolved: keep both、保存后冲突清单清零
docs/evidence/repo-merge-completed.png # 合并提交、领先 3，状态栏“已完成合并…”
docs/evidence/repo-reword-open.png # 改写浮层：预填原信息 + 第 2 条提示；已推送行没有“改信息”入口
docs/evidence/repo-reword-done.png # 改完：原哈希换成新哈希、上一条被重放、状态栏“已改写提交…”
docs/evidence/repo-worktree-rename-list.png # 工作区改名配对成一行“重命名 a-moved.txt（原 a.txt）”，给暂存 + 还原旧名
docs/evidence/repo-worktree-rename-confirm.png # 还原旧名确认框：这次改名还没进索引，索引不会动
docs/evidence/repo-worktree-rename-modified.png # 改名同时改内容（相似度 67%）仍配成一行
docs/evidence/repo-worktree-rename-modified-confirm.png # 该行确认框写出“旧新相似度 67%”
docs/evidence/repo-create-panel.png # 从零开始面板：路径行「打开/刷新」+ 标签行「收起」+ 新建仓库 / 克隆 / 状态行 + 最近打开一行
# 生成方式（自带临时仓库，无需服务端登录）
$env:GITDESK_SHOT_DIR='E:\net\GitExtensions_faning\MingXin.GitDesk\docs\evidence'
& <Desktop.exe> --ui-repo-render-selftest
```

### 6.1 第 40～51 刀增量文件

```text
src/modules/Desk/MingXin.GitDesk.Desktop/
├─ Services/LocalGitService.cs                  # 增量：ReadFileHistory（--follow）/ ReadMergePreview 四策略 / ReadStash* / ReadSubmoduleStatus / CheckBranchName / ReadCommitQuery（pickaxe·grep）/ ReadCommitPreflight / RunCommitHooks / ReadUndoCommit / ReadRebase* / StartRebase / ContinueRebase / SkipRebaseCommit / AbortRebase / ReadResetPreflight / ResetToCommit / ResetBackToBackup / CreateBackupRef / ReadBackupRefs / BuildDiagnosticSections / BuildRepositorySummary
├─ Services/RecentRepositoryStore.cs             # 最近仓库清单（GITDESK_RECENT_FILE 可注入）
├─ Services/CommitSearchHistoryStore.cs          # 提交搜索历史：10 条上限、去重、落盘（GITDESK_SEARCH_HISTORY_FILE 可注入）
├─ Services/GitOpenFailure.cs                    # 八态打开失败分类 + BuildSafeDirectoryCommand
├─ Services/DiagnosticLogger.cs                  # 四档日志 + 脱敏（URL 凭据 / 用户目录 / 用户名）+ 20MB×5 轮转
├─ Services/DiagnosticPackage.cs                 # 诊断包 zip：manifest + 逐段 <key>.txt（写前脱敏）
├─ ViewModels/MainWindowViewModel.cs             # 增量：… / 变基与重置 / 诊断包
├─ ViewModels/{BranchRow,StashRow,BlameRow,RecentRepository,CommitSearchHistoryRow,ConflictBlock,ConflictFile,DiagnosticItem}ViewModel.cs
├─ Views/MainWindow.axaml                        # 增量浮层：文件历史 620 / 分支 640 / Stash 680 / blame 760 / 提交搜索 / hook 760 / 撤销 520 / 变基重置 720 / 重置确认 560 / 诊断包 660
└─ Program.cs                                    # 本地自检 909 条 + 渲染自检 388 条 + 证据截图
```

## 25aa. 第 40 刀：单文件历史（git log --follow）

改动清单里点开任一文件差异后，浮层右上角多一个「文件历史」：按这个路径跑 `git log --follow`，浮层列出该文件改过的提交（短哈希 / 日期 / 标题 / 作者），并注明"改名前的提交也会列出来"。只读，不改索引、不改工作区。

- `Services/LocalGitService.cs`：新增 `ReadFileHistory(root, relativePath, maxCount = 50)`，走 `RequireRepositoryRoot` + `ValidateRelativePath`，`git log --follow --max-count=N --date=short --pretty=format:%h%x1f%an%x1f%ad%x1f%s -- <path>`，按 `\u001f` 拆四段组 `GitCommitInfo`；退出码非 0 抛 `Truncate(stderr)`。
- `ViewModels/MainWindowViewModel.cs`：新增 `_diffTargetPath`、`HasFilePathHistory`、`IsFileHistoryOpen`、`FileHistoryTitle`、`FileHistoryHint`、`FileHistoryItems`，命令 `ShowFileHistory` / `CloseFileHistory`；`OpenWorkingDiff` 里对未跟踪文件置空（没有历史可言），`CloseCommitDetail` 统一复位。
- `Views/MainWindow.axaml`：差异浮层右侧按钮组首位加「文件历史」（`IsVisible=HasFilePathHistory`）；新增 620 宽浮层（标题 / 路径 / 条数提示 / 列表 / 说明 / 关闭）。
- `Program.cs`：本地仓库自检 +5 条（非空、短哈希 7 位、`maxCount=1` 生效、`../outside.txt` 被路径校验拦下）；渲染自检 +5 条并出 `repo-file-history.png`。

自检：`dotnet build` 0 error（`b190.txt`）；`--local-repo-selftest` 587 条 RESULT OK（`lr84.txt`）；`--ui-repo-render-selftest` 263 条 RESULT OK（`rr86.txt`）。

踩坑：XAML 注释里写 `git log --follow` 会因连续两个减号触发 AVLN1001，注释里的命令要去掉 `--`。

## 25ab. 第 41 刀：分支新建 / 删除 / 合并

仓库卡分支行右侧加一个「分支」按钮，打开 640 宽面板：上面是"新分支名 + 新建并切过去"，下面逐行列出本地分支，每行给「切过去 / 合并到当前 / 删除 / 强删」；当前分支那一行不显示按钮，只标"当前"。合并与删除都只动本地仓库，不推远端、不改写远端。

- `Services/LocalGitService.cs`：新增 `CreateBranch(root, branch, switchToIt = true)`、`DeleteBranch(root, branch, force = false)`、`MergeBranch(root, branch) → GitMergeResult(Ok, Conflicted, ConflictedFiles, Message)`；私有 `ValidateBranchName`（非空、≤100、不以减号开头、`git check-ref-format --branch` 兜底）、`EnsureCleanWorktree`、`IsBranchMerged`（`git branch --merged HEAD`）、`ReadUnmergedFiles`（`git diff --name-only --diff-filter=U`）。
  - 合并冲突**不 abort**，保留合并现场交给第三十~三十六刀那套冲突面板；只有非冲突失败才 `git merge --abort` 回滚。
  - 删除默认 `-d`（只删已合进当前分支的），未合进来的要走 `-D`；当前所在分支一律拒删。
- `ViewModels/BranchRowViewModel.cs`（新文件，仿 `RecentRepositoryViewModel`）：`Name / IsCurrent / CanAct` + 四个 `RelayCommand`，回调打到 VM。
- `ViewModels/MainWindowViewModel.cs`：`BranchRows`、`IsBranchPanelOpen`、`NewBranchName`、`BranchPanelHint`，命令 `ToggleBranchPanel` / `CloseBranchPanel` / `CreateBranch`，私有 `ReloadBranchList` / `RefreshBranchRows` / `SwitchBranchFromPanel` / `MergeBranchFromPanel` / `DeleteBranchFromPanel` / `ForceDeleteBranchFromPanel` / `DeleteBranchCore` / `ReloadAfterBranchChange`。
- `Views/MainWindow.axaml`：分支行 `ColumnDefinitions` 由 `*,Auto,Auto` 改成 `*,Auto,Auto,Auto` 加「分支」ghost 按钮；新增分支面板浮层（放在文件历史浮层之后、撤销确认之前）。
- `Program.cs`：本地仓库自检 +19 条（面板行/当前锁定、新建、重名、非法名、切回、空合并、删除；另起独立临时仓库验冲突停现场、`-d` 被拒、`-D` 放行、删当前被拒）；渲染自检 +9 条并出 `repo-branch-panel.png`。

自检：`dotnet build` 0 error（`b192.txt`）；`--local-repo-selftest` 600 条 RESULT OK（`lr86.txt`）；`--ui-repo-render-selftest` 272 条 RESULT OK（`rr87.txt`）。

踩坑：面板第一版直接用 `RepositoryBranches`（仓库卡下拉的缓存快照）建行，自检里外部 `git branch -D alt` 删掉的分支仍挂在面板上——首跑就报 `branch-panel-rows expected work actual alt,work`。改成打开面板时先 `ReloadBranchList()` 重读一次。

## 25ac. 第 42 刀：分支起点 / 脏工作区三选一 / 合并策略与预演

补 `BRANCH-02`（新建分支）与 `BRANCH-04`（合并分支）在 PRD 里剩下的细节。

- `Services/LocalGitService.cs`
  - 新增 `enum DirtyWorktreeAction { Refuse, Carry, Stash }`、`enum GitMergeStrategy { Default, FfOnly, NoFf, Squash }`、`record GitBranchCreateResult(Branch, Switched, Stashed, Message)`、`record GitMergePreview(CanFastForward, UpToDate, CommitCount, Files, Conflicts, Message)`。
  - `CreateBranch` 保留原两参重载（内部转调六参），新增 `CreateBranch(root, branch, startPoint, switchToIt, dirtyAction, setUpstream)`：起点先用 `rev-parse --verify --quiet <ref>^{commit}` 验真，走 `switch -c`（远程分支 + 要 upstream 时带 `--track`）或 `branch`；脏工作区 `Refuse` 抛"可以选带上改动或先暂存再切"，`Stash` 走 `stash push --include-untracked`、切完 `stash pop`，pop 冲突只提示不回滚。
  - `MergeBranch` 保留两参重载，新增带策略与合并信息版本：`--ff-only` / `--no-ff -m` / `--squash`（squash 后自己 `commit -m` 补一条）；冲突照旧停现场不 abort。
  - 新增 `PreviewMerge`：`merge-base --is-ancestor` 判快进、`rev-list --count HEAD..branch` 数提交、`diff --name-only HEAD...branch` 列文件、`merge-tree --write-tree --name-only HEAD <branch>` 算冲突（只读，不碰索引与工作区）；已是最新时单独给"没有要合进来的提交"。
- `ViewModels/MainWindowViewModel.cs`：新增 `BranchStartPoint`、`DirtyActionOptions`(3 项)/`SelectedDirtyAction`、`MergeStrategyOptions`(4 项)/`SelectedMergeStrategy`、`MergeMessage`、`MergeCandidateName`、`IsMergeConfirmOpen`、`MergePreviewText`；`CreateBranch` 改走六参重载；原 `MergeBranchFromPanel` 拆成 `PreviewMergeBranch`（只读预演 → 开确认）与 `ConfirmMerge` / `CancelMerge`，行内「合并到当前」改为先预演。
- `Views/MainWindow.axaml`：分支面板行数 5→7，新建区补「起点」输入框与「改动」三选一下拉，新增「合并策略 / 合并信息」一行，以及 `IsMergeConfirmOpen` 控制的确认区（预演文案 + 「先不合 / 确认合并」）。
- `Program.cs`：本地仓库自检 +25 条（另起独立仓库：起点建分支不切、脏工作区拒绝文案、带走改动、stash 后恢复内容、预演快进/提交数/文件/文案、`--ff-only` 成功且不产生合并提交、`--no-ff` 用自定义合并信息且双父、`--squash` 单条提交、冲突预演、`--ff-only` 被拦且仓库不动）；渲染自检 +12 条并出 `repo-branch-merge-preview.png`。原 `branch-panel-merge-noop` 一条按新流程拆成「预演打开 + 预演文案 + 确认后合并 + 确认区关闭」。

自检：`dotnet build` 0 error（`b200.txt`）；`--local-repo-selftest` 625 条 RESULT OK（`lr89.txt`）；`--ui-repo-render-selftest` 284 条 RESULT OK（`rr89.txt`）。

截图 `repo-branch-merge-preview.png`：面板七行齐（新分支名 + 新建并切过去、起点 watermark、改动选「拒绝：先提交或撤销」、合并策略「默认（能快进就快进）」+ 合并信息）、`render-merge` 行四动作、`work` 行标「当前」、确认区预演文案「已经是最新的：这个分支没有要合进来的提交」与「把 render-merge 合进当前分支？」两按钮，已人工核对像素。

踩坑：① `git merge-tree --write-tree --name-only` 必须给**两个** ref（`HEAD <branch>`），只给一个时 git 直接打 usage、退出码 129，被我的 `ExitCode != 1` 判成"没冲突"，冲突预演静默为空——首跑 `preview-conflicts expected a.txt actual`。② 分支建在 `HEAD~1` 时合并方向是"落后"，`--is-ancestor HEAD <branch>` 为假，第一版会报"要生成合并提交：0 个提交"，实际 git 会说 Already up to date；补 `UpToDate` 分支单独出文案。③ 自检里 `git commit -am carried` 在没有待提交内容时会失败，脏工作区验证完只需 `checkout --` 丢弃再切回，不要顺手补提交。

## 25ad. 第 43 刀：BRANCH-02 / BRANCH-04 收口（切不切、上游、远程起点、名字实时校验、子模块、可删提示）

这两条 P0 前面各差一口气，本刀把它们补到整条可判绿。

- `Services/LocalGitService.cs`
  - 新增 `ReadRemoteBranchRefs(root)`：`for-each-ref refs/remotes --format=%(refname:short)`，剔掉 `*/HEAD`，给"从远程分支起"当起点候选（只读）。
  - 新增 `CheckBranchName(path, name)`：复用 `ValidateBranchName`（长度、减号开头、`check-ref-format --branch`）再加本地重名判断，但不抛异常，空串表示能用——输入框要边打边提示，不能靠抛异常。
  - 新增 `ReadSubmoduleStatus(root)`：`git submodule status`，没有子模块返回空列表，失败也返回空（不让子模块探测挡住切分支）。
- `ViewModels/MainWindowViewModel.cs`
  - 分支面板新增 `BranchStartPointOptions`（本地分支 + 远程跟踪分支）、`SwitchToNewBranch`（默认 true）、`SetUpstreamAfterCreate`、`NewBranchNameHint`、`SubmoduleStatusText`。
  - `partial void OnNewBranchNameChanged` 里调 `CheckBranchName`，边打边出提示；`CreateBranch` 改走这两个开关（不再靠"起点含斜杠"猜 upstream）。
  - 面板打开时 `ReloadBranchStartPoints()`；建完分支也重读一次候选。
  - `ReloadAfterBranchChange` 顺手读子模块状态，有就写进面板；`ConfirmMerge` 合成功后追加"可以在下面删掉 <branch>"。
- `Views/MainWindow.axaml`：起点由 TextBox 换成可编辑 ComboBox（`IsEditable` + `PlaceholderText`），新建区加"建完直接切过去 / 把上游设成起点"两个勾选与名字提示（`error` 类，`StringNotEmptyToVis` 控制显隐）；底部说明区改成 StackPanel，下面挂一行子模块状态。
- `Program.cs`：本地自检 +10 条（名字：空/合法/含空格/重名；远程 ref 列表；从 `origin/main` 建分支并 `--track`，用 `rev-parse --abbrev-ref from-remote@{upstream}` 验；子模块：建一个真实子模块仓库报 1 行、普通仓库报 0 行）；渲染自检 +6 条（起点框是 ComboBox 且可编辑、候选含 work、两个勾选状态、名字提示文案与显隐），原 `render-branch-start-box` 从 TextBox 改判 ComboBox，`branch-panel-merge-noop` 从整串相等改成前缀相等并加一条清理提示断言。

自检：`dotnet build` 0 error（`b203.txt`）；`--local-repo-selftest` 635 条 RESULT OK（`lr92.txt`）；`--ui-repo-render-selftest` 290 条 RESULT OK（`rr91.txt`）。截图 `repo-branch-merge-preview.png` 已重出：起点换成带水位线的可编辑下拉、「建完直接切过去」勾上、「把上游设成起点」未勾，其余七行不变。

口径更新：`BRANCH-02`（从当前 HEAD / 指定提交 / 远程分支创建、可设 upstream 与是否切换、名字实时校验、脏工作区三选一且默认不丢改动、切换后刷子模块状态）与 `BRANCH-04`（选目标 → 选策略 → 只读预演 → 执行、冲突停现场不 abort、合并信息可编辑、成功后提示可删已合并分支）均整条达标。P0 由 30/109 变为 **32/109**，`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/32/77（M4 4/5、M2 计入 40 刀的单文件历史为 5/7）。

踩坑：① 改 CSV 时用 `$c[22]` 直接下标替换，把 M22 那行写没了（当时列表里有 24 行，合计在 23），`Import-Csv` 合计只剩 97 才发现；改成先定位行内容再改、写完必须 `Import-Csv` 复核 109/32/77。② `ComboBox` 原来那条 `render-branch-start-box` 断言找的是 `TextBox`，换控件后必须同步改断言，否则不是功能回归也会红。③ 子模块自检要 `git -c protocol.file.allow=always submodule add`，本机默认禁本地路径协议。

## 25ae. 第四十四刀：WORK-02 Stash（存 / 列 / 看差异 / 应用 / 弹出 / 删除）

- 目标：`WORK-02`（P0）——把当前改动存成 stash（可填说明）、列出 stash 并预览差异、apply / pop / drop。规则：apply 冲突保留、pop 成功才删、空 stash 禁止创建。
- `Services/LocalGitService.cs`
  - 新增 `GitStashEntry(int Index, string Ref, string Message, int UntrackedCount = 0)`、`GitStashResult(bool Ok, bool Conflicted, string Message)`。
  - `ReadStashes`：`git stash list --format=%gd%x1f%gs`，按 `\u001f` 拆，解析 `stash@{n}` 的 n，按 Index 升序。
  - `SaveStash`：工作区干净直接抛「工作区是干净的，没有可暂存的改动。」；勾了带上未跟踪就走 `stash push --include-untracked`；存之前先数一遍未跟踪文件（`CountUntrackedFiles`），随结果回传给界面。
  - `ReadStashDiff`：改用 `stash show -p --include-untracked`——不带这个开关时，勾「带上未跟踪文件」存进去的那部分在第三父提交里，预览里看不见，人会以为存空了；老 git 不认这个开关就退回普通 `show -p`。
  - `ApplyStash(index, pop)`：成功文案「已弹出 {ref}（stash 已删除）」/「已应用 {ref}，stash 还留着」；冲突（`CONFLICT` 或 `ReadUnmergedFiles` 非空）返回 `Conflicted=true` 且文案带「stash 没删」。
  - `DropStash(index)`：只删 stash，不动工作区。
- `ViewModels/StashRowViewModel.cs`（新文件）：`Index / Reference / Message` + 看差异 / 应用 / 弹出 / 删除四个命令，都回传 `int`，由 VM 重读列表——避免 `stash@{n}` 的序号漂移打错对象。
- `MainWindowViewModel.cs`：`StashRows`、`IsStashPanelOpen`、`StashMessage`、`StashIncludeUntracked`、`StashHint`、`StashPreviewText`、`HasStashPreview` 与开关 / 关闭 / 保存 / 预览 / 应用 / 弹出 / 删除命令；空仓库提示「先打开一个本地仓库。」，无 stash 的提示里明确「stash 不是备份」；保存成功的提示追加「连带 N 个未跟踪文件」，因为 `stash -u` 会把仓库里所有未跟踪文件一起带走，人得知道被带走了多少。
- `Views/MainWindow.axaml`：仓库卡分支行从 4 列扩到 5 列，加 `StashPanelButton`（"Stash"）；新增 680 宽 Stash 浮层——标题 + 提示、说明输入框 + 「带上未跟踪文件」+「暂存当前改动」、stash 列表（消息 / 引用 / 四个动作）、由 `HasStashPreview` 控制的差异区（等宽、横向不折）、底部说明与关闭。

自检：`dotnet build` 0 error（`b209.txt`）；`--local-repo-selftest` 654 条 RESULT OK（`lr96.txt`，其中 stash 段 19 条）；`--ui-repo-render-selftest` 304 条 RESULT OK（`rr94.txt`，其中 stash 段 14 条）。截图 `repo-stash-panel.png`：提示为「已存成 stash@{0}：On work: 渲染自检（工作区已经干净了，连带 2 个未跟踪文件）」，列表一行带四个动作，预览里两份 `new file` 差异（`stash-render.txt` 与仓库原有的 `untracked.txt`），底部说明与关闭在位。

口径更新：`WORK-02`（存 / 列 / 看差异 / apply / pop / drop，含未跟踪与冲突保留）整条达标。P0 由 32/109 变为 **33/109**，`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/33/76（M8 计入 1 条）。

踩坑：① `HasWorktreeChanges` 原来固定 `--untracked-files=no`，于是"工作区只剩未跟踪文件、又勾了带上未跟踪"会被误判成干净并直接拒绝；改成按开关切换，而切分支那条调用继续走不看的默认值。② `git stash show -p` 默认不显示未跟踪部分（那部分在 stash 的第三父提交里），必须加 `--include-untracked`，否则「存进去了但预览是空的」。③ PowerShell 里 `stash@{0}` 会被当成 script block 解析，命令行验证时必须写成字符串 `"stash@{0}"`。
## 25af. 第四十五刀：M1 REPO-04 最近仓库（时间戳 / 状态补全 / 失效重定位 / 20 条上限）

- 目标：PRD 7.1 `REPO-04`——最近仓库列表要给出名称、路径、最后打开时间、当前分支与同步状态（可异步补全）；路径失效标不可用并提供重新定位；支持从列表移除但不删磁盘内容；同一仓库按真实路径去重；列表长度可配（默认 20）。原实现只有「路径 + 名字 + 移出」，上限写死 10。
- `Services/RecentRepositoryStore.cs`（整体重写，约 270 行）
  - 清单元素从纯字符串换成 `RecentRepositoryRecord(string Path, DateTimeOffset LastOpenedAt)`，老版本写下的字符串数组仍能读（`Parse` 两种形态都试）。
  - `DefaultMaxItems = 20`，`MaxItems` 由静态改为实例属性，构造函数 `(string? filePath = null, int maxItems = DefaultMaxItems)`——静态字段改实例后，`Program.cs` 里写 `RecentRepositoryStore.MaxItems` 会 CS0120，必须改成 `store.MaxItems` / `DefaultMaxItems`。
  - `Canonicalize` 取全路径并 `ResolveLinkTarget(true)` 解符号链接，异常退回原文；`Normalize` 按真实路径 `OrdinalIgnoreCase` 去重再截到上限，同一仓库换个写法不会占两行。
  - 新增 `Replace(oldPath, newPath, openedAt)`：重新定位时把旧记录换掉，不新增一条；`IsAvailable` 只判目录存在。
- `ViewModels/RecentRepositoryViewModel.cs`（重写）：`LastOpenedText`（「最后打开 yyyy-MM-dd HH:mm」/「打开时间未知」）、`IsMissing`、`AvailabilityText`（「不可用：这个路径找不到了」）、`StatusText`、`RelinkCommand`。失效行把 `StatusText` 置空，否则红字和「读状态中…」会叠在一起。
- `MainWindowViewModel.cs`
  - `RelinkRecent`：记下旧路径、把路径填进输入框、状态栏提示改路径后点「打开」；`RememberRepository` 发现 `_pendingRelinkPath` 非空就走 `Replace` 并提示已把旧记录指到新位置。
  - `FillRecentStatuses`：`Task.Run` 读各仓库，`Dispatcher.UIThread.Post` 回填，`_recentStatusToken` 丢弃过期结果（连点刷新不会让旧结果覆盖新结果）。
  - `DescribeRecentRepository` 输出「分支 · 领先 x · 落后 y（或没有上游）· N 处改动（或没有改动）」；新增 public `RefreshRecentStatuses()`，给刷新动作和自检同步用。
- `MainWindow.axaml`：最近仓库行加「最后打开」「状态」「不可用（`error` 类红字）」三行；右侧拆成「重新定位」（仅 `IsMissing` 可见）+「移出」。
- `App.axaml.cs`：认环境变量 `GITDESK_RECENT_FILE`，渲染自检把清单指到临时文件，不再污染真实用户列表。
- `Program.cs`：本地自检 store 段重写并 +16 条（默认上限、可配上限、真实路径去重、可用/失效、时间戳、老格式兼容、Replace 后旧记录消失且新记录排第一，另有循环 25 条验 20 上限）；新增 3 条状态断言（`recent-status-filled` / `recent-status-has-branch` / `recent-status-lastopened`）。渲染自检 +7 条（行数、最后打开、失效可见、失效行状态为空、重新定位按钮、状态回填、截图）。

自检：`dotnet build` 0 error（`b216.txt`）；`--local-repo-selftest` 670 条 RESULT OK（`lr100.txt`）；`--ui-repo-render-selftest` 312 条 RESULT OK（`rr99.txt`）。截图 `repo-recent-list.png`：可用行 `gitdesk-render-e51ba3cae71…` 显示「最后打开 2026-12-10 11:16 / work · 没有上游 · 2 处改动」，失效行 `recent-gone` 显示「打开时间未知 / 不可用：这个路径找不到了」并给出「重新定位 / 移出」。

口径更新：`REPO-04` 整条达标。P0 由 33/109 变为 **34/109**，`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/34/75（M1 变 3/4）。

踩坑：① 在 `DispatcherTimer` 回调里用 `Dispatcher.UIThread.RunJobs()` 等异步回填，进程会静默提前退出——日志停在半途、没有 RESULT、stderr 也空；改成同步方法 `RefreshRecentStatuses()` 后一切正常，异步补全链路仍由后台版本覆盖。② 最近清单第一行不一定是想断言的那一行：`init` 出来的空仓库 HEAD 还没出生，分支名天然是「(未命名分支)」，按 `First(!IsMissing)` 取会拿到它，必须按路径取目标仓库。③ `RecentRepositoryStore.MaxItems` 改成实例属性后，所有静态引用位置都要跟着改，否则 CS0120。

## 25ag. 第四十六刀：M1 REPO-01 打开仓库（向上找 .git / 有效性校验 / 异常分支）

- 目标：PRD 7.1 `REPO-01`——用户选择目录后向上查找 `.git`（含 worktree 的 `.git` 文件形态与 submodule），校验仓库有效性，载入并定位到当前分支 HEAD。规则要求：仅接受绝对路径；支持 UNC 与长路径（>260）；符号链接按真实路径解析但保留用户别名；非 Git 目录提示「不是仓库，是否在此初始化」；权限不足进只读模式并说明原因；`safe.directory` 不匹配给出可复制的修复命令；仓库损坏进诊断入口而不是白屏。
- `Services/LocalGitService.cs`：新增 `GitOpenFailure`（None / EmptyPath / RelativePath / NotFound / NotRepository / PermissionDenied / UnsafeDirectory / Corrupt）与 `GitOpenDiagnosis(Kind, InputPath, RealPath, RootPath, IsBare, IsWorktreeFile, ReadOnly, Message, FixCommand)`（`Ok` = Kind==None）；`Diagnose()` 按「空 → 绝对路径 → 存在性 → 是否 bare / `--show-toplevel` + `FindGitEntry` → 错误分类 → 损坏两道判定 → 可写探针」的顺序给结论；`SummarizeCorruption()` 收 `git fsck` 原文；`BuildSafeDirectoryCommand` 产出可直接复制的 `git config --global --add safe.directory <path>`；`StripLongPathPrefix` 剥 `\\?\`；`ResolveRealPath` 解符号链接；`ProbeWritable` 用 `FileOptions.DeleteOnClose` 写探针，不落文件。
- `MainWindowViewModel.cs`：诊断分流 + 异常条状态 + 四命令（`InitHere` / `CopyFixCommandAsync` / `OpenRepositoryDiagnosis` / `CloseRepositoryDiagnosis`）；`RepositoryOpenIssue`（原因）、`RepositoryOpenIssuePath`（真实路径，独立 mono 行）、`RepositoryFixCommand`、`IsRepositoryReadOnly`、`IsRepositoryDiagnosisOpen`、`RepositoryDiagnosisTitle/Text`；计算属性 `HasRepositoryOpenIssue` / `HasRepositoryOpenIssuePath` / `HasRepositoryFixCommand` / `CanInitHere`（仅 NotRepository）/ `CanOpenDiagnosis`（Corrupt 或读取失败）；状态栏按 Kind 给中文结论（还没填仓库路径 / 只能打开绝对路径 / 这个路径不存在 / 这里不是仓库 / 没有权限读这个目录 / git 因仓库归属拒绝打开 / 仓库数据损坏，已进诊断入口）。
- `MainWindow.axaml`：仓库卡下方异常条（原因 → mono 路径 → 修复命令 → 三个按钮「复制修复命令 / 在这里初始化 / 打开诊断」，`CopyFixCommandButton` / `InitHereButton` / `OpenDiagnosisButton`）+ 720 宽「仓库诊断」浮层（说明「只读不修；要修先备份 .git 目录」+ 可选文本 fsck 原文，双向滚动）。
- `Program.cs`：本地自检 +26 条 `open-*`（空 / 相对 / 不存在 / 非仓库三连 / 长路径 / worktree 文件形态 / 符号链接保留别名 / 损坏四连）；渲染自检 +13 条与两张截图（非 Git 目录异常条无诊断按钮；真损坏仓库有诊断按钮并可开浮层看 fsck 原文）。
- 体验打磨（本轮最后一段）：原因里的路径撕出来单独一行，`RepositoryOpenIssuePath` 用 mono 11px 显示，长路径不再把中文句子按字符硬断；`SummarizeCorruption` 多条 fsck 错误由「；」拼接改为 `\n` 拼接，浮层里一行一条。

自检：`dotnet build` 0 error（`b224.txt`）；`--local-repo-selftest` 696 条 RESULT OK（`lr104.txt`）；`--ui-repo-render-selftest` 327 条 RESULT OK（`rr102.txt`）。截图 `repo-open-issue.png`（异常条「这里不是仓库，往上也没找到 .git。可以在这里新建一个仓库。」+ 独立路径行 + 只有「在这里初始化」）与 `repo-open-diagnosis.png`（720 宽诊断浮层，`error: refs/heads/work: invalid sha1 pointer aaa…` 与 `error: HEAD: invalid sha1 pointer aaa…` 分两行）。

口径更新：`REPO-01` 整条达标。P0 由 34/109 变为 **35/109**，`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/35/74（M1 变 4/4）。

踩坑：① 坏 ref 时 `git show-ref --head` 直接 `fatal: git show-ref: bad ref HEAD (aaa…)` 且 exit=128、**stdout 为空**，所以「从 stdout 找 `… HEAD` 行再 `cat-file -e`」这条判据永远拿不到东西——必须在失败分支里匹配 `bad ref`；同时 `rev-parse --show-toplevel` / `--is-bare-repository` 仍 exit=0，`cat-file -e <40 个 a>` 只是 exit=1，靠它们判不出损坏。② 非 Git 目录不该显示「打开诊断」：没有 git 数据可 fsck，`CanOpenDiagnosis` 只认 Corrupt 与读取失败，断言就按 false 写，不要为了「按钮都在」把语义写错。③ 渲染自检里造损坏仓库要先用 `git rev-parse --abbrev-ref HEAD` 取真实分支名，再把 `.git/refs/heads/<branch>` 写成 40 个 a，写死 `master` 在默认分支不同的仓库上会静默造不出损坏。

## 25ah. 第四十七刀：M2 HIST-07 逐行 blame（只看不改 / 两个忽略开关 / 大文件二次确认）

- 目标：PRD 7.2 `HIST-07`——从差异浮层对当前文件跑逐行 blame，显示每行的行号、短哈希、作者与日期、原文；支持忽略纯空白改动与忽略 `.git-blame-ignore-revs` 列出的提交；大文件先确认再算；点某行跳到那条提交的只读详情；全程只读，不动仓库。
- `Services/LocalGitService.cs`：新增顶层类型 `GitBlameLine(LineNumber, ShortHash, Author, Date, Summary, Content)` 与 `GitBlameResult(Ok, NeedsConfirm, Message, TotalLines, Lines)` + `Fail(message)`；`ReadBlame(repositoryPath, relativePath, ignoreWhitespace, ignoreRevsFile, confirmLarge)` 先 `cat-file -s HEAD:<path>`（失败即「这个文件不在最后一次提交里…」，未提交的新文件不算错）判 >2MB、再 `show HEAD:<path>` + `CountLines` 判 >20000 行，未确认时返回 `NeedsConfirm=true` 与「这个文件有 {size}，逐行 blame 会比较慢（可能几十秒）。确定要算就再点一次。」；然后 `git blame --line-porcelain [-w] [--ignore-revs-file=.git-blame-ignore-revs] HEAD -- <path>` 走新增的 `RunLong(root, 60000, args)`（60 秒上限，别用 10 秒默认值把小文件之外的仓库拖死）；porcelain 解析按「40 位 hex 开新块 + author / author-time / summary + Tab 开头的内容行」逐块读，短哈希取 **8 位**，日期走 `FormatUnixDate`。仓库根上没有 `.git-blame-ignore-revs` 时返回 `Ok=false` 且提示「仓库根上没有 .git-blame-ignore-revs 文件，先把它加进来，或者关掉这个勾选。」——不静默回退成带忽略的成功。
- `ViewModels/BlameRowViewModel.cs`（新文件）：`LineNumber` / `ShortHash` / `Author` / `Date` / `Summary` / `Content` / `SameAsPrevious` / `AuthorLine`（`作者 · 日期`，同提交连续行留空）/ `OpenCommitCommand`（`RelayCommand`，参数就是短哈希）。
- `MainWindowViewModel.cs`：blame 状态区（`IsBlameOpen` / `BlameTitle` / `BlameNote` / `BlameSummary` / `IsBlameBusy` / `IsBlameLargePrompt` / `BlameLargePromptText` / `IgnoreBlameWhitespace` / `IgnoreBlameRevs` + `BlameItems` + `HasBlameRows`）；`ShowBlameAsync` 走 `Task.Run` + `CancellationTokenSource`，结果回填前用 `ReferenceEquals(_blameCts, cts)` 判过期直接丢弃；`ConfirmBlameLarge` / `CancelBlame` / `CloseBlame`；对外同步入口 `LoadBlameSync(bool confirmLarge = false)` 供自检直接驱动（内部同一段 `ApplyBlameResult`，避免在 `DispatcherTimer` 回调里等异步回填——第四十五刀踩过进程静默提前退出的坑）；`DescribeBlameScope` 说明「按最后一次提交算（HEAD）；未提交的改动不在里面。」并按 `Read(root, maxCommits:1).Files` 判这个文件是否脏，脏时补一句「最后几行可能和你眼前看到的不一样」；`OpenBlameCommit(shortHash)` 先 `CloseBlame()` 再 `ReadCommit` + `ApplyCommitDetail`（VM 里没有 `JumpToCommit`，别找它），失败走 `ShowCommitDetailError`。
- `MainWindow.axaml`：差异浮层右列新增「逐行 blame」（`ShowBlameButton`，紧随「文件历史」之前）；新增 760 宽 blame 浮层：标题「逐行 blame」+ 文件名 + 范围说明 → 两个勾选（`IgnoreBlameWhitespaceCheck` / `IgnoreBlameRevsCheck`）+ `N 行 · 基于 HEAD` → 大文件确认区（`ConfirmBlameLargeButton`「仍然计算」）→ 列头（行 / 提交 / 作者 · 日期 / 这一行的内容（HEAD））+ 行列表（`ColumnDefinitions="52,70,176,1,*"`，同提交连续行作者列收起，整行 `DoubleTapped="OnBlameRowDoubleTapped"`）→ 「点某一行会打开那条提交。blame 只看不改，不会动仓库里任何东西。」→ 底部「停止」（算的过程中）/「关闭」。
- `MainWindow.axaml.cs`：`OnBlameRowDoubleTapped`——`sender is Control { DataContext: BlameRowViewModel row }` 就执行 `row.OpenCommitCommand`。
- `Program.cs`：本地自检 +22 条 `blame-*`（两行文件的归属、8 位哈希、内容、作者、日期、`2 行 · 基于 HEAD`、`-w` 生效、ignore-revs 缺失时的提示、写进忽略清单后归属回退到更早提交、文件不在 HEAD 的提示、20005 行大文件先要确认且 `Lines` 为空、确认后 20005 行）；渲染自检 +12 条（入口按钮可见且 Command 已绑、浮层打开、行数、标题 `a.txt`、说明含 HEAD、760 宽 Border、忽略勾选文案、截图、行哈希非空、执行 `OpenCommitCommand` 后 blame 关闭且提交详情打开）。

自检：`dotnet build` 0 error（`b230.txt`）；`--local-repo-selftest` **718 条** RESULT OK（`lr105.txt`）；`--ui-repo-render-selftest` **339 条** RESULT OK（`rr104.txt`）。截图 `repo-blame-panel.png`：760 宽浮层叠在差异浮层上，列头四列齐、三行 `el2a1482 / ba243b7e / el2a1482`，第 1、3 行同提交所以第 3 行作者收起，日期 `2026-12-10` 完整可见，底栏「已算出 3 行 blame」。

口径更新：`HIST-07` 整条达标。P0 由 35/109 变为 **36/109**，`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/36/73（M2 变 6/7）。M2 只剩 HIST-04（提交历史搜索）与提交版本图。

踩坑：① `GitBlameLine` / `GitBlameResult` 必须放**文件顶层**：写进 `LocalGitService` 类里，VM 和 `Program.cs` 用裸类型名会 CS0246（`GitFileStatus` 等邻居都是顶层的，跟着走）。② 首版把作者列宽设 132 并始终显示 `AuthorLine`，出图后日期被截成「GitDesk RenderTester · 2026…」，且同提交的连续行重复刷作者；改成 176 + `IsVisible="{Binding !SameAsPrevious}"` 并补一行列头才扫得动。③ `RunLong` 必须单独给 60 秒：默认 `TimeoutMs=10000` 对 2 万行文件的 blame 会直接超时并返回失败，看起来像「功能没实现」。④ 自检里不要用 `var bigLines` 之类同名局部变量——同方法里已有 `bigLines` 会 CS0128，本轮改成 `blameBigText` 才过编译。

## 25ai. 第四十八刀：M2 HIST-04 提交历史搜索（五维条件 / pickaxe 与 grep / 图简化 / 搜索历史）

- 目标：PRD 7.2 `HIST-04`——按提交信息、作者、日期区间、路径、内容五类条件任意组合过滤提交历史；内容搜索同时给 pickaxe（改动次数）与 grep（改动行文本）两种语义并可切正则；给命中计数与截断提示；搜索在后台可取消；过滤后版本图退化为线性并明确提示「图已简化」；空结果给「清除条件」；最近 10 条搜索条件落盘、点一下回填。
- `Services/LocalGitService.cs`：新增顶层 `GitCommitQuery(Message, Author, Since, Until, Path, Content, UseRegex, Pickaxe)`（`Empty`、`IsEmpty` 为六字段全空、`Describe()` 输出 `信息=… · 作者=… · 自=… · 至=… · 路径=… · pickaxe=…|grep=…`，正则时前缀 `正则:`，无条件时 `（无条件）`）与 `GitCommitQueryResult(Ok, Message, Commits, Total, Truncated)`；`QueryCommits(repositoryPath, query, maxCount = 200, ct)` 拼 `git log -n{limit} --pretty=format:%h%x1f%an%x1f%ad%x1f%s --date=format:%Y-%m-%d %H:%M`，再按条件追加 `--grep=<信息>`、`--author=`、`--since=`/`--until=`、`-S<内容>`（pickaxe）或 `-G<内容>`（grep，非正则再补 `--fixed-strings`）、`-- <path>`；`limit = Math.Clamp(maxCount, 1, 2000)`；走 `RunCancellable(root, args, ct, 120000)`，取消转「搜索已取消。」；命中满上限时 `Truncated=true`，文案「命中至少 {n} 条提交（超过上限，只取最近 {limit} 条）」。日期只认 `DateTime.TryParse`，失败给「{起始/截止}日期格式不对，按 2026-12-10 这样填。」；**空条件在服务层直接拒绝**（「至少填一项条件（信息 / 作者 / 日期 / 路径 / 内容）。」），不靠界面拦。
- `Services/CommitSearchHistoryStore.cs`（新文件，131 行）：默认 10 条，`DefaultPath()` 认 `GITDESK_SEARCH_HISTORY_FILE`；`Add` 先 trim、空忽略、去重后插到最前、裁到上限并立即写盘；读写统一 `UTF8Encoding(false)`，`IOException` / `UnauthorizedAccessException` 一律当空处理（历史丢了不影响搜索）。
- `ViewModels/CommitSearchHistoryRowViewModel.cs`（新文件）：`Text` + `UseCommand`（`RelayCommand`，直接回调 `UseCommitHistory`）。
- `MainWindowViewModel.cs`：HIST-04 状态区（五个输入 + `UseRegex` / `Pickaxe` 两个开关 + 结果文案 / 图提示 / 错误 / busy / applied）+ `CommitSearchHistory` 集合 + `_commitFilterCts` + `_commitFilterRestoreCount`（记住过滤前条数，清条件时按它重建）；`RunCommitFilter` 走 `Task.Run`，回填前 `ReferenceEquals(_commitFilterCts, cts)` 判过期；`ApplyCommitFilterResult` 首次记录还原条数、`ReplaceCommitRows` 平铺结果（过滤态不给「改写」入口）、写「图已简化：结果按线性顺序平铺，不画分支连线。」、把 `query.Describe()` 记进历史；`UseCommitHistory` 按 ` · ` 与首个 `=` 拆回各字段；`ClearCommitFilter` 清六项输入、复位正则/pickaxe、按还原条数重建列表；对外同步入口 `LoadCommitFilterSync()` 供自检直接驱动。
- `MainWindow.axaml`：提交列表面板上方一行工具栏（「搜索提交」+ 结果文案 + 仅过滤态出现的「清除条件」），下面可折叠筛选面板：两行输入（信息 / 作者；起始 / 截止 / 路径）、一行内容输入 + `pickaxe` + `正则` 两个勾选、「搜索提交历史」主按钮 + 忙碌时「停止」+ 错误行、历史区 `WrapPanel` 里每条一个按钮，末尾「图已简化」提示行。
- `Program.cs`：本地自检 +51 条（新建 6 次提交的临时仓库：信息 / 作者 / 路径 / 日期窗口与上下界 / pickaxe 与 grep 的语义差异 / 组合条件 / 空条件拒绝 / 坏日期 / 坏路径 / 上限截断 / `Describe()` 文案 / 历史存储的去重·顺序·上限·落盘·`DefaultPath` / VM 面板开关·结果行数·计数文案·图提示·历史行·回填·空条件报错·清条件回原条数）；渲染自检 +10 条与截图（入口可见且 Command 已绑、面板打开、条件框可见、查询成功、计数文案含「命中」、「图已简化」可见、历史按钮 `pickaxe=render`、截图、清条件后 applied 复位且列表非空）。

自检：`dotnet build` 0 error（`b240.txt`）；`--local-repo-selftest` **769 条** RESULT OK（`lr109.txt`）；`--ui-repo-render-selftest` **349 条** RESULT OK（`rr108.txt`）。截图 `repo-commit-search.png`（106,398 B）：面板展开态，内容框 `render`、`pickaxe` 勾选、`正则` 未勾，工具栏「命中 4 条提交」+「清除条件」，历史区 `pickaxe=render`，下方「图已简化：结果按线性顺序平铺，不画分支连线。」，结果首行 `4ba7a6c remote render conflict`。

口径更新：`HIST-04` 整条达标（提交版本图本就在第 41～42 刀的分支/合并画布内）。P0 由 36/109 变为 **37/109**，`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/37/72（M2 变 7/7，M1/M2/M6/M8 全绿）。

踩坑：① `git log -G<text>` 只匹配 diff 里**新增/删除**的行；同一行只是上下移动时 git 会把它当上下文行，重排提交不命中。`-S`（pickaxe）只认这段文字**出现次数变化**。所以要证明两种模式不是一回事，得用「次数不变但文字被替换」的提交（`panelA` → `panelB`）：pickaxe 不命中、grep 命中；拿「换行序」当反例会两边都不命中，断言必红。② 空条件必须在服务层拦：`LoadCommitFilterSync` 绕过了 `RunCommitFilter` 里的界面判断，`GitCommitQuery.Empty` 直接跑出全量历史，看起来像「过滤没生效」。③ 搜索历史默认落到真实用户目录，自检之间会互相污染（上一次留下的行让「历史只有 1 条」永远不成立）；给 VM 构造加可选 `CommitSearchHistoryStore` 注入临时文件，渲染自检则设 `GITDESK_SEARCH_HISTORY_FILE`。④ 渲染断言块前面刚打开过损坏仓库，`RepositoryCommits` 是空的、过滤器必然 `Ok=false`；截图前要重新 `OpenRepositoryFromPath(root)`。⑤ 面板在提交区下方，820 高窗口截不到，`BringIntoView` 对外层 `ScrollViewer` 无效；改成截图时临时 `window.Height = 1180`、拍完还原。⑥ 临时 worktree 清理偶发 `Permission denied`（索引/杀软占住）会让 `RunGit` 抛 `InvalidOperationException` 把整个自检打崩（exit `-532462766`）；清理失败 catch 后走 `DeleteDirectoryBestEffort`，不当断言。
## 25aj. 第四十九刀：M3 COMMIT-05 / 08 / 09 提交工作流收口（hook 校验 / 空提交保护 / 撤销这次提交）

- 目标：PRD 7.3 的三条缺口——`COMMIT-05` 提交前按仓库实际存在的 hook 依次跑 pre-commit、prepare-commit-msg、commit-msg，输出实时展示、失败拦下提交且暂存区与提交信息完整保留、完整日志可复制、超时可配（默认 5 分钟）并可终止、非交互式 hook 需要输入时提示去终端跑；`COMMIT-08` 空提交默认拦住并指到「允许空提交」、冲突未解决不许提交；`COMMIT-09` 「撤销这次提交」先给只读影响说明（含是否已推送、等效命令），确认后 `git reset --soft HEAD~1`，改动留在暂存区。
- `Services/LocalGitService.cs`：新增 4 个顶层 record——`GitCommitPreflight`（`HasHead` / `StagedCount` / `UnstagedCount` / `ConflictPaths` / `StatusText` 一行摘要，形如「已暂存 2 个文件 · 另有 1 个未暂存（只提交已暂存内容）」并可追加「· 当前处于合并中，这次提交会作为合并提交」）、`GitHookStep(Name, DisplayName, Skipped, Ok, ExitCode, Output)`、`GitHookRunResult(Ok, TimedOut, Cancelled, NeedsTerminal, FailureText, LogText, LogPath, TimeoutSeconds, FailedHook, Steps)`（`None(note)` 给「没有需要校验的 hook」）、`GitUndoCommitResult(Ok, WasPushed, Subject, Command, ...)`。
- `CommitStaged(repositoryPath, message, amend = false, allowEmpty = false, skipHooks = false)`：进函数先 `ReadCommitPreflight`，有冲突直接抛（列前 5 个文件名，指到冲突面板）；空索引且非 amend 且未勾允许空提交时抛「没有已暂存的文件，先点“暂存”再提交；确实要留一条空提交，就勾上“允许空提交”。」（amend 场景仍用旧文案，不掺空提交提示）；勾了允许空提交且确实无暂存内容时走 `git commit --allow-empty`；`skipHooks` 时把 `--no-verify` 拼进参数——**设计上是「界面先显式跑 hook + 提交时 --no-verify」**，避免同一 hook 跑两遍、也避免 hook 在无 TTY 下卡死。
- `ReadCommitPreflight`：`status --porcelain` 认 `UU/AA/DD/AU/UA/DU/UD` 为冲突、`diff --cached --name-only` 计暂存、`diff --name-only` 计未暂存、`rev-parse -q --verify MERGE_HEAD` 判合并中、`rev-parse --git-path rebase-merge|rebase-apply` + `Directory.Exists` 判变基中。
- `RunCommitHooks`：用 `git rev-parse --git-path hooks` 取 hooks 目录（尊重用户改过的 `core.hooksPath`），提交信息先落 `.git/GITDESK_COMMIT_MSG`，三步统一走 `git hook run --ignore-missing <name> [-- args]`；缺 hook 记 `Skipped` 并回「— …：仓库里没有这个 hook，跳过」；通过回「✓ … 通过（退出码 0）」；失败回「…没通过（退出码 N），提交被拦下；暂存区和提交信息都还在。」+ 末 400 字输出 + 终端提示；超时回「…超过 N 秒还没结束，已终止…」；取消回「…已被手动终止…」；`TimeoutSeconds` 经 `Math.Clamp(x<=0 ? 300 : x, 5, 3600)`；全过追加「全部 hook 通过，可以提交。」并按时间戳落 `%TEMP%\gitdesk-hook-yyyyMMdd-HHmmss.log`。
- `RunHookProcess`：stdout/stderr 双流重定向 + `OutputDataReceived`/`ErrorDataReceived` 逐行回调（lock 保护 `StringBuilder`），启动后立刻 `StandardInput.Close()`；`WaitForExit(100)` 轮询 + 取消/超时 `Kill(entireProcessTree: true)`；`LooksLikeInteractiveHook` 命中 `not a terminal` / `stdin is not` / `no tty` / `terminal required` / `requires input` / `input()` / `unexpected end of file` 时置 `NeedsTerminal`；`ResolveHookFile` 依次找 `name` / `.exe` / `.cmd` / `.bat` / `.ps1` / `.sh`。
- `ReadUndoCommit` / `UndoLastCommit`：无 HEAD 回「仓库还没有提交，没有可以撤销的对象。」；`Subject` 取 `log -1 --pretty=%h %s`（含 7 位短 hash）；有父提交给 `git reset --soft HEAD~1`，首条提交给 `git update-ref -d HEAD`；`@{u}` + `merge-base --is-ancestor HEAD @{u}` 判是否已推送。
- `MainWindowViewModel.cs`：提交区状态（`AllowEmptyCommit`、`CommitPreflightText` / `CommitPreflightHasConflict`、hook 浮层六件套 + `CommitHookTimeout = 300` + `_commitHookCts`、撤销确认三件套）；命令 `RefreshCommitPreflight`（失败静默，不让它抢错误提示）、`CommitWithChecks`（preflight → 冲突 / 空信息 / 空暂存拦截 → `RunCommitHooksCoreAsync` → `CommitStaged(..., skipHooks: true)` → `LoadLocalRepository`）、`RunCommitHooks`（只跑校验不提交）、`CancelCommitHooks`、`CloseCommitHook`、`CopyCommitHookLog`（走 `desktop.MainWindow?.Clipboard`）、`RequestUndoCommit`（已推送时标题改「撤销已推送的提交？」、按钮改「仍然撤销」、正文说明远端那条还在）、`CancelUndoCommit`、`ConfirmUndoCommit`；hook 输出回调用 `Dispatcher.UIThread.CheckAccess()` + `Post` 保证逐行刷；`LoadLocalRepository` 里清 preflight 并在暂存统计赋值后 `RefreshCommitPreflight()`。
- `MainWindow.axaml`：提交区加 preflight 文本行、统计行 + 「允许空提交」勾选、「提交」改绑 `CommitWithChecks`（ToolTip 说明先跑 hook）、新增「只跑校验｜撤销这次提交（红字）」一行；新增 760 宽 hook 浮层（标题 + 运行中提示 + 摘要 + 260/300 高可选中输出 + 日志路径 + 提示 + 复制日志 / 终止 / 关闭）与 520 宽撤销确认浮层。`MainWindow.axaml.cs` 的 Ctrl+Enter 改调 `CommitWithChecksCommand`。
- `Program.cs`：本地自检 +39 条（临时仓库覆盖 preflight 干净态 / 未暂存计数与文案 / 空提交拦截与放行后提交数 +1 / 撤销只读描述与真撤销后暂存区保留 / 空仓库撤销被拒；hook 三步在无 hook 时全跳过仍算通过 / 通过态逐行回调与「全部 hook 通过」/ 失败态指名 pre-commit 且输出含 `boom-from-hook` / 超时 5 秒被终止且文案含「秒还没结束」/ 撤掉 hook 后照常提交）；渲染自检 +14 条与两张截图（允许空提交勾选可见、提交按钮 Command 已绑、撤销入口可见、preflight 行可见、hook 浮层打开后输出含 `boom-from-hook`、「复制日志」可见、关闭复位、撤销浮层打开且 Hint 含「等效命令」、确认按钮可见、取消复位）。

自检：`dotnet build` 0 error（`b244.txt` / `b245.txt`）；`--local-repo-selftest` **808 条** RESULT OK（`lr111.txt`）；`--ui-repo-render-selftest` **363 条** RESULT OK（`rr109.txt`）。截图 `repo-commit-hook.png`（91,324 B）：760 宽「提交前校验」浮层，摘要行点名 pre-commit 退出码 1 并给出 `boom-from-hook`，输出区三行（`pre-commit-ok` / `boom-from-hook` / commit-msg 跳过），下方日志路径与「失败不了丢东西…超时默认 300 秒」，右下「复制日志 / 关闭」；背景提交区可见「已暂存 0 个文件」、`允许空提交` 勾选、「提交」与「只跑校验 / 撤销这次提交」。截图 `repo-undo-commit.png`（94,666 B）：520 宽「撤销这次提交？」浮层，正文点名 `3659584 Merge remote-tracking branch 'origin/work' into work` 与「等效命令：git reset --soft HEAD~1」，按钮「取消 / 撤销提交」。

口径更新：`COMMIT-05`、`COMMIT-08`、`COMMIT-09` 三条达标，M3 由 5/8 变为 **8/8 全绿**；P0 由 37/109 变为 **40/109**，`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/40/72（M1 / M2 / M3 / M6 / M8 五模块全绿）。

踩坑：① 空提交提示不能一刀切——`CommitStaged` 的「没已暂存」也被 `--amend` 复用，第二十九刀的老断言 `amend-nothing-refused` 认的是原文案，直接把两条路径合并会让改 amend 的场景也提示「允许空提交」，既误导又打红老断言；按 `amend` 分文案即可。② `GitHookRunResult` 没有 `Summary` / `Output` 字段，摘要走 `FailureText`、完整日志走 `LogText`，写断言时最容易顺手写错。③ `GitUndoCommitResult.Subject` 带 7 位短 hash，断言只能用 `EndsWith`。④ hook 脚本用无扩展名的 `pre-commit` + shebang，Windows 上 git 会经 sh 执行；写文件要用 `UTF8Encoding(false)`，带 BOM 时 sh 会把 BOM 当命令首字符报错。⑤ 睡眠型 hook 必须靠 `Kill(entireProcessTree: true)` 收干净，否则 `sleep` 子进程会让 `WaitForExit` 一直等到超时后仍留孤儿进程。⑥ 超时下限夹到 5 秒，断言里直接给 5 秒即可，别给 1 秒——脚本还没起来就超时，测的就不是「超时」而是「没跑」。
## 25ak. 第五十刀：M4 BRANCH-05 / 08 变基与重置（备份点 / 冲突暂停 / 二次确认 / 回到重置前）

- 目标：PRD 7.4 的两条缺口——`BRANCH-05` 变基到目标分支或提交、逐提交重放、冲突暂停并可 continue / skip / abort、开始前自动打备份 ref 且工作区必须干净、已推送分支给强推警告、中止后完整恢复原状态；`BRANCH-08` Reset 支持 soft / mixed / hard、hard 必须二次确认并展示将丢失的文件与提交、强制先打备份 ref、已推送额外警告、操作后可「回到重置前」。
- `Services/LocalGitService.cs`：新增顶层 `GitRebasePreflight(Clean, Branch, Target, TargetShort, CommitCount, Pushed, Text)`、`GitRebaseState(InProgress, Step, Total, ConflictedFiles, CurrentCommit, BackupRef)`（带 `None`、`HasConflict`、`ProgressText`）、`GitRebaseResult(Ok, Conflicted, ConflictedFiles, BackupRef, Message)`、`enum GitResetMode{Soft,Mixed,Hard}`、`GitResetPreflight(Target, TargetShort, Mode, CurrentShort, CommitsLost, LostCommits, FilesTouched, Pushed, BackupRef, Text)`、`GitResetResult(Mode, From, To, BackupRef, Message)`、`GitBackupRef(RefName, ShortName, ShortHash, Subject, CreatedText)`（`Display` 一行给下拉框）。
- 变基链：`ReadRebasePreflight` 判脏工作区 / 无提交可重放 / 已有变基三种硬拦，文案「工作区还有未提交的改动，先提交或 stash 再变基。」「{branch} 上没有要重放到 {short} 的提交。」「已经有一次变基没做完，先继续或中止它。」；`StartRebase` 体检 → `CreateBackupRef("rebase")` → `WriteRebaseBackupMarker` 记备份 ref → `git rebase <target>`，冲突时不抛而是回 `Ok=false` + 冲突文件清单 + 「继续、跳过这个提交或中止」；`ReadRebaseState` 读 `rebase-merge` / `rebase-apply` 现场（`msgnum` / `end` / `done` 计步，`head-name` 取当前提交）；`ContinueRebase` 有冲突时抛「还有 N 个冲突文件没解决…」，无现场抛「当前没有进行中的变基。」；`SkipRebaseCommit` / `AbortRebase` 同口径守卫，中止文案「已中止变基，{branch} 回到变基前的状态。备份点 {short} 还在，确认不要了可以删。」。
- 重置链：`ReadResetPreflight` 用 `rev-list --count <target>..HEAD` 算要丢的提交、`diff --name-only <target> HEAD` 算会动的文件、`ReadPushedState` 判上游、`BackupRef` 给占位名 `refs/gitdesk/backup/reset-<mode>-<时间>`，三种模式的正文分别点明「留在暂存区」「留在工作区」「都会被盖成目标的模样——这 N 个文件的当前改动会丢」；`ResetToCommit` **一律先 `CreateBackupRef("reset-<mode>")`** 再 `git reset --<mode>`，成功文案「软重置 / 混合重置 / 硬重置」+「回到重置前用 {short}」；`ResetBackToBackup` 只认 `refs/gitdesk/` 前缀（否则抛「只能回到 GitDesk 自己打的备份点。」），走 `git reset --hard`；`ReadBackupRefs` / `CreateBackupRef` 生成 `refs/gitdesk/backup/<label>-yyyyMMdd-HHmmss`，无 HEAD 回空串。
- `MainWindowViewModel.cs`：仓库卡新增「变基/重置」面板——目标可编辑下拉（`ReloadRebaseTargets` 合并本地分支、`origin/*` 与 `HEAD~1`）、预演文案、变基状态卡的 12 个命令（`ToggleRebasePanel` / `CloseRebasePanel` / `PreviewRebase` / `StartRebase` / `ContinueRebase` / `SkipRebaseCommit` / `AbortRebase` / `PreviewReset` / `RequestReset` / `ConfirmReset` / `CancelReset` / `ResetBackToBackup`）、重置三档下拉（中文全称）、备份点下拉（`BackupRows`）；`RequestReset` **只在 Hard 或已推送时**弹确认，`CancelReset` 回「已取消这次重置，仓库没有改动。」；`RefreshRebaseState` 挂进 `LoadLocalRepository`，切仓库/切分支后状态卡不残留。
- `MainWindow.axaml`：仓库卡分支行加第六列「变基/重置」按钮（`RebasePanelButton`）；720 宽面板五段——标题 + 预演说明 / 目标下拉 + 「预演变基」/ 状态卡（状态行、冲突行、「开始变基」「继续」（有冲突时禁用）「跳过这个提交」「中止变基」红字）/ 重置行（档位下拉 + 「预演重置」+「重置到目标」）/ 预演行 + 备份点下拉 + 「回到重置前」+「关闭」；另有 560 宽硬重置 / 已推送重置确认浮层（标题点名目标、正文列丢失提交与文件、说明备份点、按钮「先不重置」/ 红底「重置」），叠放顺序保证确认层在面板之上。
- `Program.cs`：本地自检 +66 条——变基主链（体检干净态与 `count`、台账目标 7 位短 hash、坏目标报错、脏工作区拦截文案、真变基后 head / 提交数 / 备份 ref 落 `refs/gitdesk/backup/rebase-`、`ReadBackupRefs` 能列出来）；冲突链（冲突时 `Ok=false` 且列 1 个文件、状态卡 in-progress 与进度、`ContinueRebase` 被拦、重复 `StartRebase` 被拦、解决后 `SkipRebaseCommit` 推进、`AbortRebase` 把 HEAD 还原成中止前的短 hash）；重置链（soft 预演丢 2 条 / 动 1 个文件 / 正文含「留在暂存区」、soft 执行后提交数 1 且改动在暂存区、`ResetBackToBackup` 回 3 条、非 `refs/gitdesk/` 前缀被拒、hard 预演含「都会被盖成」、mixed 执行后暂存 0 条而工作区还在、已推送仓库预演 `Pushed=true` 且正文含「强推」）。渲染自检 +13 条与两张截图（入口按钮 Command 已绑、面板打开、目标下拉可见、预演文案含「重放」、重置确认浮层打开且标题含「硬重置」、正文含「备份点」、取消后 HEAD 未动、关面板复位）。

自检：`dotnet build` 0 error（`b247.txt` / `b248.txt` / `b249.txt` / `b250.txt` / `b251.txt`）；`--local-repo-selftest` **889 条** RESULT OK（`lr112.txt`）；`--ui-repo-render-selftest` **376 条** RESULT OK（`rr111.txt`）。截图 `repo-rebase-panel.png`（81,540 B）：720 宽「变基与重置」叠在仓库卡上，说明行「把 work 上的 1 个提交重放到 ea99225 上；开始前会先打一个备份点。」，目标下拉 `HEAD~1`，状态卡「当前没有进行中的变基」+「开始变基」，下方重置档位 `Soft：改动留在暂存区` 与「备份点（GitDesk 自己打的 ref，只在本地）· 还没有操作过的备份点」，底栏「变基预演：1 个提交」。截图 `repo-reset-confirm.png`（88,872 B）：560 宽确认浮层叠在面板上，标题「硬重置到 ea99225？」，正文点名「回退 1 个提交…这 1 个文件的当前改动会丢」并给出备份 ref 形态 `refs/gitdesk/backup/reset-hard-<时间>`，按钮「先不重置 / 重置」。

口径更新：`BRANCH-05`、`BRANCH-08` 达标，M4 由 4/5 变为 **5/5 全绿**；P0 由 40/109 变为 **41/109**，`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/41/68（顺带修正旧合计行 40+72 与 109 不自洽的三条误差）。M1 / M2 / M3 / M4 / M6 / M8 六模块全绿，下一步转 M5 凭据库、M9 诊断包、M10 设置页。

踩坑：① `git for-each-ref` 的 `%(refname)` 分隔符不能用 `%1f`（输出空串导致字段粘连）也不能用 `%x1f`（原样输出字面文本）；必须在 C# 字符串里嵌 `\u001f` 真字符，`%(creatordate:format:%m-%d %H:%M)` 才生效。② `%(refname:short)` 对 `refs/gitdesk/backup/x` 会短成 `gitdesk/backup/x`，断言只能用 `Contains("rebase-")`，写 `StartsWith` 必红。③ 变基要求工作区干净，但渲染自检跑到这一段时前面的合并/冲突演练已经留下零散改动，预演必然回「先提交或 stash」；截图前先 `git add -A` + `--allow-empty` 收一条提交，否则拍出来的是拦截态而不是重放计划。④ 重置确认只在 Hard 或已推送时弹，拿 Mixed 去测「不弹确认」会被上游已推送状态打红，两种条件要分开造。⑤ `ResetToCommit` 的备份 ref 名带秒级时间戳，同一秒内连做两次 soft / hard 会撞名，断言里别依赖名字唯一。⑥ 自检清理临时仓库偶发「另一个进程占用」，属既有 `DeleteDirectoryBestEffort` 已知噪声，不影响 `RESULT OK`。
## 25al. 第五十一刀：M9 MAINT-01 分级日志与诊断包

PRD 7.9 里 MAINT-01 是维护与修复模块唯一的 P0：本地分级日志（错误/警告/信息/调试）、一键导出诊断包（版本、Git 版本与路径、仓库状态摘要、最近操作、脱敏日志）、导出前展示内容并允许逐项勾选、默认脱敏用户名与远端 URL 凭据与用户目录绝对路径、日志按大小轮转默认 20 MB × 5。

### 落地内容

1. 新增 `Services/DiagnosticLogger.cs`：`GitDeskLogLevel` 四档；`GitDeskRedactor` 三条 `GeneratedRegex`（`scheme://user:pass@` → `scheme://***@`、`[A-Z]:\Users\<name>` → `%USERPROFILE%`、`/home/<name>` → `/home/***`），再把 `Environment.UserName` 按非字母数字边界换成 `***`；`GitDeskLogger` 默认目录 `%LOCALAPPDATA%\GitDesk\logs`（`GITDESK_LOG_DIR` 可覆盖），默认 20 MB × 5 轮转，写入 UTF-8 无 BOM，IO 异常吞掉不影响主流程，`Tail` 跨轮转文件按旧到新拼接。
2. 新增 `Services/DiagnosticPackage.cs`：`DiagnosticSection` + `DiagnosticPackage.Export`，zip 内先是 `manifest.txt`（导出时间、包含项数与“标题→文件名（说明）”清单），再逐项写 `<key>.txt`，写盘前统一过一次 `GitDeskRedactor.Redact`。
3. `LocalGitService` 新增 `BuildDiagnosticSections` 与 `BuildRepositorySummary`：固定五段 `version / git / repository / recent / log`；git 段实跑 `git --version` 与 `git --exec-path`；repository 段给出仓库路径、当前分支、HEAD（`log -1 --date=iso`）、已跟踪改动、未跟踪文件与备份点数量，非仓库与未打开仓库各有独立文案。
4. `MainWindowViewModel` 新增 `_logger` 与诊断面板五属性 + 四命令（开/关/全选/导出），打开仓库时写一条 INFO；导出落到 `%LOCALAPPDATA%\GitDesk\diagnostics\GitDesk-诊断包-yyyyMMdd-HHmmss.zip`，一项都不勾直接拒绝导出。
5. `MainWindow.axaml` 仓库卡分支行从 6 列改 7 列，新增“诊断包”ghost 按钮；浮层 660 宽，逐项 CheckBox 带标题与“说明 · 文件名”，底栏导出/全选/关闭并写明“凭据、用户名、用户目录都会写成 *** 或 %USERPROFILE%；不会上传任何东西”。

### 证据

- 编译：`MingXin.GitDesk.Desktop.csproj` 0 error（`b255.txt`，仅既有 CS8604/MVVMTK0034 警告）。
- 本地自检 `--local-repo-selftest`：`RESULT OK failures=0`，断言结果行 902 条全 True（另有 7 条断言因输出含换行折成多行），本轮新增 `diag-*` 21 条，覆盖四档日志、只取 INFO 的过滤、URL 凭据脱敏（用户名与 token 都不留、host 保留）、用户目录脱敏（`%USERPROFILE%`）、日志文件落盘也已脱敏、写 260 行触发轮转且 `.1` 生成、单文件不超上限、最新行仍在、五段 key 顺序、`git version` 出现、仓库摘要含“已跟踪改动”、最近操作有内容、非仓库路径给“不是 Git 仓库”、zip 六个条目顺序、manifest 含“包含 5 项”、只勾两项时条目为 3、zip 内容同样脱敏。
- 渲染自检 `--ui-repo-render-selftest`：`RESULT OK failures=0`，388 条全绿，新增 13 条覆盖入口按钮有命令、面板打开、五项 key 顺序、`DiagnosticsItemsList` 可见、提示语“共 5 项”、仓库段含“当前分支”、取消勾选后计数为 4、导出后提示“已导出 4 项”、全选回到 5、关闭后面板收起。
- 截图：`docs/evidence/repo-diagnostics.png`（100,836 B）——660 宽浮层里五项依次为版本信息、Git 版本与路径、仓库状态摘要、最近操作、脱敏后的日志，第五项未勾选，日志行显示 `%USERPROFILE%\AppData\Local\Temp\...` 而非真实用户名。

### 已知边界

- 机器名按“排查必需”保留在 version 段，未脱敏；如需更严可后续加开关。
- 诊断包只写本地 zip，不做任何上传，也没有“发送给谁”的入口。
## 25am. 第五十二刀：M5 REMOTE-05 凭据库与 REMOTE-07 网络诊断重试

PRD 7.5 里 M5 还剩两条 P0。REMOTE-05 要求 HTTPS 走系统凭据管理器、支持用户名/口令与个人访问令牌、凭据失效时引导更新、凭据只进系统凭据库不写配置文件不落日志、失败按「认证 / 权限 / 网络 / 证书」分类、同一凭据连续失败 3 次后停止自动重试。REMOTE-07 要求超时与断线给出可执行建议并允许后台重试、任何失败不留锁文件或半完成引用、重试幂等、连续失败可导出诊断包、离线状态明确标注。

### 落地内容

1. 新增 `Services/CredentialStore.cs`：`GitDeskCredentialBackend`（Windows 凭据管理器 / 加密文件）、`GitDeskCredential`（主机 + 用户名 + 令牌/口令 + 秘密，`Display` 与 `KindText` 都不含秘密）、`GitDeskCredentialStore`——目标名前缀 `gitdesk://`，默认目录 `%LOCALAPPDATA%\GitDesk\credentials`（`GITDESK_CRED_DIR` 可覆盖），Windows 走 `advapi32` 的 `CredWriteW/CredReadW/CredDeleteW/CredEnumerateW`（`CredReadW` 读不存在目标返回 `ERROR_NOT_FOUND=1168` 才认定可用），降级后端按 `SHA256(host)` 前 32 位十六进制命名 `*.cred`，内容经 `CryptProtectData/CryptUnprotectData` 加密，非 Windows 退 AES-GCM + 本机 key 文件；`List()` 只回主机与用户名；`NormalizeHost` 兼容 `https://user:tok@host/x.git`、`git@host:repo`、裸主机三种写法。自检与回归用 `GITDESK_CRED_BACKEND=file` 强制降级，避免往真实凭据库写测试口令。`GitDeskCredentialGuard` 管「同一凭据连续失败」计数：`MaxFailuresBeforeStop = 3`，状态落 `%LOCALAPPDATA%\GitDesk\credential-attempts.json`（`GITDESK_CRED_STATE` 可覆盖），成功即清零。
2. 新增 `Services/RemoteDiagnostics.cs`：`GitDeskRemoteFailureKind` 十一类（None / Auth / Permission / Network / Certificate / Proxy / RepositoryMissing / Timeout / Lfs / Rejected / LeaseStale / Unknown）；`GitDeskRemoteDiagnosis` 带一句话原因、可执行建议、能不能重试、是否离线、脱敏后的 git 原文首行，`Summary` 拼成「标题：建议｜原文首行」。判定顺序是超时 → 证书 → 代理 → 权限 → 认证 → LFS → 租约过期 → 非快进被拒 → 网络 → 仓库不存在 → 未知——权限与认证必须排在网络之前（403 的原文里也带 `unable to access`），两类「被拒」必须排在网络之前（推送被拒的原文同样带 `failed to push some refs`）。`FindLeftoverLocks` 只报告不删 `index.lock` / `HEAD.lock` / `config.lock` / `shallow.lock` / `ORIG_HEAD.lock` 与 `refs/**/*.lock`：删别人的锁比留着一个锁更危险。
3. `Services/LocalGitService.cs`：`GitRemoteProbe` / `GitFetchResult` / `GitPushResult` / `GitPullResult` 都带上 `Diagnosis`；测试连接、抓取、推送、安全强制推送、拉取取回五处失败全部改走诊断文案；新增 `FetchRemoteWithRetry`（`attempts` 夹在 1~5、默认 3 次、间隔 600 ms、每次失败记「第 N 次：类别」、`CanRetry=false` 立即停并追加「这一类失败重试没有意义，已停止。」）。
4. `RemoteViewModel` 整文件重写：加「凭据 / 后台重试 / 诊断包」三个命令与 `DiagnosisText`、`CredentialGuardText`、`LockWarningText`、`RetryText` 四组显示属性；`MainWindowViewModel` 接守卫（凭据类失败计数、非凭据类失败视为健康）、`RetryFetchAsync`、`OpenCredentialsForRemote`、`OpenDiagnosticsForRemote`，以及凭据浮层的 `SaveCredential` / `DeleteCredential`（保存后清空秘密输入框、结果行只说主机与用户名）。`MainWindow.axaml` 远端行加「凭据」按钮与诊断行、`CanRetry` 时才出的「后台重试」，外加 620 宽凭据浮层（`CredentialSecretBox` 用 `PasswordChar="●"`）。

### 自检

- 本地自检 `--local-repo-selftest`：`RESULT OK failures=0`，**960 条**（`lr117.txt`）。本轮新增 51 条：凭据后端、保存返回的后端、读回四字段、`Display` 不含秘密、`*.cred` 只有 1 个且文件内不含明文秘密（DPAPI 生效）、`List()` 不含秘密、`Load("HTTPS://github.com/x")` 归一化命中、`NormalizeHost` 三态、删除后读回为 null；守卫 0→2→3 次停手、`Describe` 含「3」、成功清零、新实例读回计数 1、`ResetAll`；分类器十类（Auth / Permission / Network 可重试 / Timeout / Certificate / Proxy / Lfs / RepositoryMissing / Rejected / LeaseStale）+ 成功即 `None` + `Summary` 不含 `tok3n`；锁文件检出 2 个且不删、空路径 0 个；远端指向不存在目录时 `FetchRemoteWithRetry` 只跑 1 次、日志含「已停止」、`Diagnosis.Kind=RepositoryMissing`。
- 渲染自检 `--ui-repo-render-selftest`：`RESULT OK failures=0`，**401 条**（`rr114.txt`），新增 13 条：抓取失败诊断行可见且可重试、「后台重试」与「诊断包」按钮在场、「凭据」按钮能开面板、面板里有「保存到凭据库」、直填主机/用户名/令牌后保存成功、结果行不含令牌明文、秘密输入框已清空、`CredentialBackendText` 说明实际存放位置、删除后提示「已删除」、关面板复位。
- 截图 `docs/evidence/repo-credential-panel.png`（93,561 B）：620 宽「远端凭据」叠在仓库卡上，说明行「口令与令牌只进系统凭据库：不写 git 配置、不写日志、不出现在界面文本里。」，主机 `github.com`、用户名 `wangfaning`、令牌勾选态、「凭据存放：本地加密文件（DPAPI）」、「已保存 github.com 的凭据（个人访问令牌），失败计数已清零。」，底栏「同一凭据连续失败 3 次会自动停下，不再撞账号。」；背景远端行同时呈现「失败：后台重试 / 诊断包」。

### 已知边界

- 非 Windows 的 AES-GCM 后端只是可用性兜底，key 文件与本机绑定但不等于系统凭据库的强度；正式发行只在 Windows 上。
- 后台重试只包 `fetch`（幂等），`push` 仍需人工确认后重发，避免自动重试把「被拒」变成「覆盖」。
- 锁文件只报不删：需要用户确认没有其他 Git 进程在跑，再手工移除。

### 口径更新

`REMOTE-05`、`REMOTE-07` 达标，M5 由 4/6 变为 **6/6 全绿**；P0 由 41/109 变为 **44/109**（M5 两条 P0 + 先前的 M4 已计），`GitDesk-初版P0差距清单-v1.0.csv` 同步为 109/44/65。M1 / M2 / M3 / M4 / M5 / M6 / M8 / M9 八模块全绿，下一步转 M10 设置页（SET-01 Git 路径与版本、SET-03 Git 配置三级编辑、SET-08 确认策略与操作日志）。

### 踩坑

① `Edit` 替换 fetch 失败返回时把文件尾随的 `}` 弄成多余右括号，编译才发现。② `GitDeskLogger.Error` 没有 `(string, Exception)` 两参重载（CS1501），改成把 `ex.Message` 先脱敏再拼字符串。③ axaml 里想用内联 `Style` 让结果文本按错误变红，会连带覆盖 `label` 类样式，改成两个 `TextBlock` 分别绑 `ShowCredentialOk` / `ShowCredentialError`。④ 自检若走真 Windows 凭据库，会给用户机器写测试口令，因此在 `UseWindowsStore()` 里加 `GITDESK_CRED_BACKEND=file` 开关。⑤ 诊断分类的顺序是被真实输出逼出来的：`403` 的原文含 `unable to access`、推送被拒的原文含 `failed to push some refs`，把「权限」「被拒」放到「网络」后面，全部会被误判成网络故障。⑥ 断言里 `x?.CanRetry ?? true ? ...` 的优先级读起来有歧义，加了括号。
## 26. 证据截图清单（第 40～52 刀）

全部由 `--ui-repo-render-selftest` 离屏渲染产出（`GITDESK_SHOT_DIR` 指向 `docs/evidence`），不是系统截图；每张都配同批断言，`RESULT OK failures=0`。

| 截图 | 对应刀 | 看到什么 |
| --- | --- | --- |
| `repo-file-history.png` | 40（25aa） | 620 宽文件历史浮层，`a.txt` 两条提交 |
| `repo-branch-panel.png` | 41（25ab） | 640 宽分支面板，新分支名 + 行内四动作，当前分支标「当前」 |
| `repo-branch-merge-preview.png` | 42/43（25ac/25ad） | 起点可编辑下拉、脏工作区下拉、两勾选、合并策略 + 预演确认区 |
| `repo-stash-panel.png` | 44（25ae） | 680 宽 Stash 浮层，列出一行与预览差异 |
| `repo-create-panel.png` | 45（25af） | 从零开始面板 + 最近仓库可用行与「不可用 / 重新定位」行 |
| `repo-open-issue.png` / `repo-open-diagnosis.png` | 46（25ag） | 非仓库异常条 + 就地初始化；720 宽诊断浮层列 fsck 错误 |
| `repo-blame-panel.png` | 47（25ah） | 760 宽 blame 浮层，四列齐、同提交行作者收起 |
| `repo-commit-search.png` | 48（25ai） | 五维条件面板 + 命中计数 + 搜索历史 + 「图已简化」 |
| `repo-commit-hook.png` / `repo-undo-commit.png` | 49（25aj） | 760 宽 hook 校验浮层（退出码 1 + `boom-from-hook`）；520 宽撤销确认（含等效命令） |
| `repo-rebase-panel.png` / `repo-reset-confirm.png` | 50（25ak） | 720 宽变基重置面板（重放 1 个提交 + 备份点说明）；560 宽硬重置二次确认（丢失清单 + 备份 ref） |
| `repo-diagnostics.png` | 51（25al） | 660 宽诊断包浮层，五项逐项可勾、日志项未勾，路径已写成 `%USERPROFILE%` |
| `repo-credential-panel.png` | 52（25am） | 620 宽「远端凭据」：主机 + 用户名 + 令牌勾选、凭据存放位置、保存成功提示；背景远端行带「后台重试 / 诊断包」 |