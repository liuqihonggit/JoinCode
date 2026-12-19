# DSG062 — 全仓模式化深挖审计：规则 YAML + 显式链 + 纵深防御

> 状态：**调研完成，待分批实施（2026-12-19）** · 仓库：`D:\project\w1` · 上游方法论：ADR 0228（删除保护规则链）、ADR 0202（声明式组织推广）、ADR 0036（纵深防御 L1-L10）、ADR 0196（安全 fail-closed）、ADR 0047（统一危险分级）、DSG053（统一权限判定）、TASK314（删除作业事件化）
>
> 本轮只做审计与方案收敛，**未修改任何产品代码**；文件行号与资源计数均为 2026-12-19 工作树快照。

---

## 0. 结论（先看这里）

这套「规则数据进 YAML + 策略拆零件 + 显式顺序链式执行 + 异常/缺件 fail-closed + 生命周期状态机」的方法论在仓库里**不是孤例，已经有多个成型样板，但只覆盖了 guard 的一部分**。仍有一批核心安全判定把规则表、顺序表或分支矩阵硬编码在 C# 数组与 `if`/`switch` 中，其中一处存在可直接利用的 SSRF 规则缺口。

| 编号 | 对象 | 现状一句话 | 状态机适用 | 优先级 | 预估 |
|------|------|-----------|-----------|--------|------|
| P0-1 | `PrivateNetworkGuard`（SSRF） | 私有地址段硬编码且不完整，缺 `100.64.0.0/10` 等保留段 | 否 | **P0** | 0.5–1 天 |
| P1-1 | `WriteDefense` 写入防御链 | 已有链式构建器，但 6 处调用点手工拼步骤且组合有漂移 | 否 | **P1** | 1–2 天 |
| P1-2 | `PsSecurityChecker` | 24 个检查器硬编码数组决定顺序与集合 | 否 | **P1** | 1–2 天 |
| P1-3 | `DangerousCommandProtectionMiddleware` | 模式 × 危险等级矩阵写在两个 `switch` 里，未知模式静默穿透 | 否 | **P1** | 1–2 天 |
| P1-4 | `PathPermissionChecker` | 9 步决策链与 7 个内部可读目录硬编码 | 否 | **P1** | 2 天 |
| P1-5 | Bash 规则注册表 | 6 项预检 + 20 项正则检查分散在手写数组，5 个 CheckId 重叠 | 否 | **P1** | 1–2 天 |
| P2-1 | `SedValidation` | 允许表/拒绝表与危险标志硬编码 | 否 | P2 | 1 天 |
| P2-2 | `CommandDangerClassifier` | 部分数据已 YAML 化，Git/删除/解释器 heuristic 仍在代码里 | 否 | P2 | 2–3 天 |
| P2-3 | `AutoModeClassifier` | 6 步首命中规则在 `if` 链里，没有规则名与轨迹 | 否 | P2 | 1 天 |
| P2-4 | `CompactOutputGuard` | 5 步校验顺序与三组关键词硬编码 | 否 | P2 | 0.5–1 天 |
| P2-5 | `ToolHealthMonitor` | 健康状态是分数/计数隐式推导，阈值硬编码 | **是（隐式 → 显式）** | P2 | 2 天 |

**最值得先做的三件事**：P0-1（安全缺口真实、改动面小）→ P1-1（复用已验证的 `BashDefense` 模式，收益直观）→ P1-3（权限主闸门的模式矩阵和 fail-closed 缺口）。

**关于状态机**：绝大多数候选是「单次请求内、无跨请求生命周期」的决策链，硬上状态机只会增加理解成本；真正适合状态机的是 `ToolHealthMonitor` 这类有跨事件生命周期的对象（与已完成的 `DeletionJob` 同型）。**不要为了模式统一而把纯函数策略链改成状态机。**

---

## 1. 审计范围与方法

- 按 AGENTS 文档协议读取 `docs/README.md` 与上游设计/规范（ADR 0202、0036、0047、0196、0228、DSG053、TASK314）。
- 扫描 `modules/` 下生产代码（排除 `_tests`/`tests`/生成物），按「策略/守卫/校验器/分类器/过滤器/权限」文件名与「硬编码字符串集合、字面量正则、长 `if` 链」三类信号筛选候选。
- 资源盘点（当前工作树）：`resources/guard` **32** 个 `.yml`；`resources/composition/services` **48** 个 `.yaml`；`resources/composition/nodes` **9** 个 `.yaml`；`resources/composition/pipelines` **1** 个 `.yaml`；`resources/profiles` **14** 个 `.yml`；`resources/config/feature_flags` **16** 个 `.yml`。
- 判定一个领域值不值得模式化，用四个问题：
  1. 规则/阈值是否在多处各写一份，改一处漏一处？
  2. 顺序是否只存在于 C# 数组/`if` 链里，既不能审计，也没有命中规则诊断？
  3. 文件缺失、YAML 非法、规则缺件、未知枚举值时，是 fail-closed 还是静默放行？
  4. 是否存在跨请求生命周期状态，需要显式迁移约束（状态机适用性）？

