# FIX019. gh 失败日志缓存陈旧、忽略 --job、api 占位符未展开

- 状态：completed
- 日期：2026-12-26
- 关联：`GitHubRunLogFilterRunner.cs`、`GitHubToolHandlers.RunView.cs`、`GitHubToolHandlers.Api.cs`、`GitHubToolHandlers.cs`

## 现象

1. `gh run view <run> --log-failed` 只显示 1 个失败 job，实际该 run 有 4 个失败 job。
2. `--log-failed --job <id>` 的 `--job` 被忽略，仍输出全部失败汇总。
3. `gh api "repos/{owner}/{repo}/..."` 未展开占位符，按字面路径请求返回 404。
4. 多行日志截断提示只写 `max_lines=...`，CLI 下不易发现 `--max-lines`。

## 根因

1. `TryGetOrFetchJobsAsync` 写缓存前未校验 job 是否全部终态；run 进行中时的部分快照被缓存 7 天，run 结束后 `--log-failed` 仍读旧失败集合。超时 job 集合缓存同因。
2. `ExpandFailedModeAsync` 接收 `job_id` 但未用它过滤 `failedJobs`。
3. `GhApiAsync` 把路径原样下传，缺少 `{owner}`/`{repo}` 替换。

## 修复

- 只有全部 job 终态才写 jobs 缓存；读取前同样判终态，非终态快照按 miss 重拉并自愈存量脏条目。超时 job 集合缓存同上。
- `ExpandFailedModeAsync` 按 `job_id` 过滤失败 job；不匹配时列出本 run 失败 job 清单与下一步引导；非数字 ID 明确报错。
- `GhApiAsync` 发送前替换 `{owner}`/`{repo}`，无法解析时给出 `--repo owner/repo` 指引。
- 截断提示同时给出 `--max-lines N` 与 `max_lines=N`。
- 新增 8 项单测：缓存 3 项、job 过滤 3 项、占位符 2 项。

## 验收（真实输出）

- `dotnet test modules/tools/gh_tests/Gh.Tests.csproj`：通过 906，失败 0。
- 真机（本地构建 artifacts/bin/JoinCode/Debug/net10.0/jcc.exe）：
  - `gh run view 51839580458 --log-failed --job 160268165542` → 汇总仅 `unit-tests / Unit - llm-mcp`，日志按失败步骤提取。
  - `gh run view 51839580458 --log-failed --job 99` → `指定 job_id=99 不在本 run 的失败 job 中`，列出失败 job 清单。
  - `gh api "repos/{owner}/{repo}/actions/runs/51839580458/jobs" --jq ".total_count"` → `22`。
  - `gh api repos/liuqihonggit/JoinCode/actions/jobs/160268165542/logs --max-lines 5` → 尾部提示含 `CLI: --max-lines 10`。
- 未验证路径：触发本次问题的 run 51838371117 合并后被 GitHub 返回 404，无法重放「多失败 job 缓存陈旧」端到端场景；由单测与真机单失败 job 组合覆盖。

### 四列验收表

| 要求 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|
| 进行中 run 不写 jobs 缓存 | `IsJobListTerminal` 写门槛 | `TryGetOrFetchJobsAsync` | 是 | 是：单测 InProgress_NotCached |
| 旧脏缓存读时自愈 | 读命中前判终态 | 同上 | 是 | 是：单测 StaleInProgressCacheEntry |
| 终态 run 仍缓存 | 条件放行 | 同上 | 是 | 是：单测 TerminalRun_Cached |
| 超时 job 缓存同受终态约束 | `jobsTerminal` 门控 | `GetOrFetchTimeoutJobIdsAsync` | 是 | 是：全量测试绿灯 |
| `--log-failed --job` 只拉指定失败 job | 按 ID 过滤 `failedJobs` | `ExpandFailedModeAsync` | 是 | 是：单测 + 真机 |
| 非失败 job ID 给清单引导 | 同上 | 同上 | 是 | 是：单测 + 真机 |
| `gh api` 展开 `{owner}/{repo}` | `ResolveOwnerRepoAsync` | `GhApiAsync` | 是 | 是：单测 2 项 + 真机 total_count=22 |
| 截断提示含 CLI 旗标 | `TruncateLines` | `gh api` 多行输出 | 是 | 是：真机尾部提示 |
