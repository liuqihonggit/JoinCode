# 0228. 删除保护零件化：YAML 规则、闸门策略链、状态机白名单与纵深同步

> 根因：看门狗治理（ADR 0227 D6）落地后，其方法论是：证据/策略拆为可替换零件 → YAML 管装配 → 显式顺序链式执行 → 状态机只守迁移不变量 → 异常与缺件 fail-closed → 单一数据源。本轮对删除保护全链路（delete_path / file_delete / shell 确认链 / hard gate / path policy / PowerShell guard / supervisor / 软删隔离区 / DeletionJob）做了审计，结论如下。
> 触发条件：涉及「删除保护零件化：YAML 规则、闸门策略链、状态机白名单与纵深同步」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-19 实现；逐项 YAML 真机验收见 TASK312 §5；事件化状态机与可重复真机探针见 TASK316）
- 日期：2026-12-19
- 上游：[ADR 0211](../../../proposed/adr/security_concurrency/0211-deletion-size-facts-defense-in-depth.md)、[ADR 0213](../../../proposed/adr/security_concurrency/0213-execution-tool-registry-and-feature-flag-yaml.md)、[ADR 0214](../../../proposed/adr/security_concurrency/0214-deletion-supervisor-ai-review.md)、[ADR 0215](../../../proposed/adr/architecture/0215-state-machine-backtrack-cancel-resume.md)、[ADR 0227](../architecture/0227-session-level-watchdog-monitor-and-proactive-wake.md)
- 影响面：`DeletionHardGate` / `DeletionGateChain` / `IDeletionGatePolicy` 零件、`DeletionGuardRules`、`DeletionProtectedPathEvaluator`、`DeletionFacts`、`DeletionConfirmNode`、`DeletionPathPolicy`、`DeletionJob`、`PowerShellDeletionGuard`、`FileToolHandlers` / `FileToolHandlersContext`、`resources/guard/deletion_guard.yml`、`resources/composition/services/hooks.yaml`

## 1. 背景与审计结论

看门狗治理（ADR 0227 D6）落地后，其方法论是：**证据/策略拆为可替换零件 → YAML 管装配 → 显式顺序链式执行 → 状态机只守迁移不变量 → 异常与缺件 fail-closed → 单一数据源**。本轮对删除保护全链路（`delete_path` / `file_delete` / shell 确认链 / hard gate / path policy / PowerShell guard / supervisor / 软删隔离区 / DeletionJob）做了审计，结论如下：

| 维度 | 审计前现状 | 本轮同步 |
|---|---|---|
| 抽离 YAML | 阈值与 Shell 危险命令已 YAML 化；但删除路径黑名单、数据库扩展名、敏感目录、编译产物段、PowerShell 删除词表/脚本扫描规则仍硬编码在 4 个类里 | 新增 `resources/guard/deletion_guard.yml` 单一规则源 + `DeletionGuardRules` fail-closed 加载器；四类消费点全部改读它 |
| 链式编程 | `DeletionHardGate.Evaluate` 是 90 行 if 顺序判断，新增/调整规则只能改中央函数 | 拆为 `IDeletionGatePolicy` + 12 个显式 `Order` 策略零件 + `DeletionGateChain` 首命中短路；YAML 注册 12 策略 + 1 链 |
| 纵深防御 | `DeletionHardGate` 与 `DeletionPathPolicy` 各自维护一份路径黑名单，且系统临时目录口径不一致（硬闸把 `%TEMP%` 当 AppData 敏感目录阻断，结构化策略允许） | 新增 `DeletionProtectedPathEvaluator` 统一判定；硬闸与结构化路径策略共用同一份 YAML 规则与临时目录豁免口径 |
| DI / 零件装配 | `DeletionConfirmNode` 与 `FileToolHandlers` 直接 `new DeletionFactsProvider` / 调用静态硬闸，YAML 零件无法替换策略 | `DeletionGateChain`、`IDeletionFactsProvider` 经 `FileToolHandlersContext` 注入；`DeletionConfirmNode` DI 构造接收策略链；静态 `DeletionHardGate.Evaluate` 保留为兼容入口 |
| 状态机 | `DeletionJob` 各 `MarkXxx` 方法各自写 if 判断，迁移白名单分散且不完整（无法查询允许边） | 收敛为单一 `AllowedTransitions` 白名单表 + `CanTransitTo` + `Transit`；所有迁移走同一闸门，保留既有错误文本兼容 |
| 失败语义 | 硬闸纯 if 分支无零件级异常隔离；YAML 缺表/空表可能静默变成空规则 | 必需策略缺失、策略抛异常、链走完无决策一律 **Block fail-closed**；YAML 空表/非法正则加载即抛错 |
| PowerShell 直拦 | 词表与脚本扫描 token 硬编码；脚本扫描是 `Contains(" rm ")` 形式，`(rm x)` / `;ri` 等标点边界会漏 | 词表与脚本正则来自 YAML；按词/语句边界 + `.NET Delete` API 扫描，正则超时按 fail-closed 阻断 |
| 看门狗 | 删除执行/扫描可能挂死，但不存在单独的删除看门狗循环 | **不重复造第二个常驻循环**：删除工具的挂死由通用 `ToolTaskWatchdogMonitor`（ADR 0227，全部工具后台准入）统一监控并主动唤醒；删除保护自身负责同步链完整性与 fail-closed，异常写 `[DELETION-GUARD]` 诊断。若未来出现跨调用的异步删除作业，再复用 ADR 0227 的 Registry + HostedService 模式 |

