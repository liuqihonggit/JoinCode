# TASK189 真实用户走查体验修复批次

> 状态：已实施（2026-12-10）
> 背景：以真实用户身份走查 jcc（CLI 首跑 / 正常对话 / bridge TUI 链路 / 斜杠命令全集），
> 记录体验不佳项，按重要性排序后逐个修复。所有结论以真机输出为准（MockServer + bridge_serve NDJSON）。

## 1. 走查面

| 面 | 手段 | 结果摘要 |
|----|------|----------|
| 帮助/版本 | `jcc -h`、`jcc --version` | 正常 |
| 首跑无配置 | 干净环境 `-p` | 401 引导含 /login，退出码 10 正确 |
| 正常对话 | MockServer `-p` / `bridge_serve` | 正常 |
| 斜杠命令全集 | bridge_serve 多轮 `/help /status /cost /model /usage /stats /?? /goal` | 命中下述问题 |
| goal 生命周期 | `/goal [提示]` → pause/resume/clear | 修复后正常 |

## 2. 问题清单与排序（重要性从高到低）

| # | 问题（真实用户视角） | 重要性 | 根因 |
|---|----------------------|--------|------|
| 1 | `/cost` 会话费用恒 $0、`/status` Token 用量恒"暂无"、`/usage` `/stats` 恒空 | P0 信任崩坏（费用/用量全不可信） | 主代理路径绕过 QueryLoop/ProcessUsage 中间件，CostTracker 无生产者；UsageTracker 未接线 |
| 2 | TUI/GUI 下 `/status` 会话ID空、`/rename` `/fork` `/resume` `/thinkback` 按空 ID 工作 | P0 功能失效 | 共享执行链路 `SlashCommandRunner`/`SlashToMcpAdapter` 未填 `ChatCommandContext.SessionId` |
| 3 | TUI/GUI 输入 `/??` 得到空白回合，且需求澄清横幅以裸文本直写 NDJSON 协议管道 | P1 协议污染 + 功能假死 | 命令走物理 stdout 重开 + `Console.ReadLine` 循环；bridge stdin 是协议流，读不到输入即空退出 |
| 4 | `/goal`（空参）把内部 GoalSpec 收集提示词整段当"目标"展示（含 `\u003C` 转义、JSON Schema） | P1 观感崩坏/像泄漏内部提示词 | 引擎 objective 即收集提示词，`ShowGoalState` 原样打印；示例 JSON 用默认 HTML 安全编码 |
| 5 | `[DIAG-*]` 生命周期诊断默认泄漏用户 stderr（如 `[DIAG-TERM] ReadLine...`、/diff /security-review 的 40+ 探针行） | P1 噪音 | `Diag.WriteLifecycle` 无条件输出，与类注释"默认隐藏"相悖 |
| 6 | `/help` 所有命令落入"其他"分类 | P2 可用性 | 共享链路从分类节点重建注册表时未回填 `Category` |
| 7 | `/status` 持续时间恒 0 秒 | P2 数据错误 | 命令上下文默认 `SessionStartedAt=Now`，共享链路未传引擎会话开始时间 |
| 8 | 每次启动两条 deepseek 401 警告（预设共用同一失效凭据） | P2 噪音 | 逐供应商各发一条 Warning |
| 9 | TabPanel 双标签在无交互宿主被拍平（`[概览]`+`概览` 重复表头）、/cost /stats /model 中英混排 | P3 观感 | 设计如此 + 渐进式双语未收口 —— 本批**未修**，记录待后续 |

## 3. 修复映射

| 问题 | 落点 | 决策 |
|------|------|------|
| 1 | `SessionController.RecordUsageForSession`（主代理每 Completion 记账，模型缺失时用 IFastModeService 兜底）；`ChatUsageProcessor` 传会话ID；`/status /usage /stats` 读 CostTracker 会话/今日/累计 | 记账真相收敛到 CostTracker；主代理路径不重复走中间件记账 |
| 2 | `SlashCommandRunner` / `SlashToMcpAdapter` 从 `IChatContextManager` 填充 `SessionId`/`SessionStartedAt` | 引擎上下文管理器是会话身份唯一真相 |
| 3 | `AskClarifyCommand` headless 分支：无参给用法引导；带参单轮澄清；仅真实终端才重开物理 stdout | 命令不得写宿主协议管道 |
| 4 | `GoalCommand` 启动回执只渲染 ID/状态；状态视图目标首行限长 80；`GoalSpecPromptBuilder` 用 `RelaxedJsonSerializer` | 内部提示词不进入用户视图 |
| 5 | `Diag.WriteLifecycle` 受 `JCC_DEBUGLOG` 门控；新增 `Diag.WriteNotice`（始终输出）承接 10 处用户可见警告/进度行 | 诊断与用户通知分通道 |
| 6 | `SlashCommandRunner` 注册命令时按节点分类回填 | 分类元数据随节点同源 |
| 7 | `IChatContextManager.SessionStartedAtUtc`（SwitchSession 重置），宿主透传 | 会话计时归会话上下文 |
| 8 | `ModelListFetcher` 失败汇总为单条 Warning，明细降 debug | 保留"配了但用不了"告知，消除刷屏 |

