# TASK318 — 全仓模式化二轮深化：策略引擎、沙箱链、长任务状态机与配置化

- 状态：in_progress（2026-12-20，源自 DSG063 审计；本地提交，不创建 PR）
- 上游：DSG063（全仓模式化二轮深挖审计）、DSG062、TASK317、ADR 0228、ADR 0202、ADR 0036、ADR 0196、ADR 0040、ADR 0224、ADR 0227
- 目标：按 DSG063 优先级逐项落地：P0-1 策略引擎 fail-closed、P1-1 沙箱顺序链与包装 fail-closed、P1-2 遗留 SedValidator 归档、P1-3 长任务状态机、P2-1~P2-6 配置化/显式链。每项完成编译、测试、真机探针（可验证路径）后本地提交。

## 1. 任务清单

- [ ] TASK318 文档与基线落盘
- [ ] P0-1 `RemotePolicyService`：策略评估器具名链 + 未知类型/动作/缺必填 fail-closed + `Allowed` 终局 + `Throttle` 语义 + 条件匹配修复 + 测试 + 真机探针
- [ ] P1-1 沙箱顺序统一：`SandboxManager` / `SandboxLifecycleActor` 共用 profile 降级顺序；包装 provider 按 profile 顺序 + 能力过滤；`AllowUnsandboxedCommands=false` 包装失败 fail-closed + 测试
- [ ] P1-2 归档 `Services.Shell.SedValidator` 及旧测试到 `.xxx/`，单一 `SedValidation` 规则源
- [ ] P1-3 `LongRunningTaskRegistry`：显式状态/事件迁移表、统一执行分支、产出 `Stopped`、`NotFound` 与状态分离 + 迁移矩阵测试
- [ ] P2-1 `InformationEntropyGuardian`：具名有序检测层链（两条链）+ 指纹键配置 YAML
- [ ] P2-2 `SecurityPatterns`：Windows 路径规则迁 `security_patterns.yml` + 命名规则 + `TryMatch...` ruleId
- [ ] P2-3 `RetryPolicy`：`retry_policy.yml` + 可重试判定链 + 修复 `RetryableExceptions` 失效
- [ ] P2-4 `McpResultCollapseClassifier`：`collapse_classifier.yml` + 有序分类规则链
- [ ] P2-5 `LlmAutoModeClassifier`：提示词迁 `llm_auto_mode.yml` 模板 + 边界转义/占位符严格校验
- [ ] P2-6 `CommandInterceptionDispatcher`：拦截器顺序走 `command-interceptor-chain` profile 消费点 + 契约文档同步
- [ ] 全量编译、受影响测试组、门禁脚本、真机探针、TASK318 回写与本地提交

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `PolicyRuleEvaluationChain` + 5 个具名 `IPolicyRuleEvaluator` + 严格配置校验 | `RemotePolicyService.EvaluateRule/EvaluateAsync` | ⬜ | ⬜ |
| `SandboxProviderFallback` + 共用 profile 顺序 + 能力过滤包装链 + `ShellSandboxPolicy` 阻断字段 | `SandboxManager` / `SandboxLifecycleActor` / `ShellExecutionMiddleware` / `ShellBackgroundMiddleware` | ⬜ | ⬜ |
| `SedValidator` 旧文件与测试归档到 `.xxx/` | `hands_shell` 旧调用面（无生产引用） | ⬜ | ⬜ |
| `LongRunningTaskState/Event` 迁移表 + 统一执行器 + `StopTaskWithResult` | `LongRunningTaskRegistry` / `TimeoutRecoveryToolHandlers` | ⬜ | ⬜ |
| `ILoopDetectionLayer` 具名层链 + `loop_detection.yml` 指纹键/层顺序 | `InformationEntropyGuardian` | ⬜ | ⬜ |
| `security_patterns.yml` `windows_path_rules` + `TryMatchSuspiciousWindowsPath` | `SecurityPatterns` | ⬜ | ⬜ |
| `retry_policy.yml` + `RetryPolicyData` + `IRetryPredicate` 链 | `RetryPolicyOptions` / `RetryPolicy` | ⬜ | ⬜ |
| `collapse_classifier.yml` + `CollapseClassifierData` + 有序分类规则链 | `McpResultCollapseClassifier` | ⬜ | ⬜ |
| `llm_auto_mode.yml` 提示词模板 + 严格占位符渲染与边界转义 | `LlmAutoModeClassifier` | ⬜ | ⬜ |
| `command-interceptor-chain` 消费点常量 + `_interceptors` 走 `NodeChainOrder` + 文档同步 | `CommandInterceptionDispatcher` / `ICommandInterceptor` / `orders.yaml` | ⬜ | ⬜ |

## 3. 验收记录

（实施后回写测试命令/真实输出、真机探针与门禁结果。）