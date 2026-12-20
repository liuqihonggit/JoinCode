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
| [`implemented/`](implemented/) | 当前有效的决策记录（adr 192 / design 9 / refactor 8 / task 150 / fix 7） | **活跃维护**：路径/符号/默认值/链接持续同步 |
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
| 2026-12-18 | 事件订阅规则**生产档升 error**（PR #1076 已合并）：`.editorconfig` 对生产路径启用 JCC9313 / JCC9314 error，测试路径保持 suggestion 观察档；修复 error 档暴露的 V1 心跳、MCP 进度通知、MCP 降级链凭证持有、ProactiveStateService 私有事件；全仓 239 项目编译通过，AotSafety.Tests 341/341；P4 测试存量 131 处候选待清。 |
| 2026-12-18 | 新增 ADR 0219 + TASK295：[**事件订阅 token 化与弱事件移除**](proposed/adr/architecture/0219-event-subscription-tokenization.md)。新分析器组 `EventSubscription`：JCC9313 禁止本解决方案源码一切 `event += / -=`、JCC9314 订阅凭证不得丢弃，初始 suggestion 档；公共 `Unsubscriber`；JCC9308 配对检查规则与 `WeakEventBroker` / `PluginContext.WeakSubscribe` 及测试归档到 `.xxx/`；`ChildActorHandle.Terminated` 改 `SetTerminatedHandler` 完成首批 AsyncLock 迁移；`AotSafety.Tests` 341/341、`AsyncLock.Tests` 546/546；JCC9313 红 4 处→绿 0/0、JCC9314 红 1 处→0/0。 |
| 2026-12-16 | 新增 TASK287：[**锁原语分析器按次数基线拦截**](implemented/task/TASK287-锁原语分析器按次数基线拦截.md)。根治 JCC4008 分析器对基线文件「整文件豁免」的漏洞：`ForbiddenLockPrimitiveRule` 改为解析 `路径\|允许次数`，编译结束按文件与源码位置排序后仅报超额出现；新增 3 条分析器测试（额度内不报/超额报新位置/0 额度不豁免）；`Verify-NoLockPrimitives.py` 移除 `\|0` 整文件豁免并删除陈旧条目；全量 slnx 0/0，`AotSafety.Tests` 336/336，临时在 `GoalEngineTests.cs` 新增 `SemaphoreSlim` 的真实 `dotnet build` 报 `error JCC4008`。 |
| 2026-12-16 | 新增 TASK285：[**状态机设计提示词与目标重置真机验收**](implemented/task/TASK285-状态机设计提示词与目标重置真机验收.md)。状态机设计规范写入关键词提示词 `state_machine_design`（yml 单源，先图→七项评审表→语义操作表代码落点→自检），`coding_philosophy`/`coding_config`/`verification` 补常驻约束，`jcc prompt --section` 可查关键词段，注入去重；诚实提示文案迁 `resources/honesty/notice.yml`，D-ToT 新增方向确认前缀/短语定向放行（不再被 `IsSupplement` 吞成补充要求）；`/goal` 补注册 `IGoalStateStore`/`IGoalRegistry`（真机持久化恢复）、reset/clear 回执与下一步提示、拼错子命令纠错、注册表透传约束；真机 `jcc.exe` 验证提示词注入一次、DTOT 方向放行、`/goal status/reset/rest/clear` 输出与落盘，并经 TUI 宿主真实入口 `/model` 切换验证诚实提示标题与方向确认文案。 |
| 2026-12-16 | 新增 TASK284：[**同一目标进度重置**](implemented/task/TASK284-同一目标进度重置.md)。`GoalOperation` 新增 `Reset`、`/goal reset` 从 `clear` 别名族拆为独立操作：`GoalStateTransitions.TargetStatus(operation)` 给出唯一目标状态、`Transit(state, operation)` 取代 `(state, target, trigger)`、`ResetProgress` 清空轮数/Token/暂停/达成/停滞时间/最近评估回 `Pursuing` 并保留 GoalId/Objective/Constraints/预算；`GoalEngine.ResetAsync` 清图节点运行态、重建对话历史并从第一步重启循环；`IGoalEngine` / `IGoalRegistry` / `PersistentGoalRegistry` / `GoalCommand` 两路径接通，刷新 `slash/help.txt`。slnx 0/0；`Clock.Tests` 553 通过、`GoalCommandTest` 52 通过；真机 `jcc.exe slash_call /goal '{"subcommand":"reset"}'` 输出「当前没有进行中的目标，无法重置」。 |
| 2026-12-16 | 新增 TASK280 + ADR 0213 §16：**环境变量语义词典与模块地图**。新增 `resources/config/env_catalog.yaml`（156 项：分类 / 受众 / 说明）并让 `Gen-UserReferenceDocs.py` 合并「源码读取点 + 词典语义」生成 `docs/reference/env-vars.md`，`Verify-EnvCatalog.py` 与源码读取集合双向对账并接入 `ci-unit-tests.yml`（`156 项：用户 111 / 诊断 23 / 内部 16 / 测试 6`）；`Sync-OrgReferenceDocs.py` 新增 `render_modules()`，从 `modules/*/README.md` 标题 + 217 个模块 csproj + 14 个 UI 工程 + 参数分域文件生成 `docs/reference/modules.md`（18 域 / 231 工程、可执行入口、跨域依赖、参数目录），`--check` 同闸守护；语言/LSP 映射与孤儿参数审计按收益评估留后。 |
| 2026-12-16 | 新增 TASK277 + ADR 0213 §15：**组织层可读性——参数分域、错误词典与门禁索引**。把 7945 行 / 1117 参数的单体 `feature_flags.yaml` 按 group 拆为 `resources/config/feature_flags/` 16 个分域文件（`flags.yaml`、`thresholds.yaml`、`params-<group>.yaml` ×14），加载器合并内嵌资源、跨文件重复 key 抛错、门禁聚合校验，计数不变（10 开关 / 6 阈值 / 1117 参数 / 97 TUI 参数）；新增 `resources/errors/catalog.yaml`（33 个 `ErrorCode` + 23 个 `ToolErrorCode`，含含义/原因/下一步）与 `Verify-ErrorCatalog.py` 枚举对账门禁；新增 `Sync-OrgReferenceDocs.py` 生成 `docs/reference/params.md`（域导航 + 全表）、`errors.md`、`gates.md`（38 个门禁脚本索引 + CI 接线）并以 `--check` 接入 `ci-architecture.yml`，`Verify-ErrorCatalog.py` 接入 `ci-unit-tests.yml`；已有 `env-vars.md`（156）/`slash-commands.md`（97）继续由源码生成，不重复造手写 YAML。slnx 0/0（3m04s）；Reasoning 385、Composition 1513 通过（1 已知环境失败）；真机 `/doctor params` 分域后仍正常且环境变量覆盖生效。 |
| 2026-12-16 | 新增 TASK275 + ADR 0213 §14：**Options 默认值与硬编码阈值迁移第四批**。前九阶段只覆盖 const 与默认参数，本轮从「非 const 阈值字面量」扫描入手，一次性迁移 128 项：主目录 990 → **1117** 参数（+127）、TUI 96 → **97**（+1）；`ReasoningOptions`/`ContextFoldThresholds`/`OutputLoopConfig`/`ShellExecutionConfig`/`V2BridgeConfig`/`BridgePollIntervalConfig`/`BridgeWorkPollOptions`/`V1+V2ReplBridgeTransport`/`ActorBase`/`AutoDreamConfig`/`CronJitterConfig`/`LspToolHandlers`/`DockerSandboxProvider`/`HousekeepingService`/`MemoryManagementToolHandlers`/`MemorySearchHistory` 等属性默认值直读 `FeatureFlagCatalog`，方法体阈值改局部读取，默认参数（7 个清理方法、`OutputLoopDetector` 构造 6 参数、`ActorBackpressure` 构造、`MemorySearchHistory`、`ToolResultItem` 构造）改可空 fallback；`ToolFoldingPolicy.MaxToolOutputLines` 转 `static readonly` 进 TUI 目录；台账 328 → **327** 项（compiletime=36）。门禁 `1117 参数 / 97 TUI 参数` 通过；slnx 与 3 个 slnx 外 UI 工程 0/0；18 个测试工程 **10428** 项通过；真机 `/doctor params` 展示 `ReasoningOptions.MaxNodes`/`ActorBase.AskTimeoutMs`/`V2BridgeConfig.HttpTimeoutMs` 且环境变量覆盖生效。 |
| 全局规范 / 跨模块架构决策 | `{状态}/adr/<主题>/` | 有"替代方案取舍"、长期约束所有人和所有未来改动 |
| 方案设计（可含多个候选） | `{状态}/design/` | 描述"怎么设计"，尚未收敛为规范 |
| 一次性执行（迁移/对齐/功能实现） | `{状态}/task/` | 有明确完成态，完成后价值递减 |
| 缺陷修复记录 | `{状态}/fix/` | 复现 → 根因 → 修复 → 验收 |
| 重构记录 | `{状态}/refactor/` | 结构调整、行为不变 |
| 面向用户的全量参考表 | [`reference/`](reference/) | **生成物**：命令 / 参数 / 环境变量 / 配置文件 / 错误词典 / 门禁索引 / 模块地图，禁止手改（见下） |

[`reference/`](reference/) 不是决策记录，而是脚本生成的用户手册附件：
`Gen-UserReferenceDocs.py` 从源码特性（`[ChatCommand]` / `[CliOption]` / `CliArgParser.g.cs` / `AppDataPaths`）抽取命令/参数/环境变量/配置文件，环境变量分类/受众/说明合并自 `resources/config/env_catalog.yaml`；`Sync-OrgReferenceDocs.py` 从组织层 YAML、门禁脚本与 csproj/README 生成 `params.md` / `errors.md` / `gates.md` / `modules.md`。改源码或数据源后重跑对应脚本刷新；README 只保留 3 屏上手 + 指向这里的链接，长表格一律进 `reference/`。

**判定口诀：将来是否有人会违反它？** 会 —— ADR；只是"做过这件事" —— TASK / FIX / REFACTOR。

**记录原则**：文档不写可从代码/git/目录推导的事实，不冗余、不冗长，只留重大结论与简单提示；踩坑记录写清当前条件（日期/版本/平台/前提），条件失效即标注；同类问题出现两次才收录。

⛔ 禁止把 bug 修复报告、一次性功能实现、阶段化迁移计划写成 ADR（历史遗留已按 ADR 0193 降级到 task/design/refactor/fix）。

---

## ADR 目录地图（implemented/adr，14 个主题，204 个）

> 数量以目录实测为准；新增 ADR 后请同步本表钩子。

| 目录 | 数量 | 主题 | 何时读 | 代表 ADR |
|------|------|------|--------|----------|
| [`architecture/`](implemented/adr/architecture/) | 41 | 总体架构、设计理念、宿主、TUI/GUI、Agent Hub、轮次闸门 | 动宿主/进程模型/前后端协议/组织与验证理念 | 0008 归档不删除 · 0137 就近隔离 · 0143 DSH 前端托管 · 0149 默认 TUI 宿主 · 0155 AgentHub · 0164 轮次闸门 · 0193 文档治理 · 0197 内置供应商预设 · 0198 后台现状投影 · 0199 设计理念 · 0201 真实用户体验 · 0217 ReAct 感知状态 |
| [`cli_jcc/`](implemented/adr/cli_jcc/) | 5 | jcc CLI 参数、搜索、工具暴露、NDJSON 输出 | 动命令行入口/参数解析/输出格式 | 0069 参数重构 · 0070 rg 引擎 · 0155 NDJSON 对齐 · 0157 工具节点 CLI |
| [`component_strategy/`](implemented/adr/component_strategy/) | 25 | 组件封装、源码生成器、DI 装配、工程哲学 | 新增组件/生成器/服务装配/取舍判断 | 0020 封装 · 0023 减法 · 0079 反例 · 0086 选型锁 · 0180 YAML 装配 · 0181 手写 DI 边界 · 0202 声明式组织推广 |
| [`context_prompt/`](implemented/adr/context_prompt/) | 6 | 上下文压缩、提示词、循环检测、缓存 | 动提示词/上下文窗口/注入 | 0053 分层压缩 · 0054 循环干预 · 0156 窗口预防 · 0169 注入透明化 |
| [`data_core_selection/`](implemented/adr/data_core_selection/) | 25 | 数据结构、容器、Actor 组件、索引存储 | 选容器/动并发数据结构/索引 | 0085 容器选型 · 0091 Actor 双工 · 0093 资源管理 · 0112 Dispose · 0128 Named Mutex · 0137 就近隔离 |
| [`endpoint_update/`](implemented/adr/endpoint_update/) | 5 | 对外端点、自动更新、发布 | 动网络地址/更新源/发布 | 0063 统一端点 · 0064 可插拔更新源 · 0226 GitHub Release 与启动更新检查 · 0229 GitHub API 动态路由 · 0230 按实测延迟排序路由 |
| [`engineering_ci_test/`](implemented/adr/engineering_ci_test/) | 26 | 测试、验收、CI 拓扑、分析器 | 写测试/动 CI/排红/动分析器开关/加规则/调严格度 | 0080 真机验收 · 0134 分层 CI · 0185 纵深防御验收 · 0186 启动预算 · 0187~0191 CI 拓扑 · 0194 只守关键点 · 0205 分析器开关与严格度棘轮 · 0206 Rust 所有权可迁移子集 · 0207 AI 引导式诊断契约 · 0208 抑制治理与编译成本归因 · 0209 豁免归零 · 0210 配置层豁免归零 |
| [`file_io_span/`](implemented/adr/file_io_span/) | 2 | 文件 IO、mmap/Span | 动文件读写底层 | 0071 EditFileAsync · 0072 mmap+PLINQ |
| [`interaction/`](implemented/adr/interaction/) | 10 | Git/PR 流程、gh 工具、AI 交互纪律、权限确认 | 动 GitHub/合并/push/工具链 | 0003 rebase · 0026 PR 两段式 · 0073 gh REST · 0078 合并同义词 · 0142 权限确认异步 · 0195 工具回退链 |
| [`persistence_actor/`](implemented/adr/persistence_actor/) | 10 | Actor 邮箱、持久化管道、文件监控、CI 日志下钻 | 动持久化/消息/监控 | 0025 邮箱基类 · 0068 持久化管道 · 0074 监督树 · 0101 文件监控 · 0118 同步 Handle |
| [`platform_transport/`](implemented/adr/platform_transport/) | 8 | 平台环境规则、传输回退、纵深防御、Sandbox | 动 Windows 环境/传输/Sandbox | 0033 回退链 · 0036 纵深防御 · 0084 Windows 规则 · 0161 Sandbox 真值 · 0212 仓库大小写 |
| [`script_path_validation/`](implemented/adr/script_path_validation/) | 5 | 路径归一化、Shell 超时、错误自愈 | 动路径/Shell 执行 | 0061 超时捕获 · 0095 PathNormalizer · 0096 失败重试 |
| [`security_concurrency/`](implemented/adr/security_concurrency/) | 17 | 锁、并发、权限、危险分级、fire-and-forget、fail-closed、TCS 续体 | 动锁/权限/并发/安全边界/异步信号 | 0047 危险分级 · 0052 AsyncLock · 0155 fire-and-forget · 0168 CLI 鉴权 · 0171 执行票据 · 0196 安全 fail-closed · 0200 TCS 续体 |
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

历史变更请用 `git log -- docs/` 查看；本文件不再逐条追写任务/PR 内容，避免并行分支冲突。
