---
description: 为本地仓库自检补一条断言（只改 Program.cs 的自检段）
---
为 GitDesk 桌面补一条自检断言。目标：$ARGUMENTS

先读 `src/modules/Desk/MingXin.GitDesk.Desktop/Program.cs` 里 `RunLocalRepositorySelfTest` 的最后 200 行，照最近三条断言的写法复制结构，不要自己发明风格。

硬约束：

- 只允许改 `Program.cs` 中 `RunLocalRepositorySelfTest` 或 `RunRepositoryRenderSelfTest` 的新增段，其余文件一个字都不动。
- 断言必须在临时目录自建仓库里成立，用 `RunGit` / `RunGitOutput` 造前置状态；不得依赖机器上已有的仓库，不得连数据库。
- 命名用现有 kebab-case 前缀；总数从 552 起只增不改，不要重排、不要删已有断言。
- 必须同时覆盖反例：断言“该拦住时确实拦住了”，不能只测成功路径。

跑完验证再说话：

```powershell
$env:PATH = 'C:\Program Files\Git\cmd;' + $env:PATH
& 'C:\Program Files\dotnet\dotnet.exe' build MingXin.GitDesk.slnx -v:q
& 'C:\Program Files\dotnet\dotnet.exe' run --project src/modules/Desk/MingXin.GitDesk.Desktop --no-build -- --local-repo-selftest
```

输出顺序：改了什么（3 行内）→ 自检条数与是否全绿 → 还剩什么风险 → 再给 diff。没跑完不许写“通过”。