> 本轮是审计，不做编译/真机验收；各候选的「验收建议」是下一批实施时的执行清单，不代表已执行。

---

## 2. 已经成立的样板（照着抄，不要重新发明）

| 样板 | 当前机制 | 可复用的经验 |
|------|---------|-------------|
| 删除保护 | `resources/guard/deletion_guard.yml` → `DeletionGuardRules` 严格加载；`DeletionGateChain` / 各 `Node` 显式顺序；`DeletionJob` 事件迁移表 + `History`/`StateTrail`；TASK314 60 项真机探针 | 数据、顺序、迁移、诊断四件事分开治理 |
| Bash 防御 | `BashDefenseService` 7 个 node，顺序由 `resources/profiles/base/guard.yaml:41` 的 `bash-defense-chain` 消费点经 `NodeChainOrder.Order` 决定，代码保留 `DefaultStepOrder` 兜底；`BashDefense.Begin().Then().ExecuteAsync()` 短路 | 部署顺序进 profile；代码默认顺序只作 bootstrap/测试 |
| 命令守卫 | `CommandInterceptionDispatcher` 的 `ICommandGuard` 从 `guard.yaml:8` 的 `command-guard-chain` 取顺序；安全关键拦截器异常 fail-closed | 守卫顺序声明化；注意拦截器仍是代码 `Priority` 排序（见 §4 末） |
| 写入防御 | `WriteDefense` 构建器 + 独立 node；`WriteDefenseService` 薄编排 | 链已经有，缺的是「链路装配声明化」（见 P1-1） |
| 严格 YAML 加载 | `ToolExecutionPolicy.Parse` 缺 `schema_version`/非法值/缺预算直接抛；`CliToolPolicyLoader` 拒未知字段/未知能力；`CliPermissionAnalyzer` 编译期做源码参数与 YAML 策略双向对账 | 新 YAML 一律严格解析 + 缺件 fail-fast，不静默兜底 |
| 工具安全分类 | `ToolClassification` 读取 `[SecurityClass]` 源码生成器产物 `ToolSecuritySets` | 能由特性生成的静态集合，不要再手写一份 |

---

## 3. 优先级总表

见 §0。落地建议顺序：**P0-1 → P1-1 → P1-3 → P1-2 → P1-4 → P1-5 → P2 按收益挑做**。P1-4（路径权限）风险最高，放在有黄金用例之后做；P2-5 作为唯一状态机候选独立评估。

---

## 4. 候选详细分析

### P0-1 `PrivateNetworkGuard`：SSRF 私有网段表硬编码且不完整

- **证据**：`modules/cognition/hands_web/web/services/PrivateNetworkGuard.cs`
  - L15-20 硬编码 IPv4 段前缀数组（127/8、169.254/16、10/8、172/16-31、192.168/16、0/8 另写判断）；
  - L93-113 `IsPrivateV4` 只判上述 6 类；L115-140 `IsPrivateV6` 只判 `::1`、`fc00::/7`、`fe80::/10`、`ff00::/8`；
  - 唯一入口 `ValidateHost`（L26 起）被 `WebFetchMiddleware.cs:117` 与 `WebSsrfGuardMiddleware.cs:41` 双闸消费（ADR 0196），重定向逐跳复检已具备。
- **缺口**：
  - IPv4 漏掉 `100.64.0.0/10`（RFC 6598 共享地址空间，**阿里云元数据 `100.100.100.200` 就在此段**）、`192.0.0.0/24`、`192.0.2.0/24`、`198.18.0.0/15`、`198.51.100.0/24`、`203.0.113.0/24`、`224.0.0.0/4`（组播）、`240.0.0.0/4` 与 `255.255.255.255`、`192.88.99.0/24`；
  - IPv6 漏掉 `::/128`（未指定地址）、`fec0::/10`（站点本地，已废弃但仍可能被路由）、`2001:db8::/32`、`100::/64`；若部署环境有 NAT64，`64:ff9b::/96` 未映射回 IPv4 判定；
  - 段表只在代码里，新增保留段必须发版；没有命中段/规则 ID 的诊断，测试只能逐个手写。
- **建议**：
  - 新增 `resources/guard/ssrf_guard.yml`（`schema_version` / `denied_ipv4_cidrs` / `denied_ipv6_cidrs` / `dns_fail_closed: true` / 可选 `denied_hostnames`），用严格加载器解析并预编译为前缀树或 `IPNetwork` 比较器；YAML 缺失/为空/含非法 CIDR/未知键 → 启动抛错（fail-closed，不允许回落「只放行公网」的空表）；
  - 把判定拆成有名链：`host 非空 → IP 字面量规范化（IPv4-mapped/NAT64）→ CIDR 命中 → DNS 解析 → 所有解析地址 CIDR 命中`，每步产出 `PolicyDecision`（`RuleId` + `MatchedCidr` + `ReasonCode`）；DNS 失败/零地址保持拒绝；
  - 测试：逐段覆盖全部 IPv4/IPv6 保留段（含 `100.100.100.200`、`::`、组播/广播、mapped IPv6、NAT64 样例）、DNS 失败、零地址、非法 YAML/缺表；真机可用 `jcc` 调用 `web_fetch` 指向 `http://100.100.100.200/` 验证在发起网络前被拒绝并给出命中段。
