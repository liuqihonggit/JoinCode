# TASK421 — 全局优化体检与高价值项落地（首轮探测 / Hub 错误语义 / 门禁收口）

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0241（等价重构与行为纠正的开关判定）、ADR 0080（真机验收）、ADR 0194（测试只守关键点）、ADR 0233 / ADR 0234（提交门禁）
- 关联：FIX028（`docs/implemented/fix/FIX028-Hub转发上游非鉴权失败错误详情丢失.md`）；面向用户的路径图 `实现路径-全局优化体检与落地.md`

## 1. 体检范围与候选取舍

按「性能与执行效率 / 架构与代码质量 / 体验与产品」三轴体检，按投入产出比筛选落地项。

| # | 候选 | 问题与证据（体检实测） | 收益 | 成本 / 风险 | 结论 |
|---|---|---|---|---|---|
| 1 | 首轮环境冲突探测卡顿 | `JCC_DEBUGLOG=1 jcc -p hi` 每次出现 `[RUNTIME-BOOTSTRAP] probe timeout`；`RuntimeEvents.BootstrapProbeTimeoutMs` 默认 3000ms，而 `GitWorktreeOverlapDetector.DetectAsync` 在本仓（6 worktree、8183 个 .cs）顺序拉起几十个 git 子进程（5×`status` 各约 400ms、每分支 `log -1`、每候选 `merge-base`+2×`diff`）；探针直测旧实现中位 4371ms | 首轮等待降 1s 量级；`jcc inbox` 同源受益 | 仅等价并发/批处理重构，无开关无契约变更；中 | **已落地**（§2.1） |
| 2 | 上游非鉴权失败的 550 空响应体 | 冷 Hub 首个请求能看到完整 401 详情；warm Hub 后续请求遇上游 EdgeOne 间歇 550 空体/502 时只剩 `HTTP 550: (空响应体)`，`--json` 与错误日志同样丢失详情 | 失败可读可定位（供应商/状态/原因/下一步） | Hub 服务端错误包装 + 2 条关键点单测；低 | **已落地**（§2.2 / FIX028） |
| 3 | 质量门禁 `Verify-NullForgivingBudget.py` 失败 | 退出 1：`native_tui/tests/NativeTui.Tests/repl/TuiTranscriptSelectAndWorkspaceTests.cs 共 13 处` 测试代码新增 null-forgiving 未登记基线（来自 #1237） | 门禁恢复绿色，无行为变化 | 仅测试文件改写为局部非空 + `Assert.NotNull`；极低 | **已落地**（§2.3） |
| 4 | `EnvironmentRoundZeroProbe.ProbeToolsSync` 跨工具顺序探测 | RoundZero 冷启动中位 716ms（逐工具串行起进程，缺工具 go/rustc/java/php/ruby 逐个失败） | 716→405ms | 改并发起进程、按下标回填保序；低 | **已落地**（§2.1 附带） |
| 5 | `CreateCliSessionAsync` / DI / Hub 往返约 1.1s | `JCC_DEBUG_TIMING=1`：DI 284ms、模块 240ms、ChatService 154ms、Hub 配置往返若干 HTTP；`-p /status` 整进程约 2.9~3.4s（Debug IL） | 理论可省数百 ms | 触及 DI/装配主链，收益不确定、回归面大 | 未做（列后续评估） |
| 6 | 502 连接中断重试退避约 1.9s | 失败回合偶发 502 时按既有 `ServiceRegistration.BaseDelayMs=1000` 指数退避重试一次 | — | 属既有可重试策略，非缺陷 | 保持现状 |
| 7 | `Verify-DeadCode.py` 对 native_tui 的 scope 口径报错 | `--scope native_tui` 走 `JoinCode.slnx` 找不到独立解决方案工程；`--project` 解析引用失败产生 94 个假阳性 | — | 审计工具口径问题，非本次改动引入 | 只记录（后续单独立项） |

## 2. 改动明细

### 2.1 首轮环境探测等价提速（perf）

