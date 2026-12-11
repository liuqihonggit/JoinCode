# FIX008. gh 缓存把可变 PR/CI 状态当不可变事实

> 📍 导航: [docs/README.md](../../README.md)（唯一入口）

- 状态：fixed（代码修复 + ADR 0132 部署 + 真机验收，见 §4）
- 日期：2026-12-11（初版）、2026-12-12（补 `--json state` 语义与路径段判定）
- 关联：`modules/tools/gh/api/CacheGitHubApiClient.cs`、`GitHubToolHandlers.Pr*.cs`、ADR 0132

## 1. 复现

PR #977 已由 squash 合并（GitHub `mergedAt=2026-12-11T15:38:42Z`），旧版 `jcc` 连续两次 `gh pr view 977` 都命中缓存并返回 `open`：

```
--- run1 ---
<gh-meta>⏱ 129ms | 网络 13ms | LSM读 11ms | LSM写 0ms | 解析 0ms | 缓存 命中1 未命中0</gh-meta>
PR #977: docs: 补记 DSG058 模型级验收与宿主启动缺口
状态: open (mergeable: True, mergeable_state: blocked)

--- run2 ---
<gh-meta>⏱ 119ms | 网络 10ms | LSM读 9ms | LSM写 0ms | 解析 0ms | 缓存 命中1 未命中0</gh-meta>
状态: open (mergeable: True, mergeable_state: blocked)
```

同时 `gh pr view 977 --json state,mergedAt` 返回 `MERGED` / `2026-12-11T15:38:42Z`，证明不是 GitHub 数据错，而是本地缓存冻结了旧状态。

## 2. 根因

1. `GhCacheService.GetApiTtl` 把「路径末段是数字」的所有 detail 端点都判为 `DetailTtl=10min`；`repos/{owner}/{repo}/pulls/{n}` 正在其中。check-runs 则落 `DefaultTtl=5min`。
2. `TryGetApiAsync` 使用 `GetWithTtlAndRenewAsync`：命中即续期。热点 key 只要持续被查询，就永远不会自然过期（续期抑制窗口仅 1min）。
3. `<gh-meta>` 只显示「命中/未命中」，不显示缓存年龄；AI 无法判断拿到的是 2 秒前还是 9 分钟前的状态。
4. GraphQL `autoMergeRequest` 也走 5min 缓存 + 续期，合并/关闭后的自动合并状态同样可能冻结。
5. PR detail DTO 只有 `state`，没有 `merged`；GitHub REST 对 merged/closed 都返回 `state=closed`，所以即使缓存新鲜，摘要也只能显示 `closed`，不能准确告诉调用方「已合并」。

## 3. 修复

按「数据可变性」分层，而不是整体关闭缓存：

| 数据类型 | 策略 |
|---|---|
| PR 列表/详情、check-runs、check-suites、commit status、actions runs | **不缓存**（每次直连） |
| search | 2 分钟绝对 TTL，不续期 |
| 其他 detail（issue 等） | 30 秒绝对 TTL，不续期 |
| 其他 list | 15 秒绝对 TTL，不续期 |
| GraphQL `autoMergeRequest` / `statusCheckRollup` | 不缓存 |
| 其他 GraphQL | 15 秒绝对 TTL，不续期 |
| run/job 日志、已完成 run 的 jobs、SHA→runId 反查 | 保留 7 天/5 分钟长缓存与续期（不可变数据） |

实现要点：

- `ApiCachePolicy` 统一返回 `Enabled/Ttl`；`TryGetApiAsync`/`WriteApiAsync` 遇到 `Enabled=false` 直接直连。
- API 与 GraphQL 读取改用 `GetWithTtlAsync`（只判过期，不续期），日志类继续用 `GetWithTtlAndRenewAsync`。
- `pr view`/`pr checks` 的 `--refresh` 保留为兼容参数，仍可清除旧版本残留的缓存 key；默认查询不再依赖它。
- `PrDetailResponse` 增加 `merged`/`merged_at`，摘要优先显示 `merged`，不再把已合并 PR 误报成 `closed`。