- **状态机**：不需要。

### P1-1 `WriteDefense`：链式构建器已有，但链装配散落在 6 处调用点

- **证据**：
  - `modules/cognition/hands_core/tool_handlers/dev_tools/handlers/FileToolHandlers.Edit.cs:20-31`（Edit 11 步）、`Edit.cs:334-338`（BatchEdit 7 步，未含 `RejectIdenticalStrings` 与 settings/keyword/doctor 校验）；
  - `FileToolHandlers.Write.cs:68-83`（`RunWriteDefenseAsync` 按布尔条件动态插入 `RejectNotebookEdit` / `CheckTeamMemSecrets`）；
  - `FileToolHandlers.Patch.cs:28-34`（6 步）、`Delete.cs:45-47`/`152-153`、`DeletePath.cs:53-55`；
  - `WriteDefense.cs` 只提供 `Begin/Then/ExecuteAsync`，本身不知道「哪些操作必须有哪些步骤」。
- **缺口**：步骤集合与顺序是每个 handler 自己拼的；新增/调整防御步骤要靠人工对齐所有写类工具，组合差异（哪些是刻意、哪些是漏配）无法从一份声明里审出来；拒绝诊断也不知道走到了哪一步之前。
- **建议**：
  - 在 `resources/profiles/base/guard.yaml`（或 hands 对应 profile）增加消费点 `write-defense-chain`，按 `operation`（write/edit/batch-edit/patch/delete/delete-path）声明有序 node 列表与优先级；`WriteDefenseService` 通过 profile 解析出步骤集合，`failFastOnMissing: true`（同步在 `Verify-FailFastConsumers.py` 登记该调用点）；
  - 保留 `WriteDefense.Begin().Then()` 作为通用构建器与单测/特殊工具兜底；生产 handler 只声明操作类型，不再手拼；
  - 强制步骤校验（如 `RejectUncPath`、`ResolveSandbox`、`RequireReadBeforeWrite`、`GuardStaleWriteAsync`、`BackupBeforeWriteAsync`）在启动期检查，缺一即抛；每个操作的实际步骤序列可被 `jcc` 诊断或测试断言；
  - 拒绝结果附带 `stepId` 与已执行步骤轨迹，便于真机定位「是哪层挡的」。
- **验收建议**：为每个操作固化步骤序列表测试；缺 mandatory step 的配置解析必须抛错；真机 `file_write`/`file_edit`/`file_patch` 各验证一次拒绝诊断含 stepId。
- **状态机**：不需要（单请求短路链）。

### P1-2 `PsSecurityChecker`：24 个检查器硬编码顺序数组

- **证据**：`modules/guard/guard_security/power_shell/core/PsSecurityChecker.cs`
  - L17 `CommandIsSafe` 先解析失败返回 `Ask`，再构造 `PsCheckContext`；
  - L32-58 手写 `Func<PsCheckContext, PsSecurityResult>[] validators`（24 个 `CheckXxx` 方法）；按数组顺序执行，命中 `Ask` 即短路返回；
  - 调用点在 `modules/guard/guard_security/power_shell/core/PsPermissions.cs:54`；
  - `resources/guard/ps_*.yml` 已有 7 份词表/白名单（别名、危险 cmdlet、模式校验、只读校验、AST 解析器、cmdlet 路径、CLM 类型），但**规则清单、顺序、启用状态不在 YAML**。
- **缺口**：新增/调整检查器必须改 C# 数组；哪些规则启用、顺序如何无声明可查；命中结果只有消息，没有稳定 `RuleId` 供测试/审计/前端展示；若某个检查器内部抛异常，当前没有显式「安全规则异常 → Ask」的兜底语义（需要核查每个 `CheckXxx` 的异常路径）。
- **建议**：
  - 新增 `resources/guard/ps_security_rules.yml`：`rules: [{id, order, required, enabled}]`（`id` 与现有检查器一一对应，短横线命名如 `invoke-expression`、`encoded-command`、`wmi-process-spawn`）；加载器校验重复 `order`/重复 `id`/未知键、缺失必填项直接抛；
  - 每个检查器成为有 `Id`/`Order` 的规则对象，或保留静态方法 + 注册表映射，由统一 `PsSecurityRuleChain` 执行；启动期做 `YAML id 集合 ↔ 已注册实现集合` 双向断言，缺实现或 YAML 多出未知 id → 抛错；
  - `PsSecurityResult` 增加 `MatchedRuleId`（可选）与轨迹列表；解析失败仍 `Ask("Could not parse...")`；规则内部异常按安全默认值 `Ask` 处理而非吞掉返回 `Passthrough`；安全关键规则不允许被普通 `enabled: false` 静默关闭（如保留开关必须走 `JccFeatureFlags` 并打审计诊断）；
  - 测试：规则顺序短路（前序 Ask 不被后续覆盖）、YAML 缺项/多项/非法均失败、每个现有 CheckId 至少一个输入样例；真机 `JCC_USE_POWERSHELL_TOOL=1` 下用 PowerShell 工具触发至少一个 Ask 规则并核对诊断里的规则 id。