- `modules/abstractions/infrastructure/diagnostics/environment/GitWorktreeOverlapDetector.cs`
  - 分支元数据合并为单次 `for-each-ref --sort=-committerdate refs/heads --format=%(refname:short)%09%(objectname)%09%(committerdate:unix)`（`ExecuteArgvAsync`，format 含括号），消除每分支一次 `git log -1`。
  - 候选 ref 尖端 sha 与当前 HEAD 相同 → merge-base 即该提交、两侧 committed diff 为空 → 跳过 `merge-base` + 2×`diff --name-only`（dirty 交集照算；worktree 用分支 ref sha 而非检出 HEAD；detached 退回检出 HEAD；ref 缺失留空强制走旧 diff 路径）。后追加去重与 overlap 逻辑顺序不变。
  - 关键路径前置并发：`worktree list`、`for-each-ref`、当前 worktree `status --porcelain` 开头同时发起；worktree 列表到手即并发其它 worktree 的 `status`；候选的 `merge-base`/`diff`/`merge-tree` 并发计算（各写各槽位，无共享可变状态、无显式锁）。
  - `DetectAsync`/`ScanAsync`/`ScanIfDueAsync` 契约、失败降级、缓存与在途合并逻辑不变；无新开关、无新常量。
- `modules/abstractions/infrastructure/diagnostics/environment/EnvironmentRoundZero.cs`
  - `ProbeToolsSync` 跨工具并发起进程，按下标回填保持入参顺序；缓存命中/负结果缓存语义不变。新增一处 `// style-allow: sync-block — 同步提示词章节（EnvironmentSection）契约需要同步拿到探测结果`（与既有 `RunProcessSync` 同口径）。
- 测试：`test/unit/infra.tests/utils/diagnostics/GitWorktreeOverlapDetectorTests.cs`（替身适配 `for-each-ref`，新增 `DetectAsync_SameHeadSkipsCommittedDiff_ButStillFindsDirtyOverlap`）；`EnvironmentRoundZeroTests.cs`（替身计数改 `ConcurrentDictionary`，断言不变）。

### 2.2 Hub 上游非鉴权失败错误详情（fix，详见 FIX028）

- `modules/services/hub/server/AgentHubServer.Requests.cs`
  - 非 401/403 的非成功响应不再裸透传：读上游体后写 `HubErrorResponse` JSON，保留上游状态码，`BuildUpstreamFailureMessage` 补供应商名、状态码、原因短语、上游原句与下一步（429 提示限流，空体标注「上游未返回详情」且原因短语不重复）。
  - catch 块改用 `ex.GetBaseException().Message` 取内层连接异常并补供应商与排查提示，状态码保持 502。
- 测试：`modules/services/hub_tests/HubUpstreamFailureTests.cs`（550 空体包装 / 401 连续两次保留详情）。
- 文档：`docs/implemented/fix/FIX028-Hub转发上游非鉴权失败错误详情丢失.md`；`docs/README.md` 计数已同步（task 277 / fix 25）。

### 2.3 门禁空宽恕收口（test）

- `native_tui/tests/NativeTui.Tests/repl/TuiTranscriptSelectAndWorkspaceTests.cs`：16 处 null-forgiving（门禁计入 13 处）改为「局部非空变量 + `Assert.NotNull` 守卫」，断言强度不降；未改基线文件、未用 `#pragma`/`.editorconfig` 绕过、未碰生产代码。
- 变基说明：上游 #1242 已对同一文件做了等价修改（仅局部变量命名不同），变基冲突处采用上游版本，本分支同名提交变空被丢弃；最终状态门禁仍为绿色。

### 2.4 CI 门禁收口：TASK396 原始类型基线（fix）

