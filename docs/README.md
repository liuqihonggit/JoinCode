# docs/ 文档导航 — 唯一入口

> 📍 导航: [docs/README.md](README.md)（唯一入口；目录地图与场景索引见该文件）
> 📘 用户手册（3 屏上手 + 常见问题）：[manual.md](manual.md)
> 🗣️ 聊天室 / 多模型会议手册：[manual-chat-room.md](manual-chat-room.md)
> 治理决策见 [ADR 0193](implemented/adr/architecture/0193-docs-governance-and-reading-protocol.md)。

---

## AI 阅读协议（强制四步，禁止跳步）

1. **读本文件**：四状态 + ADR 目录地图 + 落点规则（约 2 分钟）。
2. **`ls docs/implemented/adr/`**：先看有哪些主题目录、各有多少 ADR（下表是数量快照）。
3. **`ls docs/implemented/adr/<主题>/`**：文件名 = `编号-slug`，slug 就是摘要，一次拿到全量清单。
4. **只读命中项**：打开后按「状态行 → 决策节 → 替代方案（按需）」顺序读，不必通读全文。

补充规则：

- **禁止凭编号猜目录**：ADR 编号存在历史重号（见「编号登记」），唯一可靠的定位键是「目录 + 文件名」。
- **找不到时再全文检索**：`grep -rn "关键词" docs/implemented/adr/`。
- 读规则前先读 [ADR 0079 反例清单](implemented/adr/component_strategy/0079-anti-pattern-examples.md)，防止重复踩坑。

---

## 四状态体系（DSH 决策记录状态分类）

| 状态目录 | 含义 | 维护义务 |
|----------|------|----------|
| [`implemented/`](implemented/) | 当前有效的决策记录（adr 187 / design 9 / refactor 8 / task 99 / fix 5） | **活跃维护**：路径/符号/默认值/链接持续同步 |
| [`archived/`](archived/) | 已实施但不再活跃（adr 13 / design 2 / fix 4 / plan 3 / refactor 1 / task 3） | **冻结只读**：只作历史背景，不因后续变化更新 |
| [`proposed/`](proposed/) | 提议中、待讨论（adr 15 / design 21 / task 145） | **待转化**：讨论后转 implemented 或 rejected |
| `rejected/` | 被否决的方案 | 仅保留能防止重蹈覆辙的 |

状态转换：

```
proposed ──讨论通过──→ implemented ──不再活跃──→ archived
   │                       │
   │                       └──被取代──→ archived (superseded)
   └──讨论否决──→ rejected (仅保留教育价值)
```