- **状态机**：不需要。

### P1-3 `DangerousCommandProtectionMiddleware`：模式 × 危险等级矩阵分散，未知模式静默穿透

- **证据**：`modules/guard/guard/permission/middlewares/DangerousCommandProtectionMiddleware.cs`
  - L49-65 `InvokeAsync` 串行调用 `TryHandleModePrechecksAsync` → `TryHandleNonShellOperationAsync` → 取 shell 命令 → `DetectRisks` → `HandleRisks`；
  - L313-347 `HandleRisks`：先取最高优先级风险与 `ICommandRiskHandler`，`Dangerous` 级无条件拒绝，然后 `switch (context.CurrentMode)` 分派到 Auto/Ask/Plan/Unattended 四个 `HandleXxxModeAsync`，`default: break;` 不做任何决定；
  - 另有一处 L218 的删除流程 `switch (context.CurrentMode)`，`default` 同样无动作；L305 静态取 `PermissionConfig.CreateDefault().DangerousCommandPatterns`（与 `DangerousCommandCatalog` 同源，但默认列表在静态初始化时固化）；
  - L75-90 在 Bypass/Unattended 模式下另有 `TryRejectDangerousInBypass` 红线分支。
- **缺口**：
  - 「模式 × 危险等级 → 动作」的矩阵写成 4 个方法 + 两个 `switch`，没有一张可核对的表；新增 `PermissionMode` 或调整某个等级在某模式下的行为容易漏改；
  - `default: break` 使未知/未来枚举值落入后续管道（可能由后续中间件放行），不满足安全关键决策的 fail-closed；
  - 前置检查之间没有命名与轨迹，难回答「是卡在预检、删除分支还是风险分派」。
- **建议**：
  - 抽 `resources/guard/permission_decision_matrix.yml`（如 `mode` × `danger_level` → `action: allow | ask | deny | audit_only` + `audit_result`）并严格加载；Bypass 的「黑灯红线」保持独立硬规则（不放进可配置矩阵里被误改），矩阵只覆盖 `HandleRisks` 与删除流程的常规分派；
  - 未知 `mode` / 未知 `level` / 缺失矩阵行 → **Deny 或 Ask（fail-closed）** 并记录诊断，不允许 `default: break` 静默继续；
  - 把 `InvokeAsync` 的预检拆成有序 `IPermissionPrecheck` 链（命名：`mode-precheck`、`non-shell-delete`、`shell-command-detect`、`bypass-redline`、`risk-dispatch`），保留现有顺序，命中即短路并带 `precheckId`；删除流程单独作为一条命名规则不再散落 switch；
  - 保留 `ICommandRiskHandler` 生成人类文案；矩阵缺失时使用通用拒绝/确认文案但仍必须产出 `context.Result`；
  - 测试：5 个模式 × 4 个等级的完整组合（含 `Unattended`、`Plan`、`Bypass` 前置）、非法枚举值 fail-closed、矩阵 YAML 缺字段/非法动作抛错；真机用 `jcc` 对安全命令与危险命令做权限决策（不执行真实删除），核对诊断里的 precheck/action。
- **状态机**：不需要（模式是请求上下文输入，不是生命周期状态）。

### P1-4 `PathPermissionChecker`：9 步决策链与内部可读目录硬编码

- **证据**：`modules/guard/guard_permission/core/PathPermissionChecker.cs`
  - L132-174 `CheckReadPermission`：路径规范化 → `CheckReadPathSafety`（UNC/可疑 Windows 路径）→ `CheckReadRuleOverrides`（deny 先于 ask）→ 调用 `CheckWritePermissionInternal` 判断编辑隐含读 → 工作目录 → `CheckInternalReadablePath` → Read allow 规则 → 外部路径存在性/乱码检查 → 默认 Ask；
  - L244-285 `CheckWritePermissionInternal`：UNC → 可疑 Windows 路径 → Edit deny → Edit ask → 工作目录 → Edit allow → 默认 Ask；
  - L427-470 `CheckInternalReadablePath` 连续 7 个 `if` 硬编码内部目录：`projects`、`tasks`、`teams`、`plans`、`tool-results`、`sessions`、`memdir`，每条都带独立文案；
  - L68-115 规则来自 `PermissionConfig` 的 tool rules（用户设置来源，必须保留）。
