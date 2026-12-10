# G2 · 编码 Agent 协作边界（opencode 单点试用）

## 1. 为什么只试一个

GitHub `agent` 话题按 star 排序的前十名，九成是「技能包 / 提示词方法论」（skills、superpowers、ECC、ponytail），不是能直接跑的东西；真正能改代码的只有 `opencode`、`claude-code` 这一类。GitDesk 的写操作路径已经跑了 38 刀，`LocalGitService` 里每一行都对应一条自检，冒然让多个 agent 并行改，收益不大、回滚成本极高。

结论：**只上 opencode 一个，只干三件不动核心逻辑的活**。平台型（dify / langflow）留给 RCS 侧单独评估，不进 GitDesk。

## 2. 环境实况

| 项 | 值 |
|---|---|
| 版本 | opencode 1.19.6（npm 全局包 `opencode-ai`） |
| 可执行 | `C:\Users\Administrator\AppData\Roaming\npm\node_modules\opencode-ai\bin\opencode.exe` |
| 配置 | `MingXin.GitDesk\opencode.json` |
| 规则 | `MingXin.GitDesk\AGENTS.md` |
| 命令 | `MingXin.GitDesk\.opencode\commands\{selftest,g1,review}.md` |

装的时候遇到一个坑：包在，`bin\` 却是空的，`opencode --version` 直接报找不到 exe。原因是最初那次安装的 postinstall 没把平台二进制拉下来（`opencode-windows-x64` 子包缺失）。重装一次即恢复，`bin\opencode.exe` 有 213MB 是正常体积。

## 3. 三件事，各自怎么验

| 命令 | 干什么 | 允许写哪 | 验收 |
|---|---|---|---|
| `/selftest <一句话>` | 往 `Program.cs` 的自检段追加断言 | 仅 `Program.cs` 自检段 | build 通过 + `--local-repo-selftest` 552→553 全绿 |
| `/g1 <这刀干了什么>` | 起草 G1 新小节 + 证据表 + 图说 + 索引 | 仅 `docs/` | 序号接续、图名真实存在、无编造的坑 |
| `/review <文件或目录>` | 只读审查 | 不写盘 | 三段式：阻断项 / 建议 / 漏测 |

三个命令的模板里都写死了历史事故清单（假成功、唯一索引冲突绕过 catch、XAML 绑不存在的属性、勾选重建集合、工作区改名裂成两条），让它按我们踩过的坑去找，而不是按通用规范泛泛而谈。

## 4. 硬边界与它的实际强度

`AGENTS.md` 定的红线：不改 `LocalGitService.cs`、`ViewModels/**`、`Views/**`、`*.slnx`、`*.csproj`、`Migrations/**`；不 push / commit / reset / rebase / clean / checkout；不装依赖；不改全局环境变量；不外发仓库内容。

`opencode.json` 里落了可执行的兜底：

- `webfetch: deny` —— 断掉外发通道。
- `bash` 黑名单：`git push|commit|reset|rebase|clean|checkout|config|remote`、`rm`、`Remove-Item`、`del`、`rmdir`、`npm`、`winget`、`curl`、`Invoke-WebRequest` 全部 deny。
- `bash` 白名单：`git status/diff/log/show/branch/rev-parse/ls-files/cat-file`、`dotnet build`、`dotnet run` 直接放行，其余一律 ask。
- `reviewer` 子 agent：`edit: deny`，从根上做不了写操作。

**必须说清的局限**：本机装的是 opencode V1，它的 `permission.edit` 只有 allow/ask/deny 三档，**做不到“只允许改某个路径”**。所以路径级约束目前靠两层：`AGENTS.md` 的文字约束 + `edit: ask` 的人工确认。等 V2 可装了再改成路径级 deny，这是明确的欠账，不是已经解决。

配完之后实测了一遍生效情况（`opencode debug agent build|reviewer`），三条已验证：

- 内建 `build` agent 的首条默认规则是全放行（`"permission":"*", "action":"allow"`），但项目规则**追加在规则表末尾**、后匹配者生效 —— deny 列表确实排在最后。
- `build` 的 `webfetch` 已变成 `false`（工具直接摘掉，不是拦在调用时）；`reviewer` 的 `edit` 是 `deny *` 且 `apply_patch: false`，写盘路径物理上关掉了。
- 未收敛项：`websearch` 仍是 `true`，改断言时它仍可能把一句话查询发出去。当前靠“不外发仓库内容”的文字约束兜，下一版要么关掉，要么换成离线检索。

## 5. 验证门（不给它留“我觉得对”的空间）

```powershell
$env:PATH = 'C:\Program Files\Git\cmd;' + $env:PATH
& 'C:\Program Files\dotnet\dotnet.exe' build MingXin.GitDesk.slnx -v:q
& 'C:\Program Files\dotnet\dotnet.exe' run --project src/modules/Desk/MingXin.GitDesk.Desktop --no-build -- --local-repo-selftest
```

基线：本地仓库自检 **552 条全绿**，渲染自检 **250 条全绿**（渲染段要 `$env:GITDESK_SHOT_DIR` 指向 `docs\evidence`）。任何一条红，先补回绿再谈交付。自检只许用临时目录自建仓库，不许碰 `GitDesk_Dev` 库和机器上已有的仓库。

## 6. 成本与回滚

- 单任务限 10 轮工具调用，超了就停，报告卡点，不许无限试。
- 改动前先 `git status` 记状态；只允许 `git restore` 自己刚写的文件。
- 它写的断言若与既有断言冲突，优先删它的，不改既有断言。

## 7. 还没做（明确留白）

1. 没接任何 provider 的 API key —— 第一次真正跑要自己登录或配 key，配之前它只能看不能跑。
2. 没上 GitLab/GitHub MCP、没给 push 权限 —— 推送仍在人工手里。
3. 没引入 superpowers / ECC / ponytail 任何整包 —— 只把「最小改动、先测量再优化」的口径抄进 `AGENTS.md`，避免多套规则打架。
4. 没做多 agent 并行 —— 单会话单任务，先看一轮质量再说。