# TASK294 真实用户走查第四十五批 — 确认门、模型兜底与错误详情收口

- 起点：`w2 = 208f4cf13`（TASK293 已合并）。
- 方式：真实 `jcc.exe -p` 在隔离数据目录下走查全部公开命令及其边界参数，随后对命中项统一修复并按逻辑拆分提交。
- 遵循 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：先真实复现，确认门必须真实生效，模型/网络不可用不能伪装成命令结果，错误必须带可行动下一步。

## 1. 问题与判定

| # | 路径 | 修复前现象 | 判定 |
|---|------|------------|------|
| 1 | `/install nodejs` | 输出「步骤 1/2: 确认安装」「按 Enter 确认开始安装」后没有等待输入，直接进入安装并调用模型；模型不可用时原样输出「抱歉，我无法生成回复。」 | P0 虚假确认 + 兜底泄漏，修 |
| 2 | `/ultraplan 测试` | 打印目标后直接输出「抱歉，我无法生成回复。」，没有任何失败说明或下一步 | P1 兜底泄漏，修 |
| 3 | `/ultraplan 测试 --execute` | 只显示 `超级计划失败: [BRN010] 执行计划失败`；`PlanService.ExecutePlanWithResultAsync` 已写入 `Error` 却又抛出统一 `WorkflowException`，真实 HTTP/凭据原因丢失 | P0 错误详情丢失，修 |
| 4 | `/compact`（有历史时） | 摘要生成异常时用「[无法生成摘要]」覆盖真实历史；ChatService 返回通用兜底时把「抱歉，我无法生成回复。」写入摘要 | P0 历史数据被污染，修 |
| 5 | `/insights deep` / `/insights report` / Facet 摘要 / 长会话摘要 | deep 只判空白会把兜底文案当洞察展示；report 把兜底文案写进 HTML；摘要链把兜底文案当正常摘要继续拼接 | P1 兜底文案进入产物，修 |
| 6 | `/btw 1+1`（空响应路径） | fork 代理无内容时仍打印空回答区段；未统一识别通用兜底 | P2 空态不可辨，修 |
| 7 | 自定义聊天命令（`CustomChatCommand`） | 直接打印 `SendMessageAsync` 结果且未传取消令牌；模型不可用时泄漏兜底文案 | P1 兜底泄漏，修 |
| 8 | `/mcp reconnect|enable|disable missing`、`/mcp remove missing` | 只报「未找到 MCP 服务器」，不提示用哪个命令查看已有服务器 | P2 引导断裂，修 |
| 9 | `/tasks detail|kill|complete missing` | detail/kill 输出「未找到任务: missing」但不给下一步；complete 输出「完成任务失败: 任务 missing 不存在」，同一组子命令三种口径 | P2 错误口径不一致，修 |
| 10 | `/doctor params 0`、`/doctor params abstractions 0` | 0 被静默钳成第 1 页；而页码 999 会提示「超出范围，已按末页显示」，非法页码行为不一致 | P2 边界静默容忍，修 |

## 2. 修复与测试