- **缺口**：9 步顺序只存在于方法调用顺序和注释里；内部可读目录是硬编码 `Path.Combine` 列表；结果没有 `PolicyId`/轨迹，诊断只能看到最终文案；新增内部目录或调整某步优先级要改核心权限类，回归风险高。
- **建议**：
  - 新增 `resources/guard/path_permission.yml` 仅收口**内建**部分：`internal_readable_dirs: [{id, relative_path, reason}]`（相对 `_appDataRoot`，7 项迁入并保留原中文文案作为 `reason`）以及读/写两条决策链的有名策略顺序元数据；用户规则仍从 `PermissionConfig` 来，不混入内嵌 YAML；
  - 引入 `IPathPermissionPolicy` 链（`unc-path`、`suspicious-windows-path`、`read-deny-override`、`read-ask-override`、`write-implies-read`、`working-directory`、`internal-readable-dirs`、`read-allow-rule`、`external-path-existence`、`default-ask`），每步返回 `Stop(result)` 或 `Continue`，结果带 `policyId` 与已过步骤轨迹；**显式 deny 必须先于任何隐式 allow** 的黄金顺序用测试锁死；
  - fail-closed：YAML 缺失/空表时内部可读白名单为空（退化为更严格 Ask），不是抛错后放行；目录路径做边界判断（保持现有 `IsPathUnderDirectory` 段边界语义，防止 `team-memories-evil` 同类前缀绕过）；
  - 测试：用现有测试补 9 步优先级黄金用例（deny 规则 vs 工作目录、ask 规则 vs 编辑隐含读、内部目录边界、UNC/ADS/短名/尾部点）；真机验证工作目录外读取 Ask、内部会话/任务文件读取 Allow、deny 规则优先。
- **状态机**：不需要。

### P1-5 Bash 规则注册表：预检层 + 正则层两套手写数组，CheckId 重叠且顺序分散

- **证据**：
  - `modules/abstractions/guard/security/shell/bash/BashPreCheckRegistry.cs:46-54` 手写 6 项 `All`；`BashAstSecurityWalker.PreChecks.cs:5-8` 逐项匹配，命中返回 `TooComplex`；
  - `modules/guard/guard_security/services/bash_validation/BashRegexCheckRegistry.cs:17-172` 手写 **20** 个 lambda 检查项 `All`；`BashSecurityValidator.cs:36-44` 逐项执行并在 `CommandSubstitution` 上跳过安全 heredoc；
  - 两个数组有 5 个重叠 CheckId：`ControlCharacters`、`UnicodeWhitespace`、`BackslashEscapedWhitespace`、`BraceExpansion`、`ZshDangerousCommands`；
  - `resources/guard/bash_regex_checks.yml` 已承载部分正则与词表（`BashRegexChecksData`），但规则顺序、消息、层归属、开关仍不在数据里。
- **缺口**：同一类规则分散在预检层/AST 层/正则层，每个层的顺序和短路点各写各的；新增或调整一条规则要同时改枚举、数组、消息和测试；没有统一规则 ID 轨迹；两层重叠关系靠人记住，后续很容易出现「预检放过、正则也漏」。
- **建议**：
  - 扩展现有 `resources/guard/bash_regex_checks.yml` 或在同目录新增 `bash_security_rules.yml` 作为**统一规则清单**：每条含 `id`（对应 `BashSecurityCheckId`）、`layer`（`precheck` / `regex` / `semantic`）、`order`、`message`、可选 `pattern_key`；迁移现有消息文本，正则仍放原 YAML 或规则键引用；
  - 实现保留为 C# 命名函数/规则对象（YAML 不放 lambda）；启动/静态构造时校验 YAML 与已实现规则集合双向一致、同层 `order` 不重复、必检项齐全，缺件/未知 id 直接抛；
  - **保留纵深分层语义**：预检 → AST 语义 → 正则逐层短路不变，不因为统一清单而合并掉一层；只把「有哪些规则、顺序、消息、层」变成单一数据源；
  - 在 `BashSecurityResult`/预检结果里带 `ruleId` 与层信息；测试覆盖两层各自顺序、重叠 CheckId 的意图与短路、未知/重复/缺项配置失败；真机用 `jcc` shell 工具跑安全/可疑命令（如命令替换样例、纯 `echo`）核对规则 id（避免执行破坏性命令）。
- **状态机**：不需要。

### P2-1 `SedValidation`：允许表/拒绝表硬编码在 495 行分片代码中

- **证据**：`modules/abstractions/guard/security/shell/core/SedValidation.cs` L13 `IsAllowedByAllowlist`（行打印/替换两种模式）、L46 `ContainsDangerousOperations`（非 ASCII、花括号、换行、注释、`!`、`~`、反斜杠技巧）、L134 `IsSedCommandSafe` 双层防线；`SedValidation.Checks.cs`（495 行）含 `ContainsDangerousFlagCombo`、`IsSafePrintingFlag` 等标志/分隔符判定；调用侧还有 `modules/cognition/hands_shell/shell/services/SedValidator.cs` 适配层。
- **缺口**：安全标志、危险标志组合、反斜杠分隔符集合、危险 sed 命令词表全是代码字面量；双层链顺序与拒绝原因不可观察。
- **建议**：新增 `resources/guard/sed_validation.yml`（`safe_print_flags`、`safe_substitution_flags`、`dangerous_flag_combos`、`dangerous_chars`、`dangerous_operators`、`allowed_commands` 等），`SedValidation` 保留纯逻辑函数但数据全部从严格加载器读取；把允许表→拒绝表拆为命名步骤并返回 `reasonCode`；缺表/空表 fail-closed（拒绝，不是按 allowlist 通过）。
- **状态机**：不需要。**验收**：现有 sed 安全用例全过 + YAML 缺失/污染时拒绝 + 真机 sed 只读命令放行/写文件命令 Ask 或拒绝。

### P2-2 `CommandDangerClassifier`：数据已部分 YAML 化，剩余 heuristic 仍在代码里