- CI `architecture / gate` 报 `Verify-PrimitiveCatalog.py` 失败（原始类型声明 9 项对不上基线）：本分支新增的 SHA/端口/URL/状态/文案形参与假上游类触发 TASK396「存量只减不增」。
- 处置：`GitWorktreeOverlapDetector` 的 8 处 SHA 字符串声明迁 `CommitSha` 值对象（无效 SHA 归一为 `CommitSha.Empty` → 退回旧 diff 路径，语义不变）；`BuildUpstreamFailureMessage` 改收 `ProviderEntry` 与已抽取好的详情文本（不新增裸 `providerName`/`upstreamBody` 形参）；`HubUpstreamFailureTests` 的假上游改用 `PortNumber`/`HttpUrl`/`HttpStatusCode` 值对象或枚举，字面量改局部常量。
- 基线按净减回写：路径 3408→3407、分支/提交 137→136（总 12793→12791 处）；`Verify-PrimitiveCatalog.py` 退出 0，`Hub.Tests` 72/72、`Infra.Utils.Tests` 607/607 复跑通过。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机 / 探针 / 门禁） |
|---|---|---|---|
| `GitWorktreeOverlapDetector` 单次 `for-each-ref` + 同 HEAD 跳过 committed diff + 关键路径并行（§2.1） | `EnvironmentBootstrapProbe.ProbeAsync`（首轮感知）、`ScanIfDueAsync`（`jcc inbox` / 工具边界观测） | 是 | 是：探针直测 `DetectAsync` 中位 4371→1016ms；wrapper `ProbeAsync` 1193/1204/1214/1220/1267ms（旧 >3000ms 超时）；大仓同状态 canonical 5 行 Compare-Object 为空、fixture 命中 `shared.txt`；真机 8 次默认运行均无 `[RUNTIME-BOOTSTRAP] probe timeout`；`jcc inbox` 4879→1584/1507ms；`Infra.Utils.Tests` 607/607 |
| `EnvironmentRoundZeroProbe.ProbeToolsSync` 跨工具并发 | 系统提示词 EnvironmentSection / RoundZero facts | 是 | 是：探针 RoundZero 冷启动中位 716→405ms；`EnvironmentRoundZeroTests` 通过（含在 607 内） |
| Hub 非鉴权失败包装 + catch 内层异常（§2.2） | OpenAI 兼容转发路径（`/v1/chat/completions`）→ CLI 文本 / `--json` / `jcc_error.log` | 是 | 是：warm Hub 文本 `HTTP 550: 供应商 'deepseek' 上游返回 HTTP 550（Response Reset by EdgeOne） —— 检查网络连接与 API 服务状态后重试…`；`--json` `error.message` 完整；冷 Hub 401 详情保持；`Hub.Tests` 72/72；`Verify-DocMetadata.py` 通过 |
| 测试 null-forgiving 消除（§2.3） | `Verify-NullForgivingBudget.py`（JCC11003，pre-commit/CI） | 是 | 是：门禁退出 0「生产代码 0 处；测试代码存量 857 处 / 225 个文件（基线一致）」；`Verify-StyleGate.py` 0 违规；`NativeTui.Tests` 3643/3643 |

## 4. 已执行验证（2027-01-02，本机 Windows / .NET 10.0.301）

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `通过：242 个项目，用时 01:53.48`（exit 0，日志 `.xxx/logs/build/20270102-041222-full.log`）。
- 探针（Release/Debug 控制台 `.xxx/perf418/probe`，引 Infrastructure 工程）：
  - 旧实现总线：`DetectAsync` 4776/4371/4417ms（中位 4371，conflicts=2）；第二轮的旧实现同状态对照 29958/8350/19127ms（冷启动抖动大）。
  - 改后：`DetectAsync` 1019/1040/1010/1016/1011/1023/1027ms（中位 1016，conflicts=5）；`ProbeAsync`（wrapper，含 RoundZero）1193/1204/1214/1220/1267ms；RoundZero 冷启动 451/432/405/409/421ms（旧 707/716/735ms）。
  - 等价对拍：`.xxx/perf418/round2-oldstate.txt` vs `round2-detect-new.txt` canonical 逐行一致（`Compare-Object` 为空）；fixture 命中 `feature|…|shared.txt`（详见 `.xxx/perf418/equivalence.md`）。
- 单测：
  - `dotnet test test/unit/infra.tests/utils/Infra.Utils.Tests.csproj -c Debug --no-build` → 通过 607，失败 0（连续两次）。
  - `dotnet test modules/services/hub_tests/Hub.Tests.csproj -c Debug` → 通过 72，失败 0。
  - `dotnet test native_tui/tests/NativeTui.Tests/NativeTui.Tests.csproj` → 通过 3643，失败 0；本类 filter 28/28。
  - 编译：Infrastructure.csproj / Infra.Utils.Tests.csproj / Hub.csproj / Hub.Tests.csproj / NativeTui.Tests.csproj 均 0 警告 0 错误。