| 根因 | 改动 | 测试 |
|------|------|------|
| `InstallCommand` 只用 `StepFlow` 打印确认步骤，`stepResult < 0` 永不成立，没有调用 `context.Confirm` | 有目标参数时先调用 `context.Confirm`，拒绝或无确认通道时输出「安装已取消/需要交互确认」；改为单阶段状态提示并处理模型兜底 | 新增 `InstallAndAiResponseFeedbackTest`：非交互取消、拒绝取消、确认后兜底提示、确认后正常输出 |
| `UltraplanCommand` 非执行分支直接打印 `SendMessageAsync` 结果 | 用统一兜底判定，模型不可用时提示 `/status` 检查模型与凭据 | 新增 `UltraplanCommand` 兜底响应测试；`--execute` 失败详情展示测试 |
| `PlanService.ExecutePlanWithResultAsync` catch 分支已填 `executionResult.Error` 后又抛出通用 `[BRN010]` | catch 返回携带真实 `Error` 的失败结果；`ExecutePlanAsync` 负责对字符串型调用方抛出带具体原因的 `WorkflowException`，保留接口语义 | `UltraplanCommandTests` 13/13、`VerifyPlanExecutionToolHandlersTests` 4/4；真实 `/ultraplan 测试 --execute` 展示 HTTP 400 凭据原因 |
| 四个命令各自复制 `EmptyResponseFallback` 常量，新命令各自漏判 | `ChatCommandBase.IsEmptyResponseFallback` 统一判定空白与兜底文案；Init/Insights/Review/SecurityReview 改用统一入口 | Composition.Tests 1551/1551 |
| `CompactCommand` 摘要失败返回占位文案并继续 `CompactHistoryAsync` | 摘要异常或兜底时返回 null，命令直接结束且不写历史；真实提示由错误处理/警告输出 | `CompactCommandTest` 更新失败用例并新增兜底用例，断言不调用 `CompactHistoryAsync` |
| `InsightsCommand` deep/report/facet/summarize 多处只用空白判断 | deep、report、summarize 全部改用统一兜底判定；report 无洞察时为空字符串并提示仅保留统计；Facet 跳过兜底 | Composition.Tests 1551/1551 |
| `BtwCommand` 未对空响应/兜底做识别 | 无有效回答时输出模型/网络不可用提示 | Composition.Tests 1551/1551 |
| `CustomChatCommand` 直接打印结果且未传取消令牌 | 传入 `context.CancellationToken`，统一兜底提示并处理取消 | Composition.Tests 1551/1551 |
| MCP/任务子命令缺参或找不到目标时没有下一步 | `/mcp reconnect|enable|disable|remove` 找不到时追加 `/mcp list`；`/tasks detail|kill|complete` 统一「未找到任务」并追加 `/tasks list` | 真实 `/mcp ... missing`、`/tasks ... missing` 验证输出 |
| `DoctorCommand.ParseParameterView` 使用 `Math.Max(1, page)` 静默修正非正数 | 页码小于 1 直接报「页码需为正整数」并给出对应域示例 | 新增 `DoctorCommandTest.Execute_ParamsZeroPage_RejectsWithPositiveIntegerHint`；真实命令验证 |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 统一模型兜底判定 | `ChatCommandBase.IsEmptyResponseFallback` 及 Init/Insights/Review/SecurityReview/Install/Ultraplan/CustomChat/Btw/Compact | 是 | 是：Composition.Tests 1551/1551；`/ultraplan 测试` 真实输出「未生成计划（模型或网络不可用）；请用 /status 检查模型与凭据后重试」 |
| 安装真实确认门 | `InstallCommand.ExecuteAsync` | 是 | 是：真实 `/install nodejs` 输出「即将安装: nodejs / AI 将自动检测操作系统并使用合适的包管理器。 / 确认开始安装？（非交互模式自动拒绝） / 安装已取消」，未调用模型 |
| 计划失败详情透传 | `PlanService.ExecutePlanWithResultAsync` / `ExecutePlanAsync` / `UltraplanCommand` / `VerifyPlanExecutionToolHandlers` | 是 | 是：真实 `/ultraplan 测试 --execute` 输出「=== 计划执行失败 ===」并展示 `[Hub.StreamingChatCompletion] HTTP 400: 凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY）...`；Host.Tests 13/13、McpToolDispatch.Tests 4/4 |
| 压缩历史保护 | `CompactCommand` | 是 | 是：Composition.Tests 覆盖摘要异常与兜底响应两条路径均不调用 `CompactHistoryAsync` |
| MCP/任务下一步提示 | `McpCommand` / `TasksCommand` | 是 | 是：真实 `/mcp reconnect missing` 等输出追加「使用 /mcp list 查看已配置的 MCP 服务器」；`/tasks detail missing`、`/tasks complete missing` 统一「未找到任务: missing」并提示「使用 /tasks list 查看任务列表」 |
| 医生参数页码校验 | `DoctorCommand.ParseParameterView` | 是 | 是：真实 `/doctor params 0` 输出「页码需为正整数（收到: 0），例如 /doctor params 2。用法: /doctor [params [域] [页码]]」；`/doctor params abstractions 0` 输出对应域示例 |

## 4. 统一验证

- 编译：`JoinCode.csproj` 0 警告 0 错误；`Composition.Tests.csproj` 0 警告 0 错误。
- 测试：Composition.Tests **1551/1551** 全部通过；Host.Tests Ultraplan 过滤 **13/13**；McpToolDispatch.Tests VerifyPlanExecution 过滤 **4/4**。
- 真机路径：真实 `jcc.exe -p` 在隔离数据目录验证 `/install nodejs`、`/ultraplan 测试`、`/ultraplan 测试 --execute`、`/mcp reconnect|enable|disable|remove missing`、`/tasks detail|complete missing`、`/doctor params 0`、`/doctor params abstractions 0`，并在走查阶段验证其余公开命令未出现新的静默忽略或原始异常泄漏。
- 门禁：`Verify-TaskNumbering.py`、`Verify-SlashCommandPolicies.py`、`git diff --check` 通过。

## 5. 残余

1. `/btw` 在模型流式异常时仍会透出上游异常带内部类型前缀 `[Hub.StreamingChatCompletion]`；属于通用异常展示清理，后续可统一在命令错误边界收口。
2. `/plan 测试` 这类漏写 `on` 的输入目前报「未知操作: 测试」并附 `/plan on <目标描述>` 引导；是否自动推断为进入计划模式需单独评估向后兼容风险。

<!-- 🤖 Auto Decision: /install 采用真实 context.Confirm 且非交互直接拒绝，不新增 --yes 参数以避免扩大命令契约；验证为真实命令与单测。 -->
<!-- 🤖 Auto Decision: PlanService.ExecutePlanWithResultAsync 失败改为返回带 Error 的结果，ExecutePlanAsync 对字符串调用方补抛带详情 WorkflowException；替代方案为继续抛通用异常，但会导致 Ultraplan/MCP 失去真实错误；验证为真机与 MoC/Tool 测试。 -->
<!-- 🤖 Auto Decision: CompactCommand 摘要失败时中止压缩而非用占位文案覆盖历史；替代方案为继续压缩但会丢失上下文；验证为更新后的 CompactCommandTest。 -->