## 4. 验收表（四列）

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| Diag 通道拆分 | 68 处 WriteLifecycle；10 处用户通知迁移 | ✅ | `-p "hi"`：stderr 0 条 `DIAG-`，`[AI助手]开始处理/[AI对话结束]/[EXIT]` 保留（EXIT=0）；bridge /status stderr 无 `[DIAG-TERM]` |
| 会话标识注入 | /cost /status /stats /rename /fork /resume /thinkback 等 | ✅ | bridge `/status`：`会话ID: 20261210-1115-w3-w3-parent-2`；`/cost` session `$0.0754` + gpt-4o 用量明细 |
| 主代理记账 | 每 Completion → CostTracker(sessionId) | ✅ | `cost-tracking.json` 新增记录 `gpt-4o in 6721 out 50 session 20261210-1115-...`；`/status` Token 用量 `输入 6,721 / 输出 50 / 会话费用 $0.0754` |
| 命令上下文时间 | /status 持续时间、/stats Longest Session | ✅ | bridge 延迟 4s 后 `/status`：`持续时间: 4秒` |
| /?? headless | TUI/bridge 无参引导、带参单轮 | ✅ | bridge `/??`：原始协议行 0 条，收到引导文案；`/?? 我想做一个登录页`：原始行 0 条，收到 AI 回复 |
| /goal 展示收口 | 启动回执、状态视图 | ✅ | bridge `/goal`：`◎ /goal 已启动 ID: goal_0001_... 状态: 运行中`；再次 `/goal`：`目标:` 仅首行，无 JSON Schema |
| /help 分类 | 共享链路命令注册表 | ✅ | bridge `/help`：按 `[会话]/[模型]/[代码]...` 分组 |
| 模型拉取告警 | ModelListFetcher | ✅ | `-p` 启动：单条 `[ModelListFetcher] 3 个供应商模型列表拉取失败（openai(...)、deepseek(401 凭据无效或已过期)、deepseek-anthropic(401 ...)）` |
| 单元测试 | GoalCommandTest / AskClarifyCommandTest / Status/Usage/Cost/SlashCommandRunner / ChatContextManager / ChatUsageProcessor / ModelListFetcher | ✅ | Composition 36 通过；Host 41+8 通过；Brain.Context 38 通过；Guard.Config 10 通过；全仓分域编译绿 |

## 5. 未验证路径 / 残余风险

- 真实交互式 TTY 下 `/??` 多轮循环未在本轮重测（逻辑未改，仅新增 headless 分支；单测以 Pipe 输入覆盖带参单轮）。
- native TUI（Rust 桥客户端）渲染未直接目测，以 bridge_serve NDJSON 事件流等价验证。
- TabPanel 拍平与中英混排（问题 9）未修，留待后续批次。
- `/cost` 中 gpt-4o 定价不在用户模型配置内，走默认价并提示可能有偏差 —— 属定价配置面，非本批范围。

## 6. 提交记录

- `d275a6dca` fix: 生命周期诊断默认隐藏，用户可见通知走独立通道
- `2f625b27d` fix: TUI/GUI 斜杠命令补齐引擎会话标识
- `dfe6ffc62` fix: 主代理路径补用量记账并统一成本展示口径
- `8ec620087` fix: 目标收集模式不再把内部提示词当目标灌屏
- `11e022b39` fix: 无交互终端下需求澄清不再空转与污染协议流
- `15950eeb9` fix: 模型拉取失败警告合并为单条摘要
- `2504367b6` feat: 会话启动时间随上下文管理器暴露，/status 持续时间不再恒为 0
- `812e21245` fix: TUI/GUI 帮助命令分类恢复