## 2. 行为流程图

```mermaid
flowchart TD
    A["删除入口：delete_path / file_delete / shell 删除 / PowerShell"] --> B["路径前置策略 DeletionPathPolicy / PowerShellDeletionGuard / Bash 防御步骤链"]
    B --> C["事实采集 DeletionFactsProvider（单一真相源）"]
    C --> D["DeletionGateChain 按 Order 执行 IDeletionGatePolicy 零件"]
    D --> E{"链是否完整 / 策略是否异常"}
    E -->|缺必需零件 / 抛异常 / 无决策| F["Block fail-closed + [DELETION-GUARD] 诊断"]
    E -->|正常| G["首个决策短路：Block / RequireConfirm / Allow"]
    G --> H{"审批与授权（Ask / Supervisor / 自确认指纹）"}
    H -->|通过| I["DeletionJob 白名单状态机：Approved → Executing → Verified/Partial/Failed"]
    I --> J["软删 .jcc/trash 或编译产物直删 + 执行后校验 + 审计"]
```

## 3. 决策

- **D1 — 删除规则单一真相源 `deletion_guard.yml`，加载 fail-closed。**
  `resources/guard/deletion_guard.yml` 内嵌为 `JoinCode.Guard.deletion_guard.yml`，由 `DeletionGuardRules`（Guard.Hooks）解析。
  覆盖 `protected_paths`（deny 段 / 数据库扩展名 / 敏感用户子目录 / 临时目录豁免）、`build_artifact_segments`、`powershell`（删除命令、编码/脚本/递归/过滤旗标、脚本删除正则）。
  任何表缺失或为空、version 非 1、正则非法直接抛错；禁止消费点再维护私有硬编码副本（`DeletionFacts`、`DeletionHardGate`、`DeletionPathPolicy`、`PowerShellDeletionGuard` 已全部迁移）。
- **D2 — `DeletionGateChain` 策略链零件化，YAML 装配 + 显式顺序 + fail-closed。**
  接口 `IDeletionGatePolicy` 只有 `Name` / `Order` / `TryEvaluate(context, out decision)`；12 个默认策略按 10~120 显式排序
  （ReparsePoint 目标 → ReparsePoint 子树 → 受保护路径 → 枚举不完整 → 不可核验 → 编译产物放行 → 容量硬阈 → 文件数硬阈 → 容量软阈 → 非空 → 截断/祖先 → 空目标放行）。
  `DeletionGateChain` 按 `Order` 排序后执行、首命中短路；**必需策略缺失**（例如 YAML 把 `protected-path` 误禁用）、**单策略抛异常**、**链走完无决策** 一律返回 Block（fail-closed），防止“关掉一个零件 = 静默放行”。
  `resources/composition/services/hooks.yaml` 按 `service/IDeletionGatePolicy` 多实现规则注册 12 个策略与 `service/DeletionGateChain`，复用 `ServicePartPolicy.IsEnabled` 零件启停；`FileToolHandlersContext.FromServiceProvider` 与 `DeletionConfirmNode` DI 构造接收策略链，静态 `DeletionHardGate.Evaluate` 保留为默认链兼容入口。
- **D3 — 受保护路径判定收敛到 `DeletionProtectedPathEvaluator`。**
  shell 硬闸与结构化删除工具共用同一套路径黑名单；系统临时目录豁免统一为“只跳过系统目录/敏感目录保护，盘根/`.git`/数据库仍阻断”，消除两套口径漂移。
- **D4 — `DeletionJob` 单一迁移白名单表（TASK316 升级为事件化迁移表）。**
  初版 `AllowedTransitions: FrozenDictionary<DeletionJobState, FrozenSet<DeletionJobState>>` 表达全状态图；TASK316 按 ADR 0040 升级为 `TransitionTable: FrozenDictionary<DeletionJobTransitionKey(State, Operation), NextState>`，全部 `MarkXxx` 统一走 `Apply(operation, reason)`，`AllowedTransitions` 的可达集合由事件表推导（`CanTransitTo` 兼容查询保留）。每次成功迁移追加 `DeletionJobTransition` 轨迹并暴露 `History` / `StateTrail`，待授权诊断带 `stateTrail`（`Draft -> Evaluated -> AwaitingApproval`）；外显错误保留“不能进入 X”并追加“非法状态迁移”、操作名与当前轨迹。回退/取消/过期与终态语义不变。
- **D5 — PowerShell 删除防御数据化 + 边界正则。**
  `PowerShellDeletionGuard` 的删除命令/旗标/递归/过滤词表与脚本扫描正则全部来自 `DeletionGuardRules.Default.PowerShell`；脚本扫描覆盖标点边界（`(rm x)`、`;ri`）与 `[System.IO.File]::Delete` / `[System.IO.Directory]::Delete`，扫描超时按 fail-closed 阻断。