- 真机（`artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`，环境仅有失效 DEEPSEEK_API_KEY，上游间歇 401/550/502）：
  - 改前：`[RUNTIME-BOOTSTRAP] probe timeout` 每次出现；`[启动完成] 总耗时 5690ms`；warm `-p hi` 7.5~8.8s；`--json` 错误 `HTTP 550: (空响应体)`；`jcc inbox` 4879ms。
  - 改后：8 次默认（未设参数）运行 `probe timeout` 出现 0 次；`[启动完成] 总耗时` 4661/5480/5421/3486ms（含上游回合耗时，波动随上游 550/502/重试）；`JCC_PARAM_RUNTIME_EVENTS_BOOTSTRAP_PROBE_TIMEOUT_MS=1` 对照显示探测占关键路径约 0.4~1.2s；`--json` `error.message` 为完整 401 或包装后的 550 文案；`jcc inbox` 1584/1507ms。
  - 关闭探测的反例说明：`INSPECT timeout=YES` 仅在人为把预算设为 1ms 时出现，属预期。
- 门禁：`Verify-StyleGate.py` 0 违规；`Verify-NullForgivingBudget.py` 通过；`Verify-JccaRegulation.py` 通过（5 项 OK）；`Verify-FeatureFlagCatalog.py` 通过（182 开关，无新增）；`Verify-ConstClassification.py` 通过（404 项）；`Verify-TaskNumbering.py` 通过；`Verify-DocMetadata.py` 通过。

## 5. 未验证路径与说明

- 性能数字在本机 Windows 机器取得（Debug IL 的 jcc.exe、探针为独立控制台）；未跑 Release NativeAOT 产物 `artifacts/aot/jcc.exe`（本次未发布 AOT），未在 Linux/macOS 复测。
- 上游 550/502 为 EdgeOne 间歇行为，无法稳定复现；550 包装与 401 回归由 Hub 单测覆盖，真机只观测到包装后语义正确。
- `EnvironmentRoundZeroProbe` 单工具内候选回退（python→python3 等）仍顺序；超大分支群（`WorktreeMaxBranches` 上限内）并发进程数未压测。
- 未对 `CreateCliSessionAsync`/DI/Hub 配置往返做优化（候选 5，见 §1）。
- 未修 `Verify-DeadCode.py` 对 `native_tui` 独立解决方案的 scope 口径（候选 7，只记录）。

<!-- 🤖 Auto Decision: 首轮探测采用等价性能重构而非新增开关 / 原因: 输出契约（冲突列表/EnvironmentFact 列表）逐项一致，仅并发与批处理等价变换，TASK401/403 先例无开关 / 替代方案: 新增探测开关（无必要，且增加开关矩阵） / 验证: canonical Compare-Object 为空、fixture 命中、607 单测通过、真机无 probe timeout -->
<!-- 🤖 Auto Decision: 同 HEAD 跳过用分支 ref 尖端 sha 而非 worktree 检出 HEAD / 原因: 实测 w1 检出 HEAD(309770) 与分支 ref(e3416a68) 不一致，用检出 HEAD 会误跳 committed diff 丢命中 / 替代方案: 始终跑 merge-base+diff（慢） / 验证: 大仓 canonical 5 行逐项一致、fixture 命中 -->
<!-- 🤖 Auto Decision: Hub 错误详情修复不新增 FeatureFlag / 原因: 行为纠正型 bug fix（恢复既有富错误意图），状态码语义保持不变 / 替代方案: 新增错误包装开关 / 验证: FIX028、Hub.Tests 72/72、真机 warm 550/401 输出 -->
<!-- 🤖 Auto Decision: 空宽恕门禁通过消除测试 null-forgiving 而非登记基线 / 原因: 基线只减不增；Assert.NotNull 断言不削弱反而更早暴露空解引用 / 替代方案: 调高基线或#pragma 绕过（均被规则禁止或违背意图） / 验证: 门禁退出 0、NativeTui.Tests 3643/3643 -->
