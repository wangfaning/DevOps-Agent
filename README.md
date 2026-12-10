# DevOps-Agent

本仓库当前承载 **GitDesk** —— 一个对标 GitExtensions / HexHub / OpenScreen 的 Windows 桌面 Git 客户端，外加配套的 ABP 服务端（团队工作区与资源注册）。所有设计文档（PRD、后端架构基线、开发方案、P0 差距清单、纵向切片记录）都在本仓库根目录与 `MingXin.GitDesk/docs/` 里，代码与文档同仓演进。

## 当前进度

初版口径是《GitDesk 产品需求文档 v0.9.2》里 **109 条 P0 全部达标**。截至第 51 刀：**42 条达标 / 67 条待做**，明细见 [`GitDesk-初版P0差距清单-v1.0.csv`](GitDesk-初版P0差距清单-v1.0.csv)。

已收口模块：

| 模块 | 内容 | 状态 |
| --- | --- | --- |
| M1 仓库打开 | 只读快照、最近仓库、八态打开失败诊断、安全目录提示 | 4/4 |
| M2 历史与差异 | diff（行号固定列、hunk 折叠、行级/单 hunk 暂存）、文件历史、blame、提交搜索 | 7/7 |
| M3 提交工作流 | 勾选行提交、两次提交对比、amend、reword、hook 校验、撤销提交 | 8/8 |
| M4 分支与远端 | 新建/切换/合并/删除、fetch/push/pull（永不 force）、变基与重置（备份点） | 5/5 |
| M6 冲突处理 | 三方预览、行级冲突编辑、冲突块选边、残留标记硬拦 | 4/4 |
| M8 克隆与初始化 | 克隆、`init`、最近仓库 | 1/1 |
| M9 维护与修复 | 四档日志、脱敏、20 MB × 5 轮转、一键诊断包 | 1/1 |

下一步主线：M5 凭据库与认证入口、M10 设置页（SET-01 Git 路径与版本）、M7 改写备份点，之后是 M16～M21 与服务面 M22。

## 目录结构

```text
GitDesk-产品需求文档-v0.9.2.html          # 需求基线（109 条 P0 的唯一口径）
GitDesk-后端架构基线-v1.2.html            # ABP 五层 / 模块划分 / REST 契约
GitDesk-功能开发方案与落地计划-v1.5.html    # 分刀计划与验收方式
GitDesk-初版P0差距清单-v1.0.csv           # 逐模块达标/缺口台账
MingXin.GitDesk/
├─ MingXin.GitDesk.slnx                  # 解决方案（global.json 固定 SDK 10.0.401）
├─ docs/
│  ├─ G1-Workspace-纵向切片记录.md        # 每刀做了什么、证据、已知边界
│  └─ evidence/                          # 渲染自检离屏产出的截图
├─ src/abp/                              # 服务端：Web / DbMigrator / Domain / Application / EFCore / HttpApi
├─ src/abp/Modules/                      # Audit / Identity / License / Policy / Registry / Workspace 六模块
├─ src/modules/Desk/MingXin.GitDesk.Desktop/   # 桌面端（Avalonia 11 + .NET 10）
└─ test/                                 # Domain / Application / EFCore / Web / TestBase
```

## 环境要求

- .NET SDK **10.0.401**（`global.json` 已固定，别的版本会直接拒绝构建）
- Git 2.5x（本机验证过 2.56.1）；桌面端运行时按 PATH 找 `git`，自检时需先把 `C:\Program Files\Git\cmd` 加进 PATH
- Windows 10/11；服务端另需 SQL Server（本地开发用 `GitDesk_Dev` 库）

## 构建与自检

```powershell
# 桌面端
& 'C:\Program Files\dotnet\dotnet.exe' build `
  'MingXin.GitDesk\src\modules\Desk\MingXin.GitDesk.Desktop\MingXin.GitDesk.Desktop.csproj'

# 本地仓库自检（约 9~13 分钟，全部在临时目录里造仓库，不碰真实仓库）
$env:PATH = 'C:\Program Files\Git\cmd;' + $env:PATH
& 'MingXin.GitDesk\src\modules\Desk\MingXin.GitDesk.Desktop\bin\Debug\net10.0\MingXin.GitDesk.Desktop.exe' --local-repo-selftest

# 渲染自检（约 4~5 分钟，离屏渲染并写截图到 docs/evidence）
$env:GITDESK_SHOT_DIR = 'MingXin.GitDesk\docs\evidence'
& 'MingXin.GitDesk\src\modules\Desk\MingXin.GitDesk.Desktop\bin\Debug\net10.0\MingXin.GitDesk.Desktop.exe' --ui-repo-render-selftest
```

当前基线：本地自检 `RESULT OK failures=0`（902 条结果断言，其中 7 条因输出含换行折成多行，CHECK 行计 909）；渲染自检 `RESULT OK failures=0`（388 条）。

自检会用到几个可注入的环境变量，避免污染真实用户目录：`GITDESK_SHOT_DIR`（截图目录）、`GITDESK_RECENT_FILE`（最近仓库清单）、`GITDESK_SEARCH_HISTORY_FILE`（提交搜索历史）、`GITDESK_LOG_DIR`（日志目录，默认 `%LOCALAPPDATA%\GitDesk\logs`）。

另有 `--tenant-selftest`、`--ui-selftest`、`--ui-resource-*-selftest`、`--ui-workspace-search-selftest`、`--ui-sort-selftest` 等入口。

## 几条硬约束

- **不抄代码**：GitExtensions 是 GPL-3.0，只做行为参照；OpenScreen（MIT）保留声明；HexHub 仅行为参照。
- **写操作先定边界**：任何破坏性动作（重置、还原旧名、丢弃改动）先打 `refs/gitdesk/backup/*` 备份点并二次确认；推送永不 force，`--force-with-lease` 是独立入口。
- **凭据不进 URL**：远端地址里不拼 token，凭据走系统凭据管理（M5 待落地）。
- **桌面端只读优先**：读仓库不写 `.git`；写操作都走预检 → 确认 → 执行 → 刷新四步。
- **文档与代码同仓**：每刀收口必须同时更新 G1 记录与 P0 差距清单，且差距清单合计必须等于明细求和。

## 服务端速查

- 就绪探测：`GET /api/abp/application-configuration` 返回 200
- 工作区：`GET/POST api/workspaces`、`GET/PUT/DELETE api/workspaces/{id}`、`GET/POST api/workspaces/{workspaceId}/resources`
- 错误码：`GitDesk.Workspace:DuplicateName`(409)、`DuplicateResourceName`(409)、`InvalidInput`(400)、`ConcurrencyConflict`(409)、`GitDesk.Server:ServiceUnavailable`(503)
- 本地开发连接串与默认管理员口令不写进仓库，按 `appsettings.Development.json` 的本地副本配置