# FIX020. git 提交信息经命令行字符串传递被危险字符校验拒绝

- 状态：completed
- 日期：2026-12-28
- 关联：[ADR 0259](../adr/architecture/0259-git-data-arguments-via-argv.md)、`GitCommandRunner.cs`、`GitToolHandlers.cs`、`CommitCommand.cs`、`GitCommandCatalog.cs`、`GitRunner.cs`

## 现象

`git_commit` 工具提交多行提交信息（例如带 `Co-Authored-By: Claude Opus 4.5 <noreply@anthropic.com>` footer）时，提交未产生且报错：

```
参数包含危险字符 '<' (U+003C)，可能导致命令注入。... 如需允许该字符，请设置 SkipArgumentValidation=true。
```

`/commit` 与 `jcc-tool-git.exe git_commit` 同样把消息手工拼进 `commit -m "<message>"`，引号、结尾反斜杠等字符存在转义损坏风险。

## 根因

`GitToolHandlers.GitCommitAsync` / `CommitCommand` / `GitCommandCatalog` 把提交信息拼成命令字符串，经 `ProcessStartInfo.Arguments` 启动 git；`ProcessStartInfoBuilder` 的 `CommandArgumentValidator` 按 shell 元字符黑名单拒绝换行与 `<>`。消息本身是数据而非命令语法，拼字符串的传参方式既产生误拦也无法正确转义全部字符。

## 修复

- `IGitCommandRunner` 新增 `ExecuteArgvAsync(IReadOnlyList<string>)`；`GitCommandRunner` 用 `ProcessOptions.ArgumentList` + `SkipArgumentValidation=true` 实现，选项位固定、数据只放值位（ADR 0259）。
- `GitToolHandlers.GitCommitAsync` 改传 `["commit", "-m", message]`（可选 `--allow-empty`），删除手工引号转义。
- `CommitCommand.CommitAndReportAsync` 改传同一 argv 列表。
- `jcc-tool-git.exe` 的 `GitCommandCatalog` 全部工具改为输出 argv 列表，`GitRunner` 用 `ProcessStartInfo.ArgumentList` 逐项添加。
- 新增/更新单测：`GitCommandRunnerTests` 2 项、`GitToolHandlers_GitCommit_MultilineSpecialChars_PassesArgvList` 1 项、`CommitCommandTests` 2 项（`Execute_JsonMessage...` 改断言 argv，新增多行特殊字符 argv 断言）。

## 验收（真实输出）

- 单测：`Infra.IO.Tests` GitCommandRunnerTests 通过 8 / 总计 8；`McpToolDispatch.Tests` GitCommit 过滤通过 5 / 总计 5；`Composition.Tests` CommitCommandTests 通过 10 / 总计 10。
- 真机（`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`，`JCC_DEBUGLOG=1`，探针 `.xxx/footprint-p2/run_p2_probe.py`，三组场景隔离临时仓库，mock 第一轮调用 `git_commit`，message 为多行 `feat: 测试提交\n\nCo-Authored-By: Claude Opus 4.5 <noreply@anthropic.com>`）：
  - 修复前失败证据：P2 探针首跑 `off_commit_count=1 off_staged_after=change.txt`（提交消息含换行与 `<`，提交未产生）。
  - 修复后 `off`（`JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD=0`）：`off_commit_count=2 off_head_has_marker=true off_body_exact=true off_deny_reason_in_requests=false off_staged_after=（空）`。
  - 修复后 `on`（`JCC_PROJECT_FOOTPRINT_ATTRIBUTION_GUARD=1`）：`on_commit_count=1 on_head_has_marker=false on_deny_reason_in_requests=true on_staged_after=change.txt`。
  - 修复后 `master-off`（`JCC_PROJECT_FOOTPRINT_GUARD=0`、子开关=1）：`master_off_commit_count=2 master_off_head_has_marker=true master_off_body_exact=true master_off_deny_reason_in_requests=false`。
  - 探针结论：`P2_ACCEPTANCE: PASS`（`off_head_has_marker`/`off_body_exact` 表示多行与 `<` 原文逐字节进入提交正文）。

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| git 数据参数走 argv 不拼字符串 | `IGitCommandRunner.ExecuteArgvAsync` / `GitCommandRunner` | `GitToolHandlers.GitCommitAsync` | 是 | 是：单测 + 真机 `git_commit` 多行署名消息 |
| `/commit` 支持多行特殊字符消息 | `CommitCommand.RunGitCommandArgvAsync` | `CommitCommand.CommitAndReportAsync` | 是 | 是：CommitCommandTests 10/10 |
| CLI 节点工具支持多行特殊字符消息 | `GitCommandCatalog` argv 构建 / `GitRunner.ArgumentList` | `jcc-tool-git.exe` 全部 git 工具 | 是 | 是：构建通过；主链路真机见 `git_commit` |
| 旧字符串入口校验不放宽 | `CommandArgumentValidator` 未改 | 存量 `ExecuteAsync(string)` 调用 | 是 | 是：GitCommandRunnerTests 全量通过 |