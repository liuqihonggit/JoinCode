# TASK320 — 全仓模式化二轮深化：策略引擎、沙箱链、长任务状态机与配置化

- 状态：done（2026-12-20，源自 DSG063 审计；PR #1118）
- 上游：DSG063（全仓模式化二轮深挖审计）、DSG062、TASK317、ADR 0228、ADR 0202、ADR 0036、ADR 0196、ADR 0040、ADR 0224、ADR 0227
- 编号说明：原文档编号 TASK318 与合并后的 `TASK318-gh日志经路提速与模式化-策略YAML自适应下载链与并行压满.md` 冲突，改号为 TASK319 后与已合入的 `TASK319-RunView模式清单YAML化与job日志缓存记录编解码器.md` 再次冲突，最终按任务编号门禁改号为 TASK320，并同步测试注释引用。
- 目标：按 DSG063 优先级逐项落地：P0-1 策略引擎 fail-closed、P1-1 沙箱顺序链与包装 fail-closed、P1-2 遗留 SedValidator 归档、P1-3 长任务状态机、P2-1~P2-6 配置化/显式链。每项完成编译、测试、真机探针（可验证路径）后本地提交。

## 1. 设计决定

1. **YAML 单源、严格 fail-closed**：`loop_detection.yml`、`security_patterns.yml`、`retry_policy.yml`、`collapse_classifier.yml`、`llm_auto_mode.yml` 成为各自规则/阈值/文案/顺序的唯一来源；未知键、重复项、缺必填、非法正则/占位符/异常名一律启动期抛错。
2. **具名有序链替代分支堆叠**：策略评估器（5 个具名评估器）、沙箱降级/包装选择、循环检测层、重试判定器、折叠分类规则均具名并显式排序；未知策略类型/动作 fail-closed。
3. **显式状态机只给跨调用生命周期**：`LongRunningTaskRegistry` 建立状态/事件迁移表与原子快照 CAS；`StopTaskWithResult` 真产出 `Stopped`，`NotFound`/`InvalidState` 明确为结果态而非存储状态。
4. **profile 是顺序唯一源**：沙箱降级与命令包装 provider 共用 profile 降级顺序；拦截器链接入 `command-interceptor-chain` 消费点，与守卫链共用 `NodeChainOrder` 降级/缺失实现 fail-fast 语义。
5. **提示词模板防二次展开**：`llm_auto_mode.yml` 提供系统提示词与用户提示词模板，占位符单次扫描替换；`<untrusted_data>` 边界转义保留在 C#，模板缺边界/缺占位符/未知占位符解析即抛错。
6. **门禁修复**：`RetryPolicy` 迁入 YAML 后删除 6 个孤立 `feature_flags` 参数；Throttle 默认等待时长登记为 `RemotePolicy.DefaultThrottleRetryAfterMs`；清理新增 null-forgiving（含合并提交带入的 downloader 测试一处）；正则超时复用已登记 `SecurityPatternsData.RegexTimeoutMs`。

## 2. 任务清单