### 3.1 补充修复（2026-12-12）：摘要修好了，`--json state` 还是 closed

第一轮只修了人类可读摘要，脚本消费方仍会踩同一个坑：部署版执行

```
jcc gh pr view 977 --json state,merged,merged_at
{"state":"closed","merged":true,"merged_at":"2026-12-11T15:38:42Z"}
```

`state` 仍是 REST 原值 `closed`，与系统 `gh` 的 `MERGED` 语义不一致；只看 `state` 的脚本依旧会被误导。同时发现第一轮缓存判定用整串 `path.Contains("/pulls")`：如果 owner 或 repo 恰好叫 `pulls`，该仓库的所有端点都会被误判为 PR 状态并关闭缓存。

补充实现：

- `GitHubToolHandlers.IsMergedPr(JsonElement)` 统一判定：`merged=true` 或 `merged_at` 非空即已合并。
- `WriteFilteredObject` 在请求字段为 `state` 且 `IsMergedPr` 为真时输出 `"MERGED"`（对齐系统 gh 的大写枚举）；`SummarizePr` 仍输出小写 `merged`。
- `GetPrViewWithRollupAsync` 的增强 JSON 路径（`--json state,statusCheckRollup`）同样归一化，避免绕过过滤逻辑。
- `CacheGitHubApiClient.IsVolatileGitHubState` 改为按 REST 路径段解析：`repos/{owner}/{repo}/pulls...`、`actions/runs...`、`commits/{sha}/check-runs|check-suites|status|statuses...`、顶层 `check-runs|check-suites|statuses`；先剥离 query 再分段，`owner/repo` 名字不会误伤。
- `search` 判定补上无前导斜杠的 `search/...`，真实 handler 路径 `search/issues` 能命中 2 分钟 TTL。
- 部署脚本 `Copy-Item` 增加 3 次短退避重试：`NativeTui.Host.dll` / `Infrastructure.dll` 被占用时不再要求人工重跑整个部署。

## 4. 验收

### 4.1 编译与单测

```
dotnet build modules/tools/gh/gh.csproj -c Debug --no-restore
已成功生成。 0 个警告 0 个错误

dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore
已成功生成。 0 个警告 0 个错误

dotnet test modules/tools/gh_tests/Gh.Tests.csproj -c Debug --no-restore \
  --filter "FullyQualifiedName~GhCacheServiceTest|FullyQualifiedName~GitHubToolHandlersTests"
已通过! - 失败: 0，通过: 495，已跳过: 0，总计: 495
```

### 4.2 真机：PR 状态不再命中缓存

新构建直跑 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe gh pr view 977` 连续两次：

```
--- run1 ---
<gh-meta>⏱ 2562ms | 网络 2454ms | LSM读 1ms | LSM写 1ms | 解析 0ms | 缓存 命中0 未命中1</gh-meta>
PR #977: docs: 补记 DSG058 模型级验收与宿主启动缺口
状态: merged (mergeable: unknown, mergeable_state: unknown)

--- run2 ---
<gh-meta>⏱ 1070ms | 网络 962ms | LSM读 1ms | LSM写 1ms | 解析 0ms | 缓存 命中0 未命中1</gh-meta>
状态: merged (mergeable: unknown, mergeable_state: unknown)
```

### 4.3 真机：check-runs 连续查询都是新数据

```
--- checks1 ---
<gh-meta>⏱ 2989ms | 网络 2872ms | LSM读 1ms | LSM写 1ms | 解析 0ms | 缓存 命中0 未命中2</gh-meta>
汇总: 29 通过, 0 失败, 0 警告, 0 进行中, 1 跳过(依赖链跳过,非失败)

--- checks2 ---
<gh-meta>⏱ 1864ms | 网络 1653ms | LSM读 1ms | LSM写 1ms | 解析 0ms | 缓存 命中0 未命中2</gh-meta>
汇总: 29 通过, 0 失败, 0 警告, 0 进行中, 1 跳过(依赖链跳过,非失败)
```

### 4.4 真机：日志长缓存仍然生效

`gh run view 48814475625 --log --filter failed` 连续两次：

```
--- log1 ---
<gh-meta>⏱ 2513ms | 网络 3514ms | LSM读 1ms | LSM写 5ms | 解析 0ms | 缓存 命中0 未命中3</gh-meta>

