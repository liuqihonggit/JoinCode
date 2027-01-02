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
| [`implemented/`](implemented/) | 当前有效的决策记录（adr 245 / design 6 / refactor 9 / task 283 / fix 25） | **活跃维护**：路径/符号/默认值/链接持续同步 |
| [`archived/`](archived/) | 已实施但不再活跃（adr 13 / design 11 / fix 4 / plan 3 / refactor 1 / task 3） | **冻结只读**：只作历史背景，不因后续变化更新 |
| [`proposed/`](proposed/) | 提议中、待讨论（adr 21 / design 42 / task 153） | **待转化**：讨论后转 implemented 或 rejected |
| `rejected/` | 被否决的方案 | 仅保留能防止重蹈覆辙的 |

> 上列计数为 2026-12-22 实测值。文档数量随每次 PR 变化，以 `find docs/<状态>/<类型> -name '*.md' | wc -l` 为准；新增文书须同步更新本表与下方目录地图（条例第三十七条「避免陈旧」的直接要求），`Verify-DocMetadata.py --check-index` 会机械对账。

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
| 全局规范 / 跨模块架构决策 | `{状态}/adr/<主题>/` | 有"替代方案取舍"、长期约束所有人和所有未来改动 |
| 方案设计与 AB/AAB/消融实验设计 | `{状态}/design/` | 核心产出是"多候选取舍"或"实验设计"（假设/分组/变量/指标/判据）；尚未收敛为规范。⛔ 不是一次性执行计划 |
| 一次性执行（迁移/对齐/功能实现） | `{状态}/task/` | 有明确完成态，完成后价值递减；实验执行过程与结论也写这里，不写 design |
| 缺陷修复记录 | `{状态}/fix/` | 复现 → 根因 → 修复 → 验收 |
| 重构记录 | `{状态}/refactor/` | 结构调整、行为不变 |
| 面向用户的全量参考表 | [`reference/`](reference/) | **生成物**：命令 / 参数 / 环境变量 / 配置文件 / 错误词典 / 门禁索引 / 模块地图，禁止手改（见下） |

[`reference/`](reference/) 不是决策记录，而是脚本生成的用户手册附件：
`Gen-UserReferenceDocs.py` 从源码特性（`[ChatCommand]` / `[CliOption]` / `CliArgParser.g.cs` / `AppDataPaths`）抽取命令/参数/环境变量/配置文件，环境变量分类/受众/说明合并自 `resources/config/env_catalog.yaml`；`Sync-OrgReferenceDocs.py` 从组织层 YAML、门禁脚本与 csproj/README 生成 `params.md` / `errors.md` / `gates.md` / `modules.md`。改源码或数据源后重跑对应脚本刷新；README 只保留 3 屏上手 + 指向这里的链接，长表格一律进 `reference/`。

**判定口诀：将来是否有人会违反它？** 会 —— ADR；只是"做过这件事" —— TASK / FIX / REFACTOR。

**记录原则**：文档不写可从代码/git/目录推导的事实，不冗余、不冗长，只留重大结论与简单提示；踩坑记录写清当前条件（日期/版本/平台/前提），条件失效即标注；同类问题出现两次才收录。

⛔ 禁止把 bug 修复报告、一次性功能实现、阶段化迁移计划写成 ADR（历史遗留已按 ADR 0193 降级到 task/design/refactor/fix）。

---

## ADR 目录地图（implemented/adr，14 个主题，245 个）

> 数量以目录实测为准；新增 ADR 后请同步本表钩子。