- [x] TASK320 文档与基线落盘
- [x] P0-1 `RemotePolicyService`：策略评估器具名链 + 未知类型/动作/缺必填 fail-closed + `Allowed` 终局 + `Throttle` 语义 + 条件匹配修复 + 测试 + 真机探针（提交 `2a1b42e8d`）
- [x] P1-1 沙箱顺序统一：`SandboxManager` / `SandboxLifecycleActor` 共用 profile 降级顺序；包装 provider 按 profile 顺序 + 能力过滤；`AllowUnsandboxedCommands=false` 包装失败 fail-closed + 测试（提交 `dacc2ed9d`）
- [x] P1-2 归档 `Services.Shell.SedValidator` 及旧测试到 `.xxx/`，单一 `SedValidation` 规则源（提交 `86e447fe4`）
- [x] P1-3 `LongRunningTaskRegistry`：显式状态/事件迁移表、统一执行分支、产出 `Stopped`、`NotFound` 与状态分离 + 迁移矩阵测试（提交 `60150fdf8`）
- [x] P2-1 `InformationEntropyGuardian`：具名有序检测层链（两条链）+ 指纹键配置 YAML（提交 `60cc0e23a`）
- [x] P2-2 `SecurityPatterns`：Windows 路径规则迁 `security_patterns.yml` + 命名规则 + `TryMatch...` ruleId（提交 `aa66a51cf`）
- [x] P2-3 `RetryPolicy`：`retry_policy.yml` + 可重试判定链 + 修复 `RetryableExceptions` 失效（提交 `b5e405b35`、`f40b38419`）
- [x] P2-4 `McpResultCollapseClassifier`：`collapse_classifier.yml` + 有序分类规则链（提交 `8a9aa6de9`）
- [x] P2-5 `LlmAutoModeClassifier`：提示词迁 `llm_auto_mode.yml` 模板 + 边界转义/占位符严格校验（提交 `c61ec3748`）
- [x] P2-6 `CommandInterceptionDispatcher`：拦截器顺序走 `command-interceptor-chain` profile 消费点 + 契约文档同步（提交 `62a57ae00`）
- [x] 全量编译、受影响测试组、门禁脚本、真机探针、TASK320 回写与 PR 提交

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `PolicyRuleEvaluationChain` + 5 个具名 `IPolicyRuleEvaluator` + 严格配置校验 | `RemotePolicyService.EvaluateRule/EvaluateAsync` | ✅ `2a1b42e8d` | ✅ `Guard.Config.Tests --filter RemotePolicyService` 49 passed（全量 1545 passed）；jcc 真机启动 + `mcp_call bash` 成功；`RemotePolicy` 默认 Throttle 等待时长走 `RemotePolicy.DefaultThrottleRetryAfterMs` |
| `SandboxProviderFallback` + 共用 profile 顺序 + 能力过滤包装链 + `ShellSandboxPolicy` 阻断字段 | `SandboxManager` / `SandboxLifecycleActor` / `ShellExecutionMiddleware` / `ShellBackgroundMiddleware` | ✅ `dacc2ed9d` | ✅ `SandboxProviderFallbackTests` 3 passed、`ShellSandboxPolicyTest` 15 passed、`Guard.Security.Tests` 全量 1415 passed、`Hands.Shell.Tests` 全量 551 passed；真机 `[ORDER] sandbox_providers(profile): bubblewrap > process > soft > docker`；Windows 平台不支持沙箱，middleware 阻断分支仅由策略单测覆盖（见 §5） |
| `SedValidator` 旧文件与测试归档到 `.xxx/` | `hands_shell` 旧调用面（无生产引用） | ✅ `86e447fe4` | ✅ 全仓编译 239 工程通过；`Hands.Shell.Tests` 全量 551 passed；归档文件在 `.xxx/SedValidator*.20261220.del` |
| `LongRunningTaskState/Event` 迁移表 + 统一执行器 + `StopTaskWithResult` | `LongRunningTaskRegistry` / `TimeoutRecoveryToolHandlers` | ✅ `60150fdf8` | ✅ `LongRunningTaskRegistryTests` 8 passed、`Hands.ToolHandlers.Tests` 全量 809 passed |
| `ILoopDetectionLayer` 具名层链 + `loop_detection.yml` 指纹键/层顺序 | `InformationEntropyGuardian` | ✅ `60cc0e23a` | ✅ `LoopDetectionDataTests` 7 passed、相关 31 passed、`Brain.Context.Tests` 全量 999 passed；jcc 输出 `JoinCode.Brain.ContextServices.dll` 内嵌 `JoinCode.Brain.ContextServices.loop_detection.yml` 确认 |
| `security_patterns.yml` `windows_path_rules` + `TryMatchSuspiciousWindowsPath` | `SecurityPatterns` | ✅ `aa66a51cf` | ✅ `SecurityPatternsDataTests` 17 passed、`SecurityPatternsDosDeviceNameTests` 32 passed、`Abs.Guard.Tests` 全量 141 passed；jcc 输出 `Abstractions.Guard.dll` 内嵌 `JoinCode.Guard.security_patterns.yml` 确认 |
| `retry_policy.yml` + `RetryPolicyData` + `IRetryPredicate` 链 | `RetryPolicyOptions` / `RetryPolicy` | ✅ `b5e405b35`、`f40b38419` | ✅ `RetryPolicyTests` 14 passed、`Hands.Api.Tests` 全量 391 passed / 1 skipped；jcc 输出 `JoinCode.Hands.Api.dll` 内嵌 `JoinCode.Hands.Api.retry_policy.yml` 确认；jcc `mcp_call read resources/config/retry_policy.yml` ok |
| `collapse_classifier.yml` + `CollapseClassifierData` + 有序分类规则链 | `McpResultCollapseClassifier` | ✅ `8a9aa6de9` | ✅ `CollapseClassifierDataTests` 8 passed、分类器相关 89 passed、`McpToolDispatch.Tests` 全量 552 passed；jcc 输出 `JoinCode.McpToolDispatch.dll` 内嵌 `JoinCode.Mcp.ToolDispatch.collapse_classifier.yml` 确认 |
| `llm_auto_mode.yml` 提示词模板 + 严格占位符渲染与边界转义 | `LlmAutoModeClassifier` | ✅ `c61ec3748` | ✅ `LlmAutoModeDataTests` 11 passed、`LlmAutoModeClassifier` 51 passed、`Guard.Config.Tests` 1545 passed、`Guard.Security.Tests` 1415 passed（含边界注入测试）；jcc 输出 `JoinCode.Guard.Security.dll` 内嵌 `JoinCode.Guard.llm_auto_mode.yml` 确认 |
| `command-interceptor-chain` 消费点常量 + `_interceptors` 走 `NodeChainOrder` + 文档同步 | `CommandInterceptionDispatcher` / `ICommandInterceptor` / `orders.yaml` | ✅ `62a57ae00` | ✅ `CommandInterceptionDispatcherTests` 19 passed、`Guard.Hooks.Tests` 全量 701 passed；真机 `JCC_DEBUGLOG=1 jcc mcp_call bash` 输出 `[ORDER] command_guards: GitCommitGuard > ... > VpnRouteGuard` 与 `[ORDER] command_interceptors:` 并成功执行 |

