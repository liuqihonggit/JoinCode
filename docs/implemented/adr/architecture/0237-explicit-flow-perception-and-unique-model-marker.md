# ADR 0237-显式流程感知、会话环境锚点与模型唯一标记

> 根因：零散布尔位和隐式顺序导致“漏接线”无法观测；显式状态机 + 首步投影让模型和人都能看到当前阶段与未完成动作。- 仅靠进程内缓存无法识别同一会话换电脑继续；把锚点写进会话 meta 才能跨进程/跨机器比较。- 只在 transcript 里写标题会让已落盘 meta 过期；标题与元数据必须同一写入路径同步。- 模糊匹配和裸 ID 索引会让任意字符串命中模型或被同名模型覆盖，无法保证“唯一标记”。
> 触发条件：涉及「显式流程感知、会话环境锚点与模型唯一标记」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：已采纳（2026-12-21）
- 关联：[DSG075](../../../proposed/design/DSG075-显式流程感知与状态机设计.md) / [ADR 0238](0238-llm-filled-intent-perception-vs-machine-perception.md) / [ADR 0217](0217-react-loop-perception-state.md) / [ADR 0041](../state_machine_serialization/0041-fsm-source-generator.md)

## 决策

1. **流程必须显式状态化并可被 AI 感知**：人类意图、操作系统、项目、Git、会话环境切换全部用 `[FsmStateMachine]` 声明状态与转换；`SituationPerceptionSource` 在每个查询首步输出 `<flow_state>` 事实卡，跨电脑切换用 `MustDeliver`。人类意图流程强制 `前置条件(Ready) → 行为(Acting) → 清理(CleaningUp) → 审核(Reviewing) → 终态`，禁止跳过清理或审核；LLM 语义填写与机器感知的边界见 ADR 0238。
2. **跨电脑判定以会话持久化环境锚点为准**：`SessionInfo.meta.json` 保存 `EnvironmentHost`、`EnvironmentWorkingDirectory`、`EnvironmentSignature`。查询开始对比上一锚点，变化时使工具探测缓存失效并必达提醒；新锚点仅在变化时回写并保留其他字段。
3. **会话重命名必须同步已写入配置**：`SessionInfo.CustomTitle` 作为 `meta.json` 的标题缓存，由 `SaveCustomTitleAsync` 同步维护；`SaveSessionInfoAsync` 不得用空标题覆盖已有标题。
4. **模型只有一个唯一标记**：唯一标记是 `provider/modelId`（`ModelMarker`）。`CanonicalId` 归一为 `Id`，取消模糊包含匹配；重复标记、非法 ID 在配置装载时拒绝；裸 model id 仅在全局唯一时可查询，跨供应商同名模型必须用完整标记。

## 原因

- 零散布尔位和隐式顺序导致“漏接线”无法观测；显式状态机 + 首步投影让模型和人都能看到当前阶段与未完成动作。
- 仅靠进程内缓存无法识别同一会话换电脑继续；把锚点写进会话 meta 才能跨进程/跨机器比较。
- 只在 transcript 里写标题会让已落盘 meta 过期；标题与元数据必须同一写入路径同步。
- 模糊匹配和裸 ID 索引会让任意字符串命中模型或被同名模型覆盖，无法保证“唯一标记”。

## 替代方案

- 仅写设计文档不实现状态机：无法被 AI 感知，已否决。
- 用独立 registry 文件代替 `meta.json`：引入第二真相源且重命名仍需同步 meta，已否决。
- 用整数枚举固定模型清单：模型来自配置/Hub 动态发现，枚举不现实；采用可校验的字符串标记，已否决。

## 影响

- 新增功能开关 `SituationPerception`（默认开启，`JCC_SITUATION_PERCEPTION=false` 可关闭）。
- `SessionInfo` 增加向后兼容可选字段，旧 meta 读取为空字符串，不破坏存量会话。
- 依赖模糊模型名匹配的调用方必须改为精确 ID 或 `provider/modelId` 标记（当前仓内仅测试与成本显示使用 `GetCanonicalName`，已同步更新测试）。