- **证据**：`modules/guard/guard_danger_classification/CommandDangerClassifier.cs`（约 677 行，不含测试）L168 `EmbeddedCommands`（解释器嵌入命令展开）、L282 `AllPipelineTargetsAreReadOnly`、L493 `IsGitReadOnlySubcommand`、L539 `IsGitIrreversibleSubcommand`、L580 起路径/删除/管道/重定向判断；已有 `resources/guard/danger_commands.yml`（`DangerCommandData`）与 `danger_rules.yml`（`DangerRuleData` / `DangerousCommandCatalog`）。
- **缺口**：Git 子命令白名单/不可逆清单、解释器列表、删除命令与标志启发式、路径危险级别仍散在分类器代码与 YAML 两处；分类过程是按条件顺序返回的隐式规则链，缺少「命中哪条规则 + 为什么升级到该等级」的轨迹。
- **建议**：把可枚举的表（Git 只读/不可逆子命令、解释器、删除命令与危险旗标语义、管道/重定向例外）迁入 `danger_rules.yml` 并严格加载；分类器拆为有序 `IDangerSignalRule`（直接命令表 → 间接/嵌入展开 → 管道只读判断 → Git 规则 → flag/path 规则 → 删除启发式 → 默认未知），返回 `Signal` + `RuleId` + `Level`；解析异常/未知输入保持 fail-closed（`Unknown`/需干预，不降为 `Safe`）。
- **状态机**：不需要。**风险**：核心分类器测试面大，先把 YAML 数据搬完并写快照测试，再拆规则链；建议独立 TASK。

### P2-3 `AutoModeClassifier`：6 步首命中规则写在 `if` 链，缺少规则名

- **证据**：`modules/guard/guard_security/services/classifiers/AutoModeClassifier.cs:140-168` 依次判断：只读工具/读操作 → `delete_path` dry-run 预览 → 危险命令模式（正则来自 `DangerousCommandCatalog.DangerousCommandPatterns`）→ 敏感工具 → 敏感路径 → 安全写入/写操作 → 默认中等风险需确认；工具集合已验证由 `SecurityClassGenerator` 从特性生成。
- **缺口**：首命中优先级只在 `if` 顺序里；`ClassificationResult.Reason` 是文案而非稳定规则 id，审计/回放/AI Judge 对接时难以结构化引用；新增规则只能插 `if`。
- **建议**：抽出 `IAutoModeRule` 有序链（规则 id：`read-only`、`delete-preview`、`dangerous-command`、`sensitive-tool`、`sensitive-path`、`safe-write`、`default-medium`），前 6 步规则判定逻辑保留 C#，工具集合继续读生成器产物；规则顺序/启用可在 `resources/guard/llm_auto_mode.yml` 或新 `auto_mode_rules.yml` 声明并严格校验；结果增加 `RuleId` 与规则轨迹，默认分支显式 `RequireConfirmation`（fail-closed）。
- **状态机**：不需要。**验收**：逐条优先级黄金用例 + 规则 id 断言 + 真机 auto 模式安全命令/危险命令（不执行）决策诊断。

### P2-4 `CompactOutputGuard`：压缩摘要校验顺序与关键词表硬编码

- **证据**：`modules/cognition/brain_compact_guard/CompactOutputGuard.cs:73-112` 依次校验空值 → gibberish → collapse → repetition → `SummaryFormatValidator.Validate`（未闭合标签/干预污染/格式错误）；`SummaryFormatValidator.cs:8-12` 三组关键词（干预词、自引用词、截断标记）直接 `new[] { ... }` 写在 `SummaryFormatOptions` 默认值里；另有 `StripInterventionKeywords` 在 `CompactOutputGuard.cs:140` 再做一次关键词清洗。
- **缺口**：校验顺序、失败原因与关键词表分离在两处；关键词在压缩失败回退/清洗两条路径各有一份，增删要同步；配置不能在不改代码的情况下扩展双语污染词。
- **建议**：新增 `resources/config/compact_guard.yml`（`intervention_keywords`、`self_reference_keywords`、`truncation_markers`、阈值/回退级别映射），严格加载、空表允许但键缺失报错；将 `Validate` 拆为有序 `ICompactGuardRule`（`non-empty`、`gibberish`、`collapse`、`repetition`、`format`、`intervention-keyword` 等）并记录首个失败规则 id 与 `CompactFallbackLevel`；清洗与校验共用同一关键词数据源。
- **状态机**：不需要（但 `CompactFallbackLevel` 可保留为结果枚举）。**验收**：中文/英文/Emoji 污染词用例、关键词 YAML 缺键/非法配置、真机触发压缩校验日志。

### P2-5 `ToolHealthMonitor`：隐式健康状态与硬编码阈值（唯一明确状态机候选）