| 目录 | 数量 | 主题 | 何时读 | 代表 ADR |
|------|------|------|--------|----------|
| [`architecture/`](implemented/adr/architecture/) | 75 | 总体架构、设计理念、宿主、TUI/GUI、Agent Hub、轮次闸门、项目风格总条例、跨项目移植、规则位阶与弹性、感知独立进程、执行方案开关、供应商档案、配置写入自证、提示词装配清单、用户工程防污染、git 数据参数 argv、中间件接线门禁、审查闭环收敛、通用用户配置中心、技能标签词表与检索引导、技能目录分页搜索与词表引导、遥测 OTLP 导出 | 动宿主/进程模型/前后端协议/组织与验证理念/规则可移植性/冲突解释/感知实时服务/执行方案切换/供应商定义/配置写入/提示词装配顺序/防污染防御/技能标签与检索引导/技能分页搜索/遥测导出 | 0008 归档不删除 · 0137 就近隔离 · 0143 DSH 前端托管 · 0149 默认 TUI 宿主 · 0155 AgentHub · 0164 轮次闸门 · 0193 文档治理 · 0197 内置供应商预设 · 0198 后台现状投影 · 0199 设计理念 · 0201 真实用户体验 · 0217 ReAct 感知状态 · 0241 JCC-A 条例 · 0242 跨项目移植 · 0243 位阶与二值验收 · 0244 感知独立进程 · 0247 元记忆固定预算 · 0248 记忆布线统一 · 0249 记忆索引与主题分层 · 0251 记忆时效统一提示 · 0252 两层扁平后台蜂群编队架构 · 0253 全前台与全后台执行方案三级开关 · 0255 自定义供应商档案与共享存储 · 0256 配置写后重读自证 · 0257 提示词零件装配清单与工作流倒置开关 · 0258 用户工程防污染 · 0259 git 数据参数 argv · 0260 中间件接线门禁 · 0261 审查闭环收敛 · 0262 通用用户配置中心 · 0263 技能标签词表与检索引导 · 0264 技能目录分页搜索与词表引导 · 0269 遥测 OTLP 用户自定义端点 |
| [`cli_jcc/`](implemented/adr/cli_jcc/) | 8 | jcc CLI 参数、搜索、工具暴露、统一入口、NDJSON 输出 | 动命令行入口/参数解析/输出格式 | 0069 参数重构 · 0070 rg 引擎 · 0155 NDJSON 对齐 · 0157 工具节点 CLI · 0265 工具目录统一入口 · 0266 工具暴露登记表与可组合门控 · 0267 工具三层放置与宿主 exec 调度 |
| [`component_strategy/`](implemented/adr/component_strategy/) | 28 | 组件封装、源码生成器、DI 装配、工程哲学 | 新增组件/生成器/服务装配/取舍判断 | 0020 封装 · 0023 减法 · 0079 反例 · 0086 选型锁 · 0180 YAML 装配 · 0181 手写 DI 边界 · 0202 声明式组织推广 · 0245 域名安全门闸 · 0246 抓取供应商模板 |
| [`context_prompt/`](implemented/adr/context_prompt/) | 7 | 上下文压缩、提示词、循环检测、缓存 | 动提示词/上下文窗口/注入 | 0053 分层压缩 · 0054 循环干预 · 0156 窗口预防 · 0169 注入透明化 · 0270 提示词槽位片段装配 |
| [`data_core_selection/`](implemented/adr/data_core_selection/) | 25 | 数据结构、容器、Actor 组件、索引存储 | 选容器/动并发数据结构/索引 | 0085 容器选型 · 0091 Actor 双工 · 0093 资源管理 · 0112 Dispose · 0128 Named Mutex · 0137 就近隔离 |
| [`endpoint_update/`](implemented/adr/endpoint_update/) | 6 | 对外端点、自动更新、发布 | 动网络地址/更新源/发布 | 0063 统一端点 · 0064 可插拔更新源 · 0226 GitHub Release 与启动更新检查 · 0229 GitHub API 动态路由 · 0230 按实测延迟排序路由 · 0254 整包自更新器 jcc-update |
| [`engineering_ci_test/`](implemented/adr/engineering_ci_test/) | 32 | 测试、验收、CI 拓扑、分析器 | 写测试/动 CI/排红/动分析器开关/加规则/调严格度 | 0080 真机验收 · 0134 分层 CI · 0185 纵深防御验收 · 0186 启动预算 · 0187~0191 CI 拓扑 · 0194 只守关键点 · 0205 分析器开关与严格度棘轮 · 0206 Rust 所有权可迁移子集 · 0207 AI 引导式诊断契约 · 0208 抑制治理与编译成本归因 · 0209 豁免归零 · 0210 配置层豁免归零 · 0250 死代码审计宿主 |
| [`file_io_span/`](implemented/adr/file_io_span/) | 2 | 文件 IO、mmap/Span | 动文件读写底层 | 0071 EditFileAsync · 0072 mmap+PLINQ |
| [`interaction/`](implemented/adr/interaction/) | 10 | Git/PR 流程、gh 工具、AI 交互纪律、权限确认 | 动 GitHub/合并/push/工具链 | 0003 rebase · 0026 PR 两段式 · 0073 gh REST · 0078 合并同义词 · 0142 权限确认异步 · 0195 工具回退链 |
| [`persistence_actor/`](implemented/adr/persistence_actor/) | 10 | Actor 邮箱、持久化管道、文件监控、CI 日志下钻 | 动持久化/消息/监控 | 0025 邮箱基类 · 0068 持久化管道 · 0074 监督树 · 0101 文件监控 · 0118 同步 Handle |
| [`platform_transport/`](implemented/adr/platform_transport/) | 9 | 平台环境规则、传输回退、纵深防御、Sandbox | 动 Windows 环境/传输/Sandbox | 0033 回退链 · 0036 纵深防御 · 0084 Windows 规则 · 0161 Sandbox 真值 · 0212 仓库大小写 |
| [`script_path_validation/`](implemented/adr/script_path_validation/) | 5 | 路径归一化、Shell 超时、错误自愈 | 动路径/Shell 执行 | 0061 超时捕获 · 0095 PathNormalizer · 0096 失败重试 |
| [`security_concurrency/`](implemented/adr/security_concurrency/) | 18 | 锁、并发、权限、危险分级、fire-and-forget、fail-closed、TCS 续体 | 动锁/权限/并发/安全边界/异步信号 | 0047 危险分级 · 0052 AsyncLock · 0155 fire-and-forget · 0168 CLI 鉴权 · 0171 执行票据 · 0196 安全 fail-closed · 0200 TCS 续体 |
| [`state_machine_serialization/`](implemented/adr/state_machine_serialization/) | 10 | 状态机、JSON 序列化、DI 模式（0046 已废）、配置 YAML 化、错误码 | 写状态机/序列化/配置/错误码 | 0040 FSM · 0042 RelaxedJson · 0045 ConfigureAwait · 0133 JSON DTO · 0176 配置 YAML |

