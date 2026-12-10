# GitDesk —— 给编码 Agent 的边界说明

本仓库是 GitDesk（Windows 桌面 Git 与多资源工作台）。技术栈：Avalonia 11 + .NET 10 + ABP v10.6.1（DDD 五层 + CQRS + RESTful + EF Core 10 + SQL Server），根命名空间 `MingXin.GitDesk`。

**你是被限权使用的编码 Agent。只做下面三件事，其余一律不动。**

## 一、允许做的三件事

1. **补自检断言**：在 `src/modules/Desk/MingXin.GitDesk.Desktop/Program.cs` 的 `RunLocalRepositorySelfTest` 末尾追加新段（或 `RunRepositoryRenderSelfTest` 追加渲染段）。
2. **起草文档**：写 `docs/` 下的 Markdown，重点是 `G1-Workspace-纵向切片记录.md` 的新小节、证据表行、图说。
3. **读代码做审查**：对指定文件或改动给“阻断项 / 建议 / 漏测”三段式结论，不写盘。

三件事之外（改服务层、改 ViewModel、改 XAML、改项目文件、动数据库、装依赖）都不在授权范围内。

## 二、硬边界（违反即视为失败）

- 禁止修改 `src/modules/**/Services/LocalGitService.cs`、`**/ViewModels/**`、`**/Views/**`、`*.slnx`、`*.csproj`、`global.json`、`**/Migrations/**`、`appsettings*.json`。
- 禁止执行：`git push`、`git commit`、`git reset --hard`、`git rebase`、`git clean`、`git checkout -- .`、删除目录、`npm`/`pip` 安装、`winget`、`curl` 下载。
- 禁止改用户级环境变量、全局 git 配置、`%ProgramData%` 或 `~/.config/opencode` 下的任何东西。
- 禁止把仓库内容、代码片段发往任何外部服务（含 issue、gist、paste）。需要联网先停下来问人。
- 禁止 `--no-verify`、禁止在已推送提交上做改写类操作。

## 三、验证门（每次改完必须自己跑，跑不过就回滚）

```powershell
$env:PATH = 'C:\Program Files\Git\cmd;' + $env:PATH
& 'C:\Program Files\dotnet\dotnet.exe' build MingXin.GitDesk.slnx -v:q
```

```powershell
& 'C:\Program Files\dotnet\dotnet.exe' run --project src/modules/Desk/MingXin.GitDesk.Desktop --no-build -- --local-repo-selftest
```

- 本地仓库自检基线 **552 条全绿**；渲染自检基线 **250 条全绿**。任何一条红，先补回绿再交。
- 渲染自检需要截图目录：`$env:GITDESK_SHOT_DIR = 'E:\net\GitExtensions_faning\MingXin.GitDesk\docs\evidence'`。
- 自检只允许使用临时目录自建仓库，**不得触碰已有仓库和 `GitDesk_Dev` 库**。

## 四、写断言的口径

- 一条断言只证明一件事，命名沿用现有 kebab-case 前缀（`wtrename-`、`rewind-` 之类），不要重排、不要复用别人的名字。
- 前置状态自己造：用 `RunGit` / `RunGitOutput` 建临时仓库和文件，不要依赖机器上现成的仓库。
- 新增后总数只增不改：552 → 553 → 554，逐条可数。
- 反例必须有：不仅要断言“成功路径生效”，还要断言“该被拦住的时候确实拦住了”。

## 五、写文档的口径

- `G1` 只记已发生的事实：改了什么、怎么验的、截图叫什么、踩了什么坑。已修复的坑写清根因，别写成“似乎”。
- 小节编号沿用 `1.`–`25y.` 的序列，新增用下一个序号；不要重排历史小节。
- 图表引用必须指向 `docs/evidence/` 下真实存在的文件名，不许写想象中的截图。

## 六、交付格式

改完先给三段：**改了什么 / 自检结果（条数+是否全绿）/ 还剩什么风险**。然后再给 diff。
“通过”这个词只在你自己跑完整套验证后才允许使用，不要凭代码看起来对就说通过。

## 七、成本与回滚

- 单次任务控制在 10 轮工具调用内；超过就停下来报告卡在哪。
- 每次改动前先 `git status` 记录工作区状态，改坏了用 `git restore <path>` 回滚自己刚写的文件，不要动别人的改动。