--- log2 ---
<gh-meta>⏱ 2352ms | 网络 2013ms | LSM读 2ms | LSM写 2ms | 解析 0ms | 缓存 命中1 未命中1</gh-meta>
```

第二次 run 状态仍直连，但日志命中 1 次，证明「日志不可变长缓存」没有被误伤。

### 4.5 ADR 0132 部署与部署后真机验收

按 ADR 0132 执行 `pwsh non_deliverables_tools/scripts/Deploy-JccDev.ps1`：全量编译 239 个项目通过（03:53.97），gh/rg 插件先拷、主项目后拷，工具节点装配 13 组，最终验证输出：

```
==> 验证部署...
  核心文件: 通过
  主项目 206 个文件与产物逐项一致
  工具节点: 13 组，委托执行器: jcc-gh.exe 就位
  委托链路: C:\Users\54076\bin\jcc.d\dev\tools\jcc-gh.exe
  本地工具实跑: file/read -> 0
  jcc tool tree: 零环境变量发现 13 组 / 635 工具
  jcc gh --version: 部署入口路由正常
  验证通过
==> 部署完成: C:/Users/54076/bin/jcc.d/dev
```

> 首次全量部署在主项目拷贝阶段被 `NativeTui.Host.dll` 占用中断；重试时因 `-SkipBuild` 不会补编缺失的工具节点，先执行 `Pack-ToolNodes.ps1 -TargetDir C:\Users\54076\bin\jcc.d\dev` 补齐 13 组，再执行 `Deploy-JccDev.ps1 -SkipBuild` 通过。635 是当前仓库基线（TASK100 记录），ADR 0132 文中的 640 为旧快照，不是本次回归。部署后 `jcc.exe` 与 `jcc-gh.dll` 的 SHA256 均与构建产物一致。

部署目录 `C:\Users\54076\bin\jcc.d\dev\jcc.exe` 实测：

```
--- pr1 ---
PR #977: docs: 补记 DSG058 模型级验收与宿主启动缺口
<gh-meta>⏱ 2156ms | 网络 2017ms | ... | 缓存 命中0 未命中1</gh-meta>
状态: merged (mergeable: unknown, mergeable_state: unknown)

--- pr2 ---
<gh-meta>⏱ 1103ms | 网络 948ms | ... | 缓存 命中0 未命中1</gh-meta>
状态: merged (mergeable: unknown, mergeable_state: unknown)

--- checks1 ---
汇总: 29 通过, 0 失败, 0 警告, 0 进行中, 1 跳过(依赖链跳过,非失败)
<gh-meta>⏱ 2147ms | ... | 缓存 命中0 未命中2</gh-meta>

--- checks2 ---
汇总: 29 通过, 0 失败, 0 警告, 0 进行中, 1 跳过(依赖链跳过,非失败)
<gh-meta>⏱ 3617ms | ... | 缓存 命中0 未命中2</gh-meta>

--- log1 ---
<gh-meta>⏱ 1461ms | ... | 缓存 命中1 未命中1</gh-meta>

