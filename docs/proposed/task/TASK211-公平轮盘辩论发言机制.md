# TASK211 — 公平轮盘辩论发言机制实现清单

> 状态：in_progress
> 日期：2026-12-11
> 方案：[DSG059](../design/DSG059-公平轮盘辩论发言机制.md) · 决策：[ADR 0203](../adr/architecture/0203-fair-round-robin-speaking-scheduling.md)
> 节奏：**每个功能点 → 编译 → 真机功能验收 → git commit**，任何时刻中断都能从最近 commit 恢复。

## 任务清单（完成即打勾）

### P1 纯逻辑层（L0，确定性单测）
- [x] T1.1 落文档：DSG059 设计 + ADR 0203 决策 + TASK211 清单
- [x] T1.2 `SpeakingMode` 枚举（FreeChat/RoundRobin）
- [x] T1.3 `RoundRobinState` record（cursor/round/spoken/waterline）
- [x] T1.4 `SpeechChoice` + `SpeechOption` + `RoundTurn` + `AdvanceResult` DTO
- [x] T1.5 `RoundRobinScheduler` 纯函数：Advance（公平轮转 + 水位 + 选项）
- [x] T1.6 关键点单测：公平不变量 / 沉默计入 / 水位达标 / 让贤 / 成员增减
- [x] T1.7 编译单测项目通过（10/10，235ms）→ commit

### P2 状态接入（消费点）
- [x] T2.1 `ChatRoomState` 增 `SpeakingMode` + `RoundRobin`
- [x] T2.2 `ChatRoomStateData` 双向转换（List ↔ ImmutableHashSet）
- [x] T2.3 `TeamPersistenceJsonContext` 补 `[JsonSerializable]`
- [x] T2.4 `ITeamManager` 增 4 方法（唯一实现者）
- [x] T2.5 `TeamManager` + `TeamActor` 命令实现（复用串行管道）
- [x] T2.6 全仓编译（239 项目通过）→ 真机 mcp_call team_list 探活无回归 → commit（模式切换闭环在 P3 工具层验）

### P3 工具层
- [ ] T3.1 `TeamToolName` 增 4 工具 + 安全类
- [ ] T3.2 `TeamToolHandlers` 四工具实现 + 诊断
- [ ] T3.3 提示词 section / 本地化 key
- [ ] T3.4 编译 → 真机 mcp_call 验一轮闭环（发言/沉默/让贤）→ commit

### P4 开关与验收
- [ ] T4.1 `JccEnvVar` + `JccFeatureFlag` + `JccFeatureFlags` + XML 注释
- [ ] T4.2 启动诊断输出开关状态
- [ ] T4.3 真机验开关回滚（off → 自由聊天）
- [ ] T4.4 回填四列验收表「已实现/已验收」两列
- [ ] T4.5 全仓编译 + 完整真机验收报告 → PR（验收未过不 PR）

## 四列验收表

| 功能点 | 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|--------|----------|--------|--------|----------------|
| F1 公平轮转（每人每轮一次，沉默计入） | RoundRobinScheduler | P1 单测 | ☐ | ☐ |
| F2 水位线（累积达标 → NeedsSpeak） | RoundRobinState.Waterline | P1 单测 | ☐ | ☐ |
| F3 三选项（发言/沉默/让贤） | SpeechChoice + RoundTurn | P3 工具 | ☐ | ☐ |
| F4 主持人切模式（自由/轮盘） | SpeakingMode + 权限校验 | P2/P3 | ☐ | ☐ |
| F5 乱序发言（沉默不广播但轮盘前进） | SubmitSpeechAsync | P2/P3 | ☐ | ☐ |
| F6 开关回滚（off 回自由聊天） | JccFeatureFlag + 诊断 | P4 | ☐ | ☐ |
| F7 持久化重启不丢模式状态 | ChatRoomStateData 双向 | P2 | ☐ | ☐ |

## 真机验收命令记录（施工逐条回填真实输出）

> 格式：`命令` → `真实输出摘要` → 覆盖路径（成功/失败/边界）

施工后回填。

<!-- 🤖 Auto Decision: P1 公平轮转做成零 IO 纯静态调度器（RoundRobinScheduler），而非塞进 TeamActor；原因: 公平不变量需确定性单测钉死，起 Actor 管道违背 ADR 0186/0194；替代方案: TeamActor 内联轮转（测试需起管道，已否决）；验证: dotnet test --filter RoundRobinSchedulerTests 10/10 通过 235ms，Abstractions.Models.csproj 0 警告 0 错误。 -->
<!-- 🤖 Auto Decision: P2 发言模式/轮盘状态挂进 ChatRoomState 并随房间持久化，写操作走 TeamActor 串行；原因: 复用现有去重/持久化/串行化，避免 cursor 并发错乱；替代方案: 独立内存字典（重启丢失、与房间状态割裂，已否决）；验证: 全仓 239 项目编译通过；真机 jcc.exe mcp_call team_list '{}' --json 返回 ok:true 且 47 个旧团队正常读出（新增字段默认值向后兼容）。 -->