- **证据**：`modules/mcp/mcp_tool_dispatch/core/execution/ToolHealthMonitor.cs:330-375`
  - 事件入口 `Handle(IToolHealthCommand)`：Success/Failure/Reset/DecayTick/Boost/HeatCold/RecordTransition/Flush 八类命令直接修改 `ToolHealthRecord`；
  - `RecordSuccess` 清零连续失败并加分，`RecordFailure` 扣分并在 `ConsecutiveFailures >= WarningThreshold` 时打日志；`Reset` 把分数归零、启用工具；`IsEnabled=false` 在模型中文案里被描述为「已熔断」；
  - `ToolHealthModels.cs:79-100` 用 `switch` 把调用次数映射「热/温/冷/未使用」、成功率映射「健康/一般/不稳定/异常」、评分映射「高评分/正常/低评分/危险」；L152-171 `ToolScoreConfig` 默认值（SuccessDelta=1、FailDelta=-5、WarningThreshold=3、ScoreMin=-100、ScoreMax=100、DecayRatePerHour=0.1、DecayRecoveryScore=1）写死在类属性，部分通过 settings/feature flags 覆盖；
  - `ToolHealthRecord` 没有状态枚举与迁移表，`IsEnabled`、`ConsecutiveFailures`、`Score` 共同隐式表达健康状态。
- **缺口**：所谓健康状态是多个字段与文案 `switch` 推导出来的，路径间可能产生未定义组合（如分数已低但 `IsEnabled` 仍 true、Boost 中又 Reset 的先后语义）；阈值与文案分类散在模型层和配置层；没有非法迁移概念与轨迹，排查「工具为什么被熔断/恢复」只能看字段。
- **建议**（状态机方案）：
  - 显式定义 `ToolHealthState`（建议 `Healthy` / `Warning` / `Degraded` / `CircuitOpen`，具体边界与现有语义对齐后确定）与事件（`Success`、`Failure`、`Reset`、`DecayTick`、`BoostExpired` 等）；画迁移表（状态 × 事件 → 新状态 + 分数变化 + 日志/诊断），非法迁移拒绝并保留原状态、打诊断而非静默改分数；
  - 迁移表与阈值/标签映射放 `resources/config/tool_health_policy.yml`（`schema_version`、阈值、衰减率、状态标签边界、每个事件的迁移动作），严格加载；保留当前 `ToolHealthRecord` 字段兼容投影（`State` 作为新字段，旧字段继续序列化，避免破坏 `tool_score` 输出）；
  - `ToolHealthMonitor` 的 `Handle` 改成「事件 → 状态机迁移 → 更新记录」；`GenerateStatusDescription` 只从 `State` + 阈值标签读取，不再三段 `switch` 各自算；
  - 测试：状态 × 事件迁移矩阵（Success/Failure/Reset/Decay/Boost 交叉）、阈值边界、非法迁移、持久化反序列化旧记录升级到新状态；真机可用 `jcc` 触发 `tool_score` 查询与受控失败探测（mock/测试工具）验证状态与文案。
- **状态机**：**适用**（本报告唯一明确建议上状态机的候选）。

### 次级观察（暂不单独立项，顺手对齐即可）

| 观察点 | 证据 | 建议 |
|--------|------|------|
| 拦截器顺序仍按代码 `Priority` | `CommandInterceptionDispatcher.cs`：`ICommandInterceptor` `OrderByDescending(Priority)`，而 `ICommandGuard` 已走 `command-guard-chain` profile 消费点 | 需要调整时再新增 `command-interceptor-chain` 消费点，保持两侧一致 |
| 逐命令包装 provider 选择硬编码 | `SandboxManager.cs:239-256` 固定先 `Bubblewrap` 再 `Docker` 再任意真隔离 provider，未复用 `BuildFallbackOrder` 的 profile 顺序（`resources/profiles/base/guard.yaml:63` `sandbox-providers`） | 改为按 profile 降级顺序过滤 `SupportsCommandWrapping && HasRealIsolation()`；同时明确无包装器时是否继续 fail-open（当前 `ShellSandboxPolicy` 仅警告后不沙箱执行），这是行为决策不是纯重构 |
| `SecurityPatterns` 残留字面量 | `SecurityPatterns.cs:207-235` 从 YAML 派生集合的映射稳定，但 `HasSuspiciousWindowsPathPattern` 的 3 个 `GeneratedRegex` 与 ADS/长路径判断仍在代码 | 已有 YAML 数据为主，暂不动；若统一安全规则清单再收口 |
| `RetryPolicy` 默认可重试集合 | `modules/cognition/hands_api/api/core/RetryPolicy.cs:35-51` 状态码/异常类型集合写死在 record 默认值，配置只有 5 个数值项 | 网络弹性场景可改 YAML，但不属于安全纵深，优先级低 |

---

## 5. 统一模式骨架（避免下一次再造一套）

下一批实施建议只抽一个**薄**策略链工具，不新造大框架：

```csharp
public interface IPolicyRule<in TContext, TDecision> {
    string Id { get; }
    int Order { get; }
    PolicyOutcome<TDecision> Evaluate(TContext context);
}

public readonly record struct PolicyOutcome<TDecision>(
    bool Stop,
    TDecision Decision,
    string? Reason = null);

public sealed record PolicyTraceEntry(string RuleId, int Order, bool Stopped, string? Reason);
```