--- log2 ---
<gh-meta>⏱ 1411ms | ... | 缓存 命中1 未命中1</gh-meta>
```

### 4.6 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|---|---|---|---|
| `ApiCachePolicy` + PR/CI 端点不缓存 | `gh pr view` | ✅ | 新构建连续两次 `命中0 未命中1`，状态 `merged` |
| check-runs/commit status/actions runs 不缓存 | `gh pr checks`、`gh run view` | ✅ | 连续两次 `命中0 未命中2`，汇总 29 通过 |
| API/GraphQL 读取改为绝对 TTL 不续期 | `gh search`、issue 等 | ✅ | `TryGetApiAsync_DoesNotRenewTtl`、`AutoMergeGraphql_IsNotCached` 单测通过 |
| 日志/反查索引保留长缓存与续期 | `gh run view --log` | ✅ | 第二次日志查询 `命中1 未命中1` |
| PR DTO 增加 `merged`，摘要显示 merged | `gh pr view` | ✅ | 真机输出 `状态: merged` |
| `--refresh` 兼容清旧 key | `gh pr view --refresh`、`gh pr checks --refresh` | ✅ | `PrView_WithRefresh_EvictsCacheAndRefetches`、`PrChecks_WithRefresh_EvictsCacheAndRefetches` 通过 |
| `--json state` 对已合并 PR 输出 `MERGED` | `gh pr view/list --json state` | ✅ | 真机 `{"state":"MERGED"}`；`--jq .state` 输出 `MERGED` |
| 缓存路径按 REST 段判定，不误伤 owner/repo 名 `pulls` | 所有 `gh api` 缓存读写 | ✅ | `WriteApiAsync_RepoNamedPulls_IsNotMistakenForPrState` 通过 |
| 部署脚本单文件拷贝重试 3 次 | `Deploy-JccDev.ps1` | ✅ | 本次 `-SkipBuild` 部署通过；占用路径单测无（脚本级） |

### 4.7 补充修复真机验收（2026-12-12）

单测：`GhCacheServiceTest|GitHubToolHandlersTests` 过滤集 **498 通过，0 失败**（新增 3 条：repo 名 `pulls`、`pr view --json state`、`pr list --json state`）。

编译：`JoinCode.csproj` 0 警告 0 错误（05:13.90）。

部署：`Deploy-JccDev.ps1 -SkipBuild` 通过，`主项目 206 个文件与产物逐项一致`，`工具节点 13 组 / 635 工具`，委托链路命中 `dev/tools/jcc-gh.exe`。

部署版真机（`C:\Users\54076\bin\jcc.d\dev\jcc.exe`）：

```
--- pr view json state ---
{"state":"MERGED","merged":true,"merged_at":"2026-12-11T15:38:42Z"}
<gh-meta>⏱ 3541ms | ... | 缓存 命中0 未命中1</gh-meta>

--- pr view enhanced json state ---
MERGED
<gh-meta>⏱ 3692ms | ... | 缓存 命中0 未命中2</gh-meta>

--- pr list merged json state ---
[{"state":"MERGED","number":979,...},{"state":"MERGED","number":978,...},{"state":"MERGED","number":977,...}]
<gh-meta>⏱ 2403ms | ... | 缓存 命中0 未命中1</gh-meta>
```

缓存策略回归：

```
--- issue list run1 ---
缓存 命中0 未命中1
--- issue list run2 ---
缓存 命中1 未命中0
--- pr view run2 ---
缓存 命中0 未命中1，状态: merged
```

普通列表仍命中缓存、PR 详情仍直连，证明路径段判定没有把非 PR 端点误关。

## 5. 风险与未验证

- **API 调用量上升**：PR/CI 状态不再缓存，连续查询会真实消耗 rate limit；这是用成本换正确性，日志/不可变数据仍有长缓存。
- **issue 等其他可变 detail 仍有 30 秒窗口**：本次只把 PR/CI/run 状态设为直连；issue 标题/状态变化在 30 秒内仍可能读到旧值，后续若出现同类投诉再按同一策略收紧。
- **旧缓存 key 不主动全量清理**：新代码不再读取它们，自然过期后由清理服务回收；需要立即清时用 `--refresh`。
- **`state` 大写 `MERGED`**：对齐系统 gh 的 JSON 枚举；如有旧脚本按小写 `merged` 匹配，需要改为大小写不敏感。
- **部署重试只验证了正常路径**：本次部署未复现文件占用，3 次退避的失败分支没有真实占用场景覆盖。
- **未验证**：GitHub Enterprise/自定义 base URL 的路径大小写变体；当前 `IsVolatileGitHubState` 使用 OrdinalIgnoreCase，预期不受影响，但未在 GHE 实例实测。