## 4. 验收记录

### 4.1 全量编译

- 命令：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`
- 真实输出：`[build] 模式=Fast 项目=239 配置=Debug` / `[build] 通过：239 个项目，用时 01:45.20` / 日志 `D:\project\w1\.xxx\logs\build\20261220-011437-full.log`
- CLI：`dotnet build modules\apps\cli\JoinCode.csproj -c Debug --no-restore --nologo -v minimal` → `已成功生成。 0 个警告 0 个错误`

### 4.2 受影响测试组（全量）

- `Guard.Config.Tests`：`dotnet test modules\guard\guard_config_tests\Guard.Config.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 1545`
- `Guard.Security.Tests`：`dotnet test modules\guard\guard_security_tests\Guard.Security.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 1415`
- `Hands.Shell.Tests`：`dotnet test modules\cognition\hands_shell_tests\Hands.Shell.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 551`
- `Hands.ToolHandlers.Tests`：`dotnet test modules\cognition\hands_tool_handlers_tests\Hands.ToolHandlers.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 809`
- `Brain.Context.Tests`：`dotnet test modules\cognition\brain_context_tests\Brain.Context.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 999`（修复 `LoopDetectionDataTests` 对 CRLF 敏感的夹具替换后全绿）
- `Abs.Guard.Tests`：`dotnet test test\unit\abs.guard.tests\Abs.Guard.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 141`
- `Hands.Api.Tests`：`dotnet test modules\cognition\hands_api_tests\Hands.Api.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 391，已跳过: 1`（跳过项为原有真实 DuckDuckGo E2E）
- `McpToolDispatch.Tests`：`dotnet test modules\mcp\mcp_tool_dispatch_tests\McpToolDispatch.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 552`
- `Guard.Hooks.Tests`：`dotnet test modules\guard\guard_hooks_tests\Guard.Hooks.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 701`
- `Downloader.Tests`（门禁修复文件）：`dotnet test modules\storage\downloader_tests\Downloader.Tests.csproj -c Debug --no-build --no-restore -v minimal` → `通过: 115`

### 4.3 真机探针（jcc.exe）

- 二进制：`artifacts\bin\JoinCode\Debug\net10.0\jcc.exe`（全量编译后）
- `jcc --help`：正常输出帮助头部，无启动异常（feature flag YAML 解析通过）。
- `jcc mcp_call bash {"command":"echo probe-ok"}`：返回 `{"ok":true,"data":"probe-ok\n...\"exit_code\":0,\"success\":true...}`。
- `jcc mcp_call read {"file_path":"resources/config/retry_policy.yml"}`：返回 `{"ok":true,...}`，内容包含 `default/aggressive/conservative` 档位与 6 个重试状态码。
- `jcc mcp_call tool_score {}`：返回 `{"ok":true,...}`，输出工具评分表。
- `jcc --dump-nodes --json`：`"nodeCount": 271`、`"consumerCount": 124`。
- `JCC_DEBUGLOG=1 jcc mcp_call bash {"command":"echo order-probe"}`：输出
  - `[ORDER] command_guards: GitCommitGuard > DriveProtectionGuard > CmdIndirectCallGuard > RobocopyMirrorGuard > HeredocGuard > GhPrBodyGuard > GhTimeoutGuard > VpnRouteGuard`
  - `[ORDER] command_interceptors:`（当前无实现，空链）
  - `[ORDER] bash-defense-chain: dangerous-command > strict-parse > retained-device > redirect-whitelist > git-push-ci-guard > deletion-confirm > argv-hash`
  - `[ORDER] sandbox_providers(profile): bubblewrap > process > soft > docker`
  - 最终 `{"ok":true,"data":"order-probe\n...\"exit_code\":0,\"success\":true...}`。
- 输出程序集内嵌资源核验（PowerShell 反射 `GetManifestResourceNames`）：`JoinCode.McpToolDispatch.dll` 含 `collapse_classifier.yml`；`JoinCode.Hands.Api.dll` 含 `retry_policy.yml`；`JoinCode.Brain.ContextServices.dll` 含 `loop_detection.yml`；`JoinCode.Guard.Security.dll` 含 `llm_auto_mode.yml`；`Abstractions.Guard.dll` 含 `security_patterns.yml`。

### 4.4 门禁

- `Verify-LineEndings.py` → `[OK] 索引中的文本文件全部为 LF`
- `Verify-StyleGate.py` → `总计: 0`
- `Verify-TaskNumbering.py` → `[OK] 任务编号门禁通过：312 份任务文档，TASK152+ 编号唯一且标题一致`
- `Verify-AdrNumbering.py` → `[OK] ADR 编号门禁通过：225 个 ADR`
- `Verify-HonestyChecklist.py` → `OK 诚实清单与文档一致：17 项，17 项 done`
- `Verify-ExplicitOrder.py` → `显式顺序表与真机装配一致`
- `Verify-BuildCoverage.py` → `274 个工程，23 个 .slnx 覆盖 268 个`
- `Verify-NoWarnCentralized.py` → `项目文件零 NoWarn、零 TreatWarningsAsErrors=false`
- `Verify-WarningSuppression.py` → 通过
- `Verify-PromptYamlConsistency.py` → `[PROMPT-GATE] OK 88 个 yml 全部通过`
- `Verify-ProfileFragments.py` → `profile=4 分片=10 consumer=31 无重复/无孤儿/无循环`
- `Verify-FeatureFlagCatalog.py` → `[OK] 开关目录通过：20 开关 / 6 阈值 / 1138 参数 / 97 TUI 参数（分域 16 文件）`
- `Verify-NullForgivingBudget.py` → `JCC11003 门禁通过：生产代码 0 处；测试代码存量 1935 处 / 535 个文件（基线一致）`
- `Verify-RegistrationOrder.py`、`Verify-NoLockPrimitives.py`、`Verify-FailFastConsumers.py`、`Verify-ToolExecutionPolicy.py`、`Verify-ToolSurface.py`、`Verify-NoBareTaskCompletionSource.py`、`Verify-ComponentReferences.py`、`Verify-NodeConsistency.py`、`Verify-NodeFactoryCoverage.py`、`Verify-NoHandwrittenNodeFactory.py`、`Verify-ErrorCatalog.py`、`Verify-AtomicFileSingleWriter.py` → 全部 exit=0
- 受环境依赖未执行：`Verify-EnvCatalog.py`、`Verify-ExecutionToolRegistry.py`、`Verify-Capabilities.py` 因本机 Python 缺 `yaml` 模块（ModuleNotFoundError）无法运行，与本次改动无关。

## 5. 未验证路径与说明

- P1-1 middleware 阻断分支：Windows 平台被 `SandboxGate` 判为不支持沙箱，无法在 Windows 真机/单测直达 `ShellExecutionMiddleware` / `ShellBackgroundMiddleware` 的 `BlockedReason` 分支；已由 `ShellSandboxPolicy` 单测（allowUnsandboxed=false 阻断 / true 显式降级）与 `SandboxProviderFallbackTests` 覆盖策略层，并在真机确认 provider 降级顺序日志。
- P0-1 远端策略：真机未连接远端策略服务下发未知 `PolicyType`/`PolicyAction`，该路径由 `RemotePolicyService` 49 项单测（含未知枚举 fail-closed、Throttle、Allowed 终局归一）覆盖；真机验证了 jcc 启动与工具调用链路正常加载。
- P2-3 重试：真机未构造真实 HTTP 重试序列，由 `RetryPolicyTests` 14 项覆盖 YAML 档位、异常白名单、自定义异常类型重试、自定义谓词优先、耗尽异常；真机确认内嵌资源与 `mcp_call read` 读取配置正常。