- `PolicyChain<TContext, TDecision>`：按 `Order` 排序执行；规则抛异常 / 未知规则 id / YAML 缺件时返回**调用方显式给定的 fail-closed 默认决策**（安全场景通常是 `Ask` 或 `Deny`）；产出 `RuleTrace` 列表，随诊断输出。
- YAML 数据约定：`schema_version` 必填；严格解析，未知键/重复键/重复 order/非法枚举值/空必填表一律抛错；加载器与实现双向对账；YAML 只放数据/顺序/阈值，**不放代码逻辑**；用 AOT 兼容的手写 `YamlStream`/`SimpleYaml` 读取，不依赖反射反序列化。
- 顺序来源优先级：`resources/profiles` 消费点（部署可调、已有 `NodeChainOrder` 机制）> YAML 清单 `order` > 代码默认值（仅 bootstrap/单测兜底）；启动时断言必需规则齐全。
- 诊断约定：拒绝/确认结果中包含 `policyId`/`ruleId`、`order`（必要时）、命中数据（如 CIDR/pattern 名，不回显密钥原文）与已执行步骤轨迹；这样真机验收只需看输出就能定位命中层。
- 纵深防御约定：先保留旧硬编码保护作为独立兜底层，新链验证通过且测试覆盖后再删旧分支；**绝不能**在 YAML 缺失/解析失败时退化成「只走新链空表」或放过。
- 状态机约定：仅当对象跨请求/跨事件存活（如 `DeletionJob`、`ToolHealthMonitor`）才建状态机；必须有状态枚举、事件、冻结迁移表、非法迁移处理、轨迹测试；单请求决策链不建状态机。

---

## 6. 推荐落地顺序与每批验收边界

1. **批次 1（P0-1 SSRF）**：新增 `ssrf_guard.yml` + 严格加载器 + 私有段判定链 + 全量保留段测试；真机 `jcc` 验证 `100.100.100.200` / `127.0.0.1` / DNS 失败被拒绝。改动面小、先堵实际缺口。
2. **批次 2（P1-1 WriteDefense）**：新增 `write-defense-chain` profile 消费点与 mandatory 校验；保留 `WriteDefense` 构建器；真机验证 6 个文件写类操作。
3. **批次 3（P1-3 权限矩阵 + P1-2 PowerShell 规则）**：先落矩阵（行为更直观），再落 PowerShell 规则清单；两个都要补非法配置与未知枚举 fail-closed 测试。
4. **批次 4（P1-4 路径权限链）**：风险最高，先搬黄金用例再改结构；内部目录 YAML 化只迁内建白名单。
5. **批次 5（P1-5 Bash 统一清单）**：保留预检/AST/正则三层语义，只收口数据与顺序。
6. **批次 6（P2 挑做）**：优先 `AutoModeClassifier`（审计可解释性）与 `CompactOutputGuard`（低风险）；`CommandDangerClassifier`/`SedValidation` 独立排期；`ToolHealthMonitor` 状态机单独立项评估。

每一批的完成标准（沿用 TASK314 的纪律）：
- 先写 TASK 文档（含任务清单与四列验收表：基建实现 / 消费点 / 已实现 / 已验收）；如形成全局规范再升 ADR，不把一次性实现写成 ADR；
- 新规则/契约跨域时跑 `Build-AllDomains.ps1`；受影响测试组通过；新增/修改 YAML 严格加载测试、顺序短路测试、缺件/非法配置 fail-closed 测试；
- 真机 `jcc.exe` 验证实际接线路径并原样贴出输出；门禁跑 `Verify-StyleGate.py`、`Verify-LineEndings.py`、`Verify-TaskNumbering.py`、`Verify-AdrNumbering.py`、`Verify-HonestyChecklist.py`、`Verify-ExplicitOrder.py`（若新增 profile 消费点再加 `Verify-FailFastConsumers.py`）；
- 用户此前要求**不创建 PR** 时只做本地提交，不主动开 PR。

---

## 7. 不建议做的事（防止模式化变成负担）

- 不把业务编排大文件（如 `TeamManager`、`TeamToolHandlers`、CLI 命令、TUI）硬套模式；没有安全/策略判定语义的文件不进入 YAML 化清单。
- 不把 C# 逻辑表达式/正则 lambda 塞进 YAML；YAML 只做数据、顺序、阈值与开关元数据。
- 不为了「统一」删除纵深层次（例如 Bash 的预检/AST/正则、删除保护 hard gate + 策略链）；先统一数据源与诊断，再评估能否合并实现。
- 不给单请求策略链强加状态机；状态机只用于有持久生命周期的对象。
- 不用静默兜底「修复」缺件：安全场景缺配置必须显式失败或收紧（Ask/Deny），禁止回落放行。

---

## 8. 审计可复现记录

- 本轮使用的扫描脚本为一次性分析脚本，位于 `.xxx/logs/audit_yml_refs.py`、`audit_literal_lists.py`、`audit_policy_files.py`、`audit_evidence_lines.py`（`.xxx/` 已被 `.gitignore` 忽略，不随提交分发）。
- 本轮未修改 `modules/` 下任何生产代码或 `resources/` 下规则文件，未执行编译/测试/真机探针；因此不给出「已实现/已验收」勾选，只有上述审计结论与下一批验收计划。