---

## 场景索引（我要做 X → 先读哪些）

| 我要做… | 先读（主题/编号） |
|---------|------------------|
| 写 C# 异步 / Dispose / 后台任务 | data_core_selection/0093、0112；state_machine_serialization/0045；security_concurrency/0155、0200 |
| 写 JSON 序列化 / DTO | state_machine_serialization/0042、0133 |
| 新增/修改服务装配、配置模型 | component_strategy/0179、0180、0181、0182、0183、0184；state_machine_serialization/0176 |
| 写用户配置（settings/auth/vendors）或新增配置写入动作 | state_machine_serialization/0176；architecture/0255、0256 |
| 新增工具 / MCP 工具 | component_strategy/0014、0135；platform_transport/0035；cli_jcc/0157、0266 |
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
| 写任何代码 / 项目风格总规范（分层、YAML、状态机、防御、废锁、真机验收） | **architecture/0241（JCC-A 条例）**；`resources/jcca/regulation.yaml` |
| 理解设计理念 / 决定代码怎么组织与验证 | architecture/0199；component_strategy/0180；engineering_ci_test/0186、0194 |
| 写规范文书 / 三要素与有效期 / 规则是否适用 | **architecture/0241 第十章（37~41 条）**；`resources/jcca/doc_metadata.yaml`；architecture/0242 §2 |
| 改条例 / 规则冲突 / 规则位阶 / 要求分层分批 | **architecture/0241 第十一章（42~43 条）**；architecture/0243（位阶、有限原则、分批验证细则） |
| 开关 / 真机二值验收 / 截图与键鼠回放 | **architecture/0241 第十三条、第二十五条**；architecture/0243 D2；`resources/prompts/sections/rules/binary_switch_acceptance.yml` |
| 推广治理到别的项目 / 方向不明的取证 / 质问派发者 | architecture/0242（先探测再分析、三层规则）；architecture/0243 D4（短提示 `governance_portability` 关键词触发）；design/DSG077（AB 实验设计） |
| 设计 AB / AAB / 消融实验 | **design/DSG077**（实验设计体例样板）；architecture/0241 第二十八条；不要写进 task |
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