- **D6 — 纵深防御与看门狗边界。**
  删除保护是同步拦截链，不新增独立看门狗循环：删除工具的执行/枚举挂死由通用 `ToolTaskWatchdogMonitor` 覆盖（后台任务健康态 + 主动唤醒 + 恢复），删除保护自身用“缺件/异常 fail-closed + `[DELETION-GUARD]` 诊断 + 既有审计与主管审核”保底。职责不重叠、不增加第二套生命周期。
- **D7 — 不改变现有安全和审批语义。**
  `DeletionConfirmNode` 的 Ask 授权、确认码、supervisor 审核、软删隔离区、审计日志、执行后校验与 `DeletionJob` 既有可达路径保持不变；本轮只同步架构与数据源，并修复路径口径漂移与 PowerShell 扫描边界漏洞。

## 4. 替代方案（已拒绝）

| 方案 | 拒绝原因 |
|---|---|
| 把整个 `DeletionHardGate` 翻译成 YAML 工作流 DSL | 删除判定是固定顺序的强安全规则，不是可编排业务流程；DSL 难以静态证明缺件 fail-closed，调试成本高 |
| 新增删除专用常驻看门狗循环 | 删除工具已纳入通用 ToolTaskWatchdog 后台健康监控；重复循环会引入第二套生命周期与状态清理问题 |
| 继续保留 `DeletionHardGate` 与 `DeletionPathPolicy` 两份黑名单 | 已实证口径漂移（临时目录豁免），任何安全规则双份维护最终都会分叉 |
| 禁用策略零件时静默跳过该规则 | 等于 YAML 一行配置就能关闭安全层；必须 fail-closed 阻断并暴露缺失策略名 |
| 保留 PowerShell 字面子串扫描 | 标点边界（`(rm x)`、`;ri`）可绕过；正则来自 YAML 且带超时更可控 |

## 5. 验收判据

- [x] 单测：`DeletionGateChain` 顺序/首命中/缺必需策略 fail-closed/策略异常 fail-closed/自定义扩展；YAML 加载与缺表/空表抛错；统一路径判定（临时目录允许、临时目录下 `.git`/数据库仍阻断）；`DeletionConfirmNode` 走注入链；`DeletionJob` 白名单查询；PowerShell 标点边界/`.NET Delete` 脚本命中与非删除放行。
- [x] 真机：`jcc --dump-nodes --json` 出现 13 个新零件且 `serviceCount=936`；`jcc mcp_call delete_path` 干跑显示正常硬闸提示（证明 DI 链完整）；`.git` 目标被 `delete_path` 与 `bash` 两通道阻断且 shell 输出新统一路径原因；PowerShell 删除命令被直拦。
- [x] 真机 YAML 逐条（2026-12-19 补测，详见 TASK312 §5）：`deletion_guard.yml` 全部条目逐项经重建后的 `jcc mcp_call delete_path/file_delete/bash/powershell` 验证生效——`.git`、5 个数据库扩展名、7 个敏感用户子目录、临时目录豁免、7 个编译产物段、7 个 PowerShell 删除命令、2 个编码旗标、`-File`、3 个递归旗标、3 个过滤旗标、3 条脚本正则全部命中/放行符合预期，未发现失效项。
- [x] 真机策略链与状态机（2026-12-19 补测）：13 个零件齐全；`protected-path` / `build-artifact-allow` / `hard-size` / `hard-file-count` / `caution-size` / `non-empty` / `empty-target-allow` / `incomplete-scan` / `reparse-point-target` / `reparse-point-subtree` 经夹具与阈值参数真实触发；`delete_path` 预览、审批拦截、自确认指纹不一致、`file_delete` 预览均符合预期。
- [x] 门禁：服务分类基线同步（1074 → 1087）、PartCatalog、StyleGate、NullForgivingBudget、LineEndings、AdrNumbering、TaskNumbering、HonestyChecklist、NoWarnCentralized、BuildCoverage、ExplicitOrder、ArchitectureGate Validate 全绿；全仓编译 0 错误 0 警告。
- [x] 真机可重复探针（TASK316，2026-12-19）：`python non_deliverables_tools/scripts/task314_deletion_guard_probe.py` → `passed=60 failed=0 skipped=0`（约 23.3s）。`DeletionJob` 事件表/轨迹 3 条单测新增并通过；真机未授权 `delete_path` 输出 `状态轨迹：Draft -> Evaluated -> AwaitingApproval`。跨进程持久化审批票据留作后续独立 ADR（shell 一次性授权仍由 `PermissionApprovalScope` 承担）。
- 说明（本轮未构造真机场景，仍由单测覆盖）：`unverifiable-scan` 的 ACL 拒绝、`truncation-or-ancestor` 的截断场景、`Approved→Executing→Verified` 需人类 Ask 授权的实际执行链路（本轮不绕过审批），详见 TASK312 §6。