- `proposed` 绝不直接归档，过时提案转 rejected；
- 只有 `implemented` 能归档；`archived` 永久冻结；
- **accepted 必须在 implemented/，superseded/deprecated 必须在 archived/**（ADR 0193 D4）。

---

## 文档落点规则（写文档前先选对篮子）

| 类型 | 落点 | 判据 |
|------|------|------|
| 2026-12-16 | 新增 TASK277 + ADR 0213 §15：**组织层可读性——参数分域、错误词典与门禁索引**。把 7945 行 / 1117 参数的单体 `feature_flags.yaml` 按 group 拆为 `resources/config/feature_flags/` 16 个分域文件（`flags.yaml`、`thresholds.yaml`、`params-<group>.yaml` ×14），加载器合并内嵌资源、跨文件重复 key 抛错、门禁聚合校验，计数不变（10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数）；新增 `resources/errors/catalog.yaml`（33 个 `ErrorCode` + 23 个 `ToolErrorCode`，含含义/原因/下一步）与 `Verify-ErrorCatalog.py` 枚举对账门禁；新增 `Sync-OrgReferenceDocs.py` 生成 `docs/reference/params.md`（域导航 + 全表）、`errors.md`、`gates.md`（38 个门禁脚本索引 + CI 接线）并以 `--check` 接入 `ci-architecture.yml`，`Verify-ErrorCatalog.py` 接入 `ci-unit-tests.yml`；已有 `env-vars.md`（156）/`slash-commands.md`（97）继续由源码生成，不重复造手写 YAML。slnx 0/0（3m04s）；Reasoning 385、Composition 1513 通过（1 已知环境失败）；真机 `/doctor params` 分域后仍正常且环境变量覆盖生效。 |
| 2026-12-16 | 新增 TASK275 + ADR 0213 §14：**Options 默认值与硬编码阈值迁移第四批**。前九阶段只覆盖 const 与默认参数，本轮从「非 const 阈值字面量」扫描入手，一次性迁移 128 项：主目录 990 → **1117** 参数（+127）、TUI 96 → **97**（+1）；`ReasoningOptions`/`ContextFoldThresholds`/`OutputLoopConfig`/`ShellExecutionConfig`/`V2BridgeConfig`/`BridgePollIntervalConfig`/`BridgeWorkPollOptions`/`V1+V2ReplBridgeTransport`/`ActorBase`/`AutoDreamConfig`/`CronJitterConfig`/`LspToolHandlers`/`DockerSandboxProvider`/`HousekeepingService`/`MemoryManagementToolHandlers`/`MemorySearchHistory` 等属性默认值直读 `FeatureFlagCatalog`，方法体阈值改局部读取，默认参数（7 个清理方法、`OutputLoopDetector` 构造 6 参数、`ActorBackpressure` 构造、`MemorySearchHistory`、`ToolResultItem` 构造）改可空 fallback；`ToolFoldingPolicy.MaxToolOutputLines` 转 `static readonly` 进 TUI 目录；台账 328 → **327** 项（compiletime=36）。门禁 `1117 参数 / 97 TUI 参数` 通过；slnx 与 3 个 slnx 外 UI 工程 0/0；18 个测试工程 **10428** 项通过；真机 `/doctor params` 展示 `ReasoningOptions.MaxNodes`/`ActorBase.AskTimeoutMs`/`V2BridgeConfig.HttpTimeoutMs` 且环境变量覆盖生效。 |
| 全局规范 / 跨模块架构决策 | `{状态}/adr/<主题>/` | 有"替代方案取舍"、长期约束所有人和所有未来改动 |
| 方案设计（可含多个候选） | `{状态}/design/` | 描述"怎么设计"，尚未收敛为规范 |
| 一次性执行（迁移/对齐/功能实现） | `{状态}/task/` | 有明确完成态，完成后价值递减 |
| 缺陷修复记录 | `{状态}/fix/` | 复现 → 根因 → 修复 → 验收 |
| 重构记录 | `{状态}/refactor/` | 结构调整、行为不变 |
| 面向用户的全量参考表 | [`reference/`](reference/) | **生成物**：命令 / 参数 / 环境变量 / 配置文件 / 错误词典 / 门禁索引，禁止手改（见下） |

[`reference/`](reference/) 不是决策记录，而是脚本生成的用户手册附件：
`Gen-UserReferenceDocs.py` 从源码特性（`[ChatCommand]` / `[CliOption]` / `CliArgParser.g.cs` / `AppDataPaths`）抽取命令/参数/环境变量/配置文件；`Sync-OrgReferenceDocs.py` 从组织层 YAML 与门禁脚本生成 `params.md` / `errors.md` / `gates.md`。改源码或数据源后重跑对应脚本刷新；README 只保留 3 屏上手 + 指向这里的链接，长表格一律进 `reference/`。

**判定口诀：将来是否有人会违反它？** 会 —— ADR；只是"做过这件事" —— TASK / FIX / REFACTOR。

⛔ 禁止把 bug 修复报告、一次性功能实现、阶段化迁移计划写成 ADR（历史遗留已按 ADR 0193 降级到 task/design/refactor/fix）。

---

## ADR 目录地图（implemented/adr，14 个主题，187 个）

> 数量以目录实测为准；新增 ADR 后请同步本表钩子。

| 目录 | 数量 | 主题 | 何时读 | 代表 ADR |
|------|------|------|--------|----------|
| [`architecture/`](implemented/adr/architecture/) | 40 | 总体架构、设计理念、宿主、TUI/GUI、Agent Hub、轮次闸门 | 动宿主/进程模型/前后端协议/组织与验证理念 | 0008 归档不删除 · 0137 就近隔离 · 0143 DSH 前端托管 · 0149 默认 TUI 宿主 · 0155 AgentHub · 0164 轮次闸门 · 0193 文档治理 · 0197 内置供应商预设 · 0198 后台现状投影 · 0199 设计理念 · 0201 真实用户体验 |
| [`cli_jcc/`](implemented/adr/cli_jcc/) | 5 | jcc CLI 参数、搜索、工具暴露、NDJSON 输出 | 动命令行入口/参数解析/输出格式 | 0069 参数重构 · 0070 rg 引擎 · 0155 NDJSON 对齐 · 0157 工具节点 CLI |
| [`component_strategy/`](implemented/adr/component_strategy/) | 25 | 组件封装、源码生成器、DI 装配、工程哲学 | 新增组件/生成器/服务装配/取舍判断 | 0020 封装 · 0023 减法 · 0079 反例 · 0086 选型锁 · 0180 YAML 装配 · 0181 手写 DI 边界 · 0202 声明式组织推广 |
| [`context_prompt/`](implemented/adr/context_prompt/) | 6 | 上下文压缩、提示词、循环检测、缓存 | 动提示词/上下文窗口/注入 | 0053 分层压缩 · 0054 循环干预 · 0156 窗口预防 · 0169 注入透明化 |
| [`data_core_selection/`](implemented/adr/data_core_selection/) | 25 | 数据结构、容器、Actor 组件、索引存储 | 选容器/动并发数据结构/索引 | 0085 容器选型 · 0091 Actor 双工 · 0093 资源管理 · 0112 Dispose · 0128 Named Mutex · 0137 就近隔离 |
| [`endpoint_update/`](implemented/adr/endpoint_update/) | 2 | 对外端点、自动更新 | 动网络地址/更新源 | 0063 统一端点 · 0064 可插拔更新源 |
| [`engineering_ci_test/`](implemented/adr/engineering_ci_test/) | 26 | 测试、验收、CI 拓扑、分析器 | 写测试/动 CI/排红/动分析器开关/加规则/调严格度 | 0080 真机验收 · 0134 分层 CI · 0185 纵深防御验收 · 0186 启动预算 · 0187~0191 CI 拓扑 · 0194 只守关键点 · 0205 分析器开关与严格度棘轮 · 0206 Rust 所有权可迁移子集 · 0207 AI 引导式诊断契约 · 0208 抑制治理与编译成本归因 · 0209 豁免归零 · 0210 配置层豁免归零 |
| [`file_io_span/`](implemented/adr/file_io_span/) | 2 | 文件 IO、mmap/Span | 动文件读写底层 | 0071 EditFileAsync · 0072 mmap+PLINQ |
| [`interaction/`](implemented/adr/interaction/) | 10 | Git/PR 流程、gh 工具、AI 交互纪律、权限确认 | 动 GitHub/合并/push/工具链 | 0003 rebase · 0026 PR 两段式 · 0073 gh REST · 0078 合并同义词 · 0142 权限确认异步 · 0195 工具回退链 |
| [`persistence_actor/`](implemented/adr/persistence_actor/) | 10 | Actor 邮箱、持久化管道、文件监控、CI 日志下钻 | 动持久化/消息/监控 | 0025 邮箱基类 · 0068 持久化管道 · 0074 监督树 · 0101 文件监控 · 0118 同步 Handle |
| [`platform_transport/`](implemented/adr/platform_transport/) | 8 | 平台环境规则、传输回退、纵深防御、Sandbox | 动 Windows 环境/传输/Sandbox | 0033 回退链 · 0036 纵深防御 · 0084 Windows 规则 · 0161 Sandbox 真值 · 0212 仓库大小写 |
| [`script_path_validation/`](implemented/adr/script_path_validation/) | 5 | 路径归一化、Shell 超时、错误自愈 | 动路径/Shell 执行 | 0061 超时捕获 · 0095 PathNormalizer · 0096 失败重试 |
| [`security_concurrency/`](implemented/adr/security_concurrency/) | 16 | 锁、并发、权限、危险分级、fire-and-forget、fail-closed、TCS 续体 | 动锁/权限/并发/安全边界/异步信号 | 0047 危险分级 · 0052 AsyncLock · 0155 fire-and-forget · 0168 CLI 鉴权 · 0171 执行票据 · 0196 安全 fail-closed · 0200 TCS 续体 |
| [`state_machine_serialization/`](implemented/adr/state_machine_serialization/) | 10 | 状态机、JSON 序列化、DI 模式（0046 已废）、配置 YAML 化、错误码 | 写状态机/序列化/配置/错误码 | 0040 FSM · 0042 RelaxedJson · 0045 ConfigureAwait · 0133 JSON DTO · 0176 配置 YAML |

---

## 场景索引（我要做 X → 先读哪些）

| 我要做… | 先读（主题/编号） |
|---------|------------------|
| 写 C# 异步 / Dispose / 后台任务 | data_core_selection/0093、0112；state_machine_serialization/0045；security_concurrency/0155、0200 |
| 写 JSON 序列化 / DTO | state_machine_serialization/0042、0133 |
| 新增/修改服务装配、配置模型 | component_strategy/0179、0180、0181、0182、0183、0184；state_machine_serialization/0176 |
| 新增工具 / MCP 工具 | component_strategy/0014、0135；platform_transport/0035；cli_jcc/0157 |
| 动锁 / 并发 / 线程池 | security_concurrency/0052、0060、0128、0155；data_core_selection/0118 |
| 动 Actor / 持久化 / 文件监控 | persistence_actor/0067、0068、0074、0101；data_core_selection/0091 |
| 动 GUI / TUI / 渲染 | architecture/0138、0141、0143、0145、0149；platform_transport/0032 |
| 写测试 / 动 CI | engineering_ci_test/0080、0185、0186、0194、0134、0187~0191 |
| 动 GitHub / gh / PR 流程 | interaction/0003、0026、0073、0075、0078、0090、0195 |
| 动路径 / Shell / 脚本 | platform_transport/0084、0212；script_path_validation/0061、0062、0095、0096 |
| 文档 / 归档 / 删文件 | architecture/0008、0192、0193 |
| 写提示词 / 上下文 | context_prompt/0053、0054、0156、0169；architecture/0175 |
| 代码索引 / 向量搜索 | data_core_selection/0123、0124、0126、0127；cli_jcc/0070 |
| 写代码前看反例 | component_strategy/0023、0024、0079、0086、0087 |
| 理解设计理念 / 决定代码怎么组织与验证 | architecture/0199；component_strategy/0180；engineering_ci_test/0186、0194 |
| 真实用户走查 / 体验问题排序与复验 | architecture/0201；engineering_ci_test/0080、0185、0194 |

---

## 编号登记（历史重号，不重排）

> 两套序列并行期产生了 16 组重号。**不重排**（外部引用过多），定位以「目录+文件名」为准。
> **新 ADR 从 0193 起单一递增**，新增前查本表并 `ls` 最高号，禁止复用重号。

| 编号 | 同号文件（区分词） |
|------|-------------------|
| 0138 | architecture/0138-gui-webview2 · security_concurrency/0138-mcp-serve-auth · component_strategy/0138-web-search |
| 0139 | security_concurrency/0139-permission-pipeline-shortcircuit · data_core_selection/0139-kvstore-lease |
| 0140 | task/0140-iwebfetchprovider（已降级） · proposed architecture/0140-native-tui-pixel-alignment |
| 0141 | architecture/0141-webui-bridge-protocol · architecture/0141-native-tui-bridge-stdio |
| 0142 | proposed interaction/0142-async-permission-confirmation · archived architecture/0142-native-tui-in-process |
| 0143 | architecture/0143-dsh-web-frontend-hosting · archived architecture/0143-engine-library-multi-host |
| 0146 | architecture/0146-steer-mailbox · archived architecture/0146-steer-draft · component_strategy/0146-streaming-incremental |
| 0147 | architecture/0147-assistant-stream-frames · proposed platform_transport/0147-dsh-terminal-conpty |
| 0149 | architecture/0149-jcc-default-tui-host · engineering_ci_test/0149-tool-full-coverage |
| 0150 | design/0150-memory-layered-retention（已降级） · architecture/0150-bridge-serve-reliability |
| 0155 | security_concurrency/0155-fire-and-forget · architecture/0155-agent-hub · cli_jcc/0155-ndjson |
| 0156 | architecture/0156-tool-error-json · context_prompt/0156-context-window-prevention |
| 0161 | security_concurrency/0161-sandbox-policy · proposed engineering_ci_test/0161-arch-contract-analyzer |
| 0164 | architecture/0164-query-profile · architecture/0164-round-gate |
| 0171 | security_concurrency/0171-permission-ticket · proposed architecture/0171-background-wakeup |
| 0173 | component_strategy/0173-tool-execution-semantics · proposed component_strategy/0173-localization-generator |

---

## 命名规范

1. **目录名**：全小写 + 下划线，禁止中文、禁止连字符（`-`）。
2. **文件名**：任务/计划文档可用中文；英文文件名用 kebab-case。
3. **ADR 文件名**：`NNNN-kebab-case-title.md`（四位序号 + slug，slug 即摘要）。
4. 每个 ADR 必须有状态行（`状态：accepted|proposed|superseded|deprecated`）；格式差异（`## 状态` 标题式）可接受，但值必须是这四个词之一。

### ADR 状态映射（与 DSH 状态）

| ADR 原状态 | DSH 状态 |
|-----------|----------|
| accepted | implemented |
| superseded / deprecated | archived |
| proposed | proposed |

---

## 域级文档（modules/<domain>/docs/）

域级设计/任务/计划/修复/重构/交接文档按就近原则放在各功能域：

```
modules/<domain>/docs/
  design/ task/ plan/ bugfix/ fix/ handoff/ refactor/ reference/
```

16 个功能域：`generators` `collections` `persistence` `async_primitives` `abstractions`
`guard` `storage` `plugins` `mcp` `llm` `cognition` `perception` `services` `composition`
`apps` `tools`

> 迁移计划详见 [ADR 0137](implemented/adr/data_core_selection/0137-colocation-module-isolation.md)（DSG040 已归档）。

---

## 变更记录

| 日期 | 变更 |
|------|------|
| 2026-12-16 | 新增 TASK278：**删除护栏复核修复（P0/P1 收敛）**。多目标 shell 事实补齐 ReparsePoint/不完整字段；编译产物限定项目根且受保护路径优先；`delete_path`/`file_delete` 统一 `DeletionHardGate` 并支持 dry_run 事实回显；`file_delete` 接入事实层且备份后置到 Approved；主管 `needPreview → Preview`、不可用独立原因、补全参数/开关/指纹；PowerShell 补 `ri`、`-File` 扫描、`-EncodedCommand` 直拦；状态机补 Channel/ApprovalKind/RejectionKind、Expired 终态与 Backtrack 接线；清理重复预览、Unattended 僵尸分支、AiSupervisor/NoOp 死状态。定向测试 31+40+26+21+3 全绿；YAML 门禁通过；全量 CI 待 PR。 |
| 2026-12-16 | 新增 TASK271 + ADR 0213 §13：**编译期常量与模式匹配阈值迁移第三批**。按「攒一批再 PR」一次性迁移 82 项可调编译期常量：主目录 929 → **990** 参数（+61）、TUI 77 → **96**（+19）；默认参数改可空 fallback（`PresencePolicy`/`RoundRobinScheduler`/`WaitTarget`/`OutputInterventionPrompts`/`BehaviorProbe`/`ChunkPlanner`/`DshDirectoryBrowser`/`DshFileReferenceService`/`BackgroundTaskPanel`/`CommandUsageMemory`/`GlobalSearchDialog`/`PastedContentTracker`/`InputBuffer`），模式匹配改布尔比较（`RoundGatePolicy`/`SamplingCommand`/`LlmAutoModeClassifier`/`DshTerminalService`）；台账 408 → **328** 项（compiletime=117 → 37）。修正新增条目双下划线 env 并还原 47 条既有 env；PithosDB 独立打包组件 2 项保持 `const`。门禁通过；slnx 与 9 个 slnx 外工程 0/0；27 个测试工程 **16060** 项通过；真机 `/doctor params` 展示新参数与环境变量覆盖生效。 |
| 2026-12-16 | 新增 TASK272 + ADR 0214/0215：**删除主管 AI + PowerShell 直拦 + 状态机回退**。主管读取工具参数、动态事实、开关快照、项目记忆与审核清单（resources/guard/deletion_supervisor.yml），输出 approve/reject/needPreview；Bypass/Unattended 不再由中间件一刀切拒绝，主管不可用时结构化删除放行、shell 删除引导 delete_path；expected_fingerprint 降级为可选断言；PowerShell 删除一律直拦（任意版本）；DeletionJob 增 Backtrack/Cancel；主管决策写 .jcc/supervisor/。全仓 239 项目 0/0；定向单测 40+9+8+6+3 全绿；真机 mcp_call 无授权拒绝、PowerShell 直拦生效；主管链因本机 Key 401 仅 stub 验收。 |
| 2026-12-16 | 新增 TASK269 + ADR 0213 §12：**编译期默认参数阈值迁移第二批**。把 93 项「默认参数值（C# 要求编译期常量）」中的 34 项业务可调阈值迁入主目录（895 → **929** 参数）：29 项 `const` 改 `static readonly`、6 个默认参数改「可空参数 + 方法内 fallback」（`MessageHealer`/`InteractiveHandler`/`JwtUtils`×2/`FileStateCache`/`StructuredPatchGenerator`/`NameNormalizer`）；台账 442 → **408** 项（compiletime=151 → 117）。同批次把 #1041/#1042 合并产生的 TASK267 重号修正为 TASK268 并同步 ADR/README。门禁通过；slnx 与 slnx 外 `jcc_tool_file`/`NativeTui.Host` 0/0；19 个受影响测试工程 **11919** 项全绿；真机 `/doctor params composition 2` 展示新参数且 `JCC_PARAM_TOOL_CAPABILITY_GATE_SAMPLE_LIMIT=11` 覆盖生效。 |
| 2026-12-16 | 新增 TASK268 + ADR 0213 §11：**台账剩余项收口与编译期超参数迁移**。主目录 858 → **895** 参数、TUI 76 → **77**：补迁 9 项 TASK236 后已可达的 CLI 节点常量、15 项局部/输出/性能超参数、12 项 `WorkflowConstants` 编译期超参数（默认参数改可空 fallback、关系模式改布尔比较、链式 `const` 改 `static readonly`）与 1 项 `PowerShellToolPrompt` 内联默认；NativeTui 闪烁周期进 `tui_params.yml`。台账 484 → **442** 项（compiletime=151 / local=11 / unreachable=3 / internal=277）：清 42 过期、9 项 `unreachable` 重归 `internal`、9 项误标 `compiletime` 的局部常量校准，`unreachable` 仅余独立基准程序 3 项。门禁正向通过（8.1s）、孤立 key 负向判红；slnx 与 NativeTui 工程 0/0；定向单测 **4838** 项全绿；真机 `/doctor params` 展示新参数且环境变量覆盖生效。 |
| 2026-12-15 | **修复 TASK 编号冲突（全仓活跃段编号唯一化）**。走查批次与主线迁移两条并行编号线重号导致同号多文件：走查冲突文件重编（原 191~196→237~242、214×2→243/244、223~236→245~256），删除作业状态机 236→257，活跃提案 158/160/161/162/211/212/231→258~264；同步全部引用（README、ADR 0213/0158、交接、代码注释、探针脚本）。新增 `Verify-TaskNumbering.py` 门禁（TASK152+ 强唯一 + 标题与文件名一致；TASK151 及以前 32 组历史归档重号基线冻结、只减不增）并接入 `ci-unit-tests.yml`。`Check-TaskDocStatus.py --scope all` 0 fail。 |
| 2026-12-15 | 新增 TASK236 + ADR 0213 §10：**参数目录下沉 Shared + 时长字面量白名单清零**。`FeatureFlagCatalog` 从 `Abstractions.Primitives.Configuration` 移到零项目依赖的 `Abstractions.Primitives.Shared`（内嵌 YAML + YamlDotNet），`Tools`/`Http`/`Clock` 增 Shared 条件引用对，CLI 工具节点经 `Tools → Shared` 传递获得目录（工具节点产物 5→6 DLL）；26 处原白名单时长字面量与 12 项内联兜底/边界迁入主目录（+36，参数 822→**858**）；`Verify-FeatureFlagCatalog.py` 扫描前剥离注释/字符串，删除 15 文件白名单（0 例外），注入字面量负向判红；`Verify-ComponentReferences.py` 通过。slnx 全量编译 0/0，5 个 CLI 节点与 3 个原语工程 0/0，定向单测 276 项全绿。 |
| 2026-12-15 | 新增 TASK265：Shell 删除统一 Ask。`DeletionConfirmNode` 先跑硬闸再判授权；`PermissionApprovalScope` 外一律返回“需要人类授权”；AI hash 不再能自证；`JCC_DELETION_CONFIRM=false` 不再绕过 Ask。真机 `find -exec` 无 scope 被拒且目标保留。 |
| 2026-12-15 | 新增 TASK235 + ADR 0213 §9：**彻底全量 YAML 化（剩余可调常量 + 全部生产时长字面量）**。推翻 §7「TimeSpan 不在口径内」的边界：`FeatureFlagCatalog` 新增 `GetTimeSpan`（YAML `type: long` 毫秒、key 以 `Ms` 结尾）；33 个剩余可调 const（IO 令牌消耗、搜索 top_k、PDF 渲染、搜索提供方优先级、退避/重试、预览与摘要上限等）进主目录；可达工程 237 文件 450 处 `TimeSpan.From*` / `Task.Delay` / `CancelAfter` 字面量脚本化迁入（含 4 处计算基数），`NativeTui` 3 处进 `tui_params.yml`（73→76）；参数 335→**822**；`Verify-FeatureFlagCatalog.py` 新增裸写时长字面量门禁（15 文件白名单：依赖边界 + 文案示例）；台账清 33 条过期项后 478 项。全量编译与 4 个 native 工程 0/0，六组相关测试 4014 项全绿。 |
| 2026-12-15 | 新增 TASK257：删除作业状态机与统一 Ask 闸门。`DeletionJob` 外层 Draft→Evaluated→Preview/AwaitingApproval/Rejected→Approved→Executing→Verified/Partial/Failed；`delete_path`/`file_delete` 未获 `PermissionApprovalScope` 时返回待授权、不执行；`dry_run` 只进入 Preview；`mcp_call` 直调不再豁免。真机验证预览放行、两工具未授权均被拒且目标保留。 |
| 2026-12-15 | 新增 TASK234 + ADR 0213 §8：**native 域可调常量收口 + 死常量清理**。删除 `WorkflowConstants` 14 个零引用死常量；`NativeTui.Core` 新增本地参数目录 `native_tui/resources/tui_params.yml`（73 key）与零依赖 `TuiParams`（YamlDotNet、fail-closed、`JCC_TUI_PARAM_*` 覆盖），74 处 const 改运行期读取，保持渲染框架零项目依赖；`NativeGui` 13 个参数接入主 `feature_flags.yaml`（参数 322→335，group `native_gui`）；native 剩余 87 项按真实原因重归 `internal`/`local`，`unreachable` 仅留 modules 21 项；台账 614→511 项；`Verify-FeatureFlagCatalog.py` 增加 `tui_params ↔ TuiParams.Get*` 双向对账（孤立项负向判红）。全量编译与 TUI/GUI 宿主 0/0，`TuiParamsTests` 5 项全绿。 |
| 2026-12-15 | 新增 TASK233 + ADR 0213 §7：**参数目录口径修正补迁 + 数值常量分类台账门禁**。复核发现上一轮盘点两处盲区：漏 `decimal` 类型；`MAGIC_FILE` 正则未锚定 `Native`/`Constants.cs$` 把 `native_tui`/`native_gui` 整目录与 `WorkflowConstants.cs` 误判为魔数文件。补迁 74 项参数（`WorkflowConstants` 41、modules 误判 25、decimal 预算/计费 8），参数总量 248→322；`FeatureFlagCatalog` 新增 `GetDecimal`；提交 614 项数值常量台账（compiletime/local/unreachable/internal）与零依赖门禁 `Verify-ConstClassification.py`（未登记/类型漂移/未分类/过期均判红，两项负向实验已验证）；`Verify-FeatureFlagCatalog.py` 增加 parameters 全量消费点对账；两道门禁接进 `ci-unit-tests.yml` module-order job。全量编译 0/0，322 参数默认值 0 漂移、0 孤立消费点，真机 `/doctor` 显示 322 项且 decimal 环境变量覆盖生效。 |
| 2026-12-14 | 新增 TASK232 + ADR 0213 §6：**可调参数全量 YAML 化**。盘点全仓 4126 个 const 分三层，248 个可调参数进 `feature_flags.yaml` 的 `parameters:` 段；`FeatureFlagCatalog` 支持 double/float；消费点 `const` → `static readonly` 从目录读（185 文件、50 工程 GlobalUsings）；门禁去 pyyaml 改零依赖解析；`/doctor` 新增 `[可调参数]` 节展示 248 项。全量编译 0/0，默认值对账 0 漂移，真机环境变量覆盖生效。手写注册 63 处逐类评估后结论：均不适合 YAML 零件化（测试专用/运行时实例/框架 API/独立入口），台账维持不恶化。 |
| 2026-12-14 | 新增 ADR 0213 + TASK264：执行工具 YAML 注册（`execution_tools.yaml`）与安全开关 YAML 统一（`feature_flags.yaml`）；新增 `delete_path` 结构化删除工具、0.5GB/1000 文件硬闸、ReparsePoint/枚举不完整阻断、PowerShell 5.1 删除拒绝与 `.ps1` 删除扫描；Bypass/Unattended 删除收口；权限管道人类审批信号（Ask 批准后跳过 AI 自证）；间接删除展开（bash -c/xargs/find -exec）；系统路径黑名单；软删除隔离区（`delete_path` + `file_delete` → `.jcc/trash` + manifest + 惰性到期清理）；编译产物（`bin/obj/build/artifacts/TestResults/coverage/dist`）直接物理删除、不进回收站；`/doctor` 增加 `[执行工具]` / `[安全开关]` 诊断节。 |
| 2026-12-14 | 新增 ADR 0212 + TASK229：**Windows 大小写不敏感仓库体检**。新建仓库（`gh repo create --source`）后只读检测 `core.ignorecase`、文件系统敏感性与仅大小写差异路径，输出处置选项但不自动改配置、不自动全小写；`/doctor` 增加 `[仓库大小写]` 诊断节；开关 `JCC_REPO_CASE_AUDIT` 默认启用。 |
| 2026-12-14 | 新增 FIX010：删除确认目标解析与逃逸面收口——cmd `/s /q` 被 `ReferencedPaths` 当路径、多目标只看第一个、相对路径未按工作目录解析、单引号提示死循环、外层分类退让口未限定删除命令、目录 ReparsePoint 未跳过；逐项修复并补 8 个定向回归。 |
| 2026-12-14 | 新增 FIX009：真机验收（真实 jcc `mcp_call`）发现删除二阶段确认第二轮被 `ShellClassificationMiddleware` 二次短路——该中间件不读 `ConfirmedCommand`/`ArgvHash`，Destructive 分支无脑拦截，致合法删除走不通（单测把 node 单独喂进服务绕开整链，故未发现）。修复为逐字相等+hash 匹配时 Destructive 退让，其他分类照旧拦截；真机两轮闭环 `exit_code:0` + 目录删除，错误 hash/篡改命令仍被拦。附四列验收表。另诚实记录：本切片 LLM 通道不可用（DeepSeek key 上游 401），LLM 真实生成删除命令的 E2E 未验证。 |
| 2026-12-13 | 新增 TASK249：真实用户走查第二十一批（斜杠命令体验补全）——无真实凭据用 OpenAI MockServer 造流式/补全响应，跑通 `/model` 动态补全、`/compact`、`/init`、`/insights deep`、`/ask`、`/goal status`、`/upgrade check` 与真实 `bash` 权限对话框（允许/拒绝两条路径）；修 4 处 P1/P2（模型清单窗口写 0 致每回合 CFG001、`/init` 在隔离 appdata 下写进用户目录、`/insights` 丢模型正文、`/goal status` 误启动新目标）；GUI 宿主交互标为未验证。 |
| 2026-12-13 | 新增 ADR 0210 + TASK228：**配置层豁免归零**。延续 ADR 0209 的思路对 `NoWarn` 做归零实验——把 118 处项目级 `NoWarn` 全部删除后重新构建，让编译器报出真实诊断。发现三类问题：① **41 处 `NU5104` 是僵尸**（清 obj 重建后一次都没出现，全仓无显式预发布引用）；② **上一轮漏账**：`modules/llm/**` 19 个项目用的是三连 `.Replace` 变体，迁移脚本只认单次变体而静默跳过；③ 关掉的警告掩盖了 8 类真实缺陷（`CS8603` 18 处、AOT 反射 10 处、`CS1573` 5 处等），已全部修复。处置：项目级豁免收敛为 `build/Suppressions.props` **唯一登记表（11 条：9 结构性 + 2 欠账）**，csproj 里 `NoWarn` 归零，配 `Verify-NoWarnCentralized.py` 门禁（散落 / 僵尸条目 / restore 码 / 重复前缀）。三个机制性发现写入 ADR：**restore 阶段不导入 `Directory.Build.targets`**（`NU*` 码写登记表静默无效）、**属性值里 `@(Item)` 在求值阶段不展开**（会变成字面量）、**属性函数不支持枚举参数**（`OrdinalIgnoreCase` 报 MSB4185）。另显式关闭 Roslyn 发布跟踪（两份规则清单已实际漂移：`Unshipped` 32 条含不存在的规则，`Shipped` 42 条 vs 实际 116 条），删除 10 个 `AnalyzerReleases.*.md`（按 ADR 0008 归档到 `.xxx/`）而非关警告。**随后修正「假绿」**：此前说的「全量」只构建了 `JoinCode.slnx`（226 个工程），仓库实有 274 个，漏掉的 48 个里 `NativeGui.Core` 带着 6 个 `CS8604` 与 60 个分析器错误一路进了 PR，到 CI 的独立 GUI job 才炸 —— 删除豁免这个动作**只在项目被编译时才有验证价值**。新增 `Verify-BuildCoverage.py` 把「有没有工程从不被编译」变成可失败断言（23 个 `.slnx` 并集覆盖 268 个，其余 6 个探针白名单登记），补清第二种逃逸口 `TreatWarningsAsErrors=false`（8 处，**7 处是僵尸**，第 8 处 `WebView2 SDK` 改为 `WarningsNotAsErrors` 精确降级三个码），顺带修掉 22 处真实可空缺陷（`OfType<T>` 取代 `Where+Select`、目录单列属性取代 `Path.GetDirectoryName` 的可空返回、out 参数加 `[NotNullWhen(true)]`、首次调用提到循环外）。**23 个 `.slnx` 全部 0 警告 0 错误**，分析器测试 333/333。 |
| 2026-12-13 | 新增 ADR 0209 + TASK227：**豁免归零**。推翻 ADR 0208 对 JCC11003 的判断——1745 处 `[SuppressMessage]` 的 Justification 是脚本批量插入的模板空话，1732 处集中在测试（生产仅 13 处），实为「测试整体豁免」伪装的点豁免，外加 540 行「JCC11003 抑制」借口注释。改为**让规则认识合法模式**：① 实参/赋值/强转位置的 `null!`；② 断言守卫后的提取（含 `out var` + bool 断言）；③ 字段延迟初始化 `= null!`（C# 缺 lateinit）。豁免标记清零（SuppressMessage 1745→0、pragma 10→0、注释 540→0），52 处真违规改 `?? throw`/`Is` 模式/`[NotNullWhen]` 修复。测试侧 699 处 `!` 经实测为**承重**（删 26 个立刻 26 个 CS8602），按 Rust `clippy::unwrap_used` 在 `#[cfg(test)]` 放行的先例，用 `.editorconfig` 一处声明（生产 error / 测试 suggestion）+ `Verify-NullForgivingBudget.py` 棘轮（1909 处 / 529 文件，只减不增）。顺带把 CS1591 的「配置层例外」一并收敛：58 个 csproj 的字符串手术 `.Replace('CS1591;','')` 改为一处 `<RequireXmlDocs>true</RequireXmlDocs>` 语义开关。另发现规则自身三个 bug（语句尾分号、带参断言、跨语句 out var）与一个构建盲区（`jcc_tool_agent.csproj` 不在 slnx 内）。全量 0 警告 0 错误，分析器测试 333/333。 |
| 2026-12-13 | 新增 ADR 0208 + TASK226：抑制治理与严格度升档。① 抑制审计按载体分层（NoWarn=项目级欠账 / pragma 与 SuppressMessage=规则设计出口），2513 处中 DEBT 仅 271 处，`JCC11003` 的 1745 处点豁免属合规而非欠账；62 个 csproj 重复的 `JCC3007/3010/3011/3012` 收拢为 2 处中央声明。② 15 条软档规则升 error，实测 290 个错误里 94% 是配置缺失（89 个项目补 `JccApiVisibility=public`、57 个补 IVT 登记），最终 0 警告 0 错误。③ **两处原判断被实测推翻**：`JCC9401` 并非「判定明确」，与 9402/9403 一样在 C# 引用语义下大量误报（104 处），整组退回 suggestion；`JCC12007` 是属性传递机制缺陷而非配置错误，同样退档。④ 升档抓到两个真 bug：`PluginManagerE2ETests` 的 `Task.Run` 捕获循环变量导致 5 个任务全卸载 `plugin-5`（测试形同虚设）、`MeshTransport` 的脆弱闭包。⑤ 编译耗时实验三轮 13 次全量：**本机噪声底（同配置波动达一个数量级）大于待测量，无法定量**，改用结构性判断——自研分析器非瓶颈，成本在 IO（`EmitCompilerGeneratedFiles` 默认改 false，全仓曾写 12,878 个生成文件）与项目图。⑥ 删除 `BuildInParallel=false` 死配置（MSBuild 任务参数误当项目属性，零消费点）与 `WarningsNotAsErrors` 逃逸口；落地 `Verify-WarningSuppression.py` 与 `Verify-AnalyzerRuleIds.py` 两个门禁脚本。全量编译 0/0，分析器测试 328/328。 |
| 2026-12-13 | 新增 ADR 0207 + TASK225：确立「AI 引导式诊断契约」——分析器首要服务对象是 AI，只阻止不引导等于废规则，要求诊断必须含根因 + 可执行替换 + 豁免出口，能拼出替换代码就必须拼。新增 `LinqIdioms` 组 JCC6020~6023（Where 折叠 / Count 比较 / 恒等 Select / 物化取数）与 JCC6031（循环内读时钟），均纯语法零语义。顺带修复 **JCC9305 重号**（与局部泄漏规则冲突，fire-and-forget 改 JCC9309，同步 pragma 与 3 处测试断言），补 8 条高频规则的修复引导，落地审计脚本 `Verify-AnalyzerGuidance.py`。全量编译 0 警告 0 错误，分析器测试 328/328。 |
| 2026-12-13 | 新增 ADR 0206 + TASK224：把 Rust 所有权语义的可判定子集映射到 C# 分析器，新增 `OwnershipFlow` 功能组与 JCC9401/9402/9403（using 变量外泄双重释放 / 多所有者 / use-after-move），沿用 0205 三级开关与 suggestion 观察档；明确拒绝借用检查与生命周期推演（C# 无生命周期标注，只能启发式猜测）。真机复现四类错误修复前零诊断，修复后全部命中且合规写法零误报，`-OwnershipFlow` 整组可摘；319/319 通过。附带修正 README 决策记录统计与仓库实际不一致（task 54→96、design 7→9）。 |
| 2026-12-13 | 新增 ADR 0205 + TASK223：分析器三级开关（JccAnalyzers 总开关 / JccAnalyzerFeatures 功能组 / .editorconfig 逐规则档位），关闭即不注册节点动作；新增 ClassicPitfalls 组与 JCC6801/6802/6803 三条经典 C# 错误规则（suggestion 观察档）。真机验证 L0 零诊断、L1 排除/白名单分叉、L2 升档红→回退绿；312/312 分析器测试通过；记录 CompilerVisibleProperty 漏登记导致开关静默失效的踩坑。 |
| 2026-12-13 | 新增 TASK221：真实用户走查第十七批（权限对话框路径重复）——追踪到 `PathPermissionChecker` 真实 ask 句式自带路径，而渲染层又从 description 抽路径单列一行；run56 反例 → run57 五帧正例，省略重复路径行并保留 patch 摘要；显式编译测试工程后 TUI 全量 3462 绿（附「主 slnx 不含 UI 测试工程，假绿」避坑）。 |
| 2026-12-13 | 新增 TASK220：真实用户走查第十六批（权限确认对话框真机链路）——用默认关闭的 `JCC_TUI_PERMISSION_PROBE` 走真实桥/渲染/按键（不调 LLM），真机复现并修复「回合外权限请求被主循环静默 Deny、对话框一帧不出」的 P0；run54 反例→run55 五帧正例，`PermissionDialogTests` 24 绿。 |
| 2026-12-13 | 新增 TASK219：真实用户走查第十五批（首屏登录态一致性）——修复 banner 恒显「API 按量计费」与 footer「未登录」同屏矛盾（P2，改用 BannerItem.LoggedIn 中性显示「未登录」）；核验合并 #998~#1005 后凭据链路无回归；附四列验收表与排除项（权限对话框/GUI/`/model` 登录门未改）。 |
| 2026-12-12 | 新增 TASK212：真实用户走查第八批（错误与身份链路）——修复 TUI 错误文案按帧宽折行（P1，长错文被硬裁）、Hub 冷启动抢跑被误诊成网络故障（P0）、401 只指向用不上的供应商（P1）、四处凭据位置文案点名全空的 auth.yml（P1）、本地拦截命令占住前台查询致后续回答全进后台（P0）；附环境漂移记录、排除项、四列验收表与唯一阻塞项（权限确认对话框因本机无有效凭据未能实操）。 |
| 2026-12-12 | 新增 TASK211：真实用户走查第七批（TUI 主路径）——修复 `/login` 同步交互锁死主循环（P0）、`/status` 与 `/doctor` 凭据真相不一致（P1）、未登录时诊断命令被登录门吞掉（P1）、ESC 取消被报成输入错误（P2）；附 ConPTY 逐帧走查工具说明、四列验收表与三条排除项。 |
| 2026-12-11 | 新增 FIX008：gh 缓存把可变 PR/CI 状态当不可变事实——PR/check-runs/actions runs 改为直连，API/GraphQL 改绝对 TTL 不续期，日志长缓存保留；附四列验收表与真机记录。 |
| 2026-12-11 | 新增 DSG058：后台投影统一设计（等待目标分组 + 通知断言/事实压实），含四列验收表与真机验收计划；当日施工完成，文档归档至 `implemented/design/`；模型级 `jcc -p` + Mock 模型验证"完成事实仅注入一次"，告警压实的模型级路径受 `-p` 宿主启动缺口限制（见文档 §9.4）。 |
| 2026-12-11 | 新增 ADR 0202：节点实例清单 / 插件目录 / Bridge 管道顺序统一由 YAML+源生成器展开，禁止手写第二份组织关系。 |
| 2026-12-10 | 新增 ADR 0201：真实用户走查按可用性/结构/易用性排序，要求实际复现与真机复验；TASK190 记录本批结果。 |
| 2026-12-08 | 文档治理重组（ADR 0193）：AGENTS.md 瘦身为"铁律+导航"；ADR 状态归位/降级/归档；新增阅读协议、目录地图、场景索引、编号登记；任务型 ADR 降级 8 个；全站 677 处历史坏链清零；代码内 ADR 编号引用核对（0018/0125 纠正、0046 改指 0180、0142 按实现证据转正、0178 保持 proposed）；补记 ADR 0196（安全 fail-closed 统收 SSRF/拦截器两条不变量） |
| 2026-10-11 | DSH 四状态分类；域级文档就近迁移到 modules/<domain>/docs/ |
| 2026-09-15 | 初始规范：全面重新归类为 9 个一级子目录 |
