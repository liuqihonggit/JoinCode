# TASK211 — 公平轮盘辩论发言机制实现清单

> 状态：completed（功能与真机验收全部完成；PR 按用户 2026-12-12 决定暂缓，代码留本地 w4 分支）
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
- [x] T3.1 `TeamToolName` 增 4 工具 + 安全类
- [x] T3.2 `TeamToolHandlers` 四工具实现 + 诊断
- [x] T3.3 RoundTurn 文本投影（上下文+水位+选项）；提示词 section 复用工具描述（本期不改独立 section）
- [x] T3.4 编译 → 真机 mcp_call 验一轮闭环（发言/沉默/让贤/公平轮转）→ commit
- [x] T3.5 修复真机发现的持久化 bug：模式/轮盘状态须存 `TeamStateData` 而非 `ChatRoomStateData`

### P4 开关与验收
- [x] T4.1 `JccEnvVar` + `JccFeatureFlag` + `JccFeatureFlags` + XML 注释
- [x] T4.2 启动诊断输出开关状态
- [x] T4.3 真机验开关回滚（off → 自由聊天）
- [x] T4.4 回填四列验收表「已实现/已验收」两列
- [x] T4.5 全仓编译（239 项目 / 36.52s / EXITCODE=0）+ 完整真机验收报告（9 路径全过）；PR 暂缓（用户决定，代码留本地 w4 分支）

## 四列验收表

| 功能点 | 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|--------|----------|--------|--------|----------------|
| F1 公平轮转（每人每轮一次，沉默计入） | RoundRobinScheduler | P1 单测 | ✅ | ✅ 单测 10/10 + 真机 alice→bob→carol→第2轮alice |
| F2 水位线（累积达标 → NeedsSpeak） | RoundRobinState.Waterline | P1 单测 | ✅ | ✅ 真机沉默后水位 0→1、发言后 1→0 |
| F3 三选项（发言/沉默/让贤） | SpeechChoice + RoundTurn | P3 工具 | ✅ | ✅ 真机 RoundTurn 呈现三选项 |
| F4 主持人切模式（自由/轮盘） | SpeakingMode + 权限校验 | P2/P3 | ✅ | ✅ 真机 set/get 模式 round_robin 成功 |
| F5 乱序发言（沉默不广播但轮盘前进） | SubmitSpeechAsync | P2/P3 | ✅ | ✅ 真机 alice 沉默→下一轮 bob（不重复点） |
| F6 开关回滚（off 回自由聊天） | JccFeatureFlag + 诊断 | P4 | ✅ | ✅ 真机 off 切轮盘被拒 / on 成功 / waterline=5 生效 / 启动诊断输出 |
| F7 持久化重启不丢模式状态 | TeamStateData 双向 | P2/P3 | ✅ | ✅ 真机跨进程读回 round_robin（修复后） |

## 真机验收命令记录（施工逐条回填真实输出）

> 格式：`命令` → `真实输出摘要` → 覆盖路径（成功/失败/边界）

以下均为真实执行输出摘要（exe: `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`，团队 `team_0048_20261211170557`）：

| 命令 | 真实输出摘要 | 覆盖路径 |
|------|--------------|----------|
| `mcp_call team_set_speaking_mode {"team_id":..,"mode":"round_robin","moderator_id":"alice"} --json` | `ok:true`「发言模式已切换为 轮盘辩论 (round_robin)」 | 成功-主持人切换 |
| `mcp_call team_get_speaking_mode {"team_id":..} --json`（独立进程） | 「发言模式: 轮盘辩论 (round_robin)」 | 成功-持久化跨进程 |
| `mcp_call team_advance_round` ×4 | alice→bob→carol(本轮遍历完成)→第2轮 alice | 成功-公平轮转 |
| `mcp_call team_speech_choice {choice:"silent"}` + advance | 「已沉默」；下次点 bob，水位 1/3 | 成功-沉默乱序+水位累加 |
| `mcp_call team_speech_choice {choice:"yield"}` + advance | 「已让贤」；立即推进到 carol（非自己） | 成功-让贤 |
| `mcp_call team_speech_choice {choice:"speak",content:"轮盘第一轮的真机发言"}` | 「已发言并广播」；水位 0/3；消息历史读到该内容 | 成功-发言广播+水位清零 |
| `mcp_call team_advance_round`（free_chat 团队） | `execution_failed`「当前为自由聊天模式，无需推进轮盘」 | 失败-模式守卫 |
| `JCC_DEBUGLOG=1 ... team_get_speaking_mode`（默认 off） | stderr 输出 `[CHAT-ROUND] roundRobin=False waterline=3` | 成功-启动诊断 |
| `team_set_speaking_mode {mode:"round_robin"}`（开关 off） | 业务错误「轮盘辩论模式未启用：请设置环境变量 JCC_TEAM_ROUND_ROBIN=1」 | 失败-开关守卫 |
| `JCC_TEAM_ROUND_ROBIN=1 JCC_TEAM_WATERLINE=5 ... team_set_speaking_mode` | `ok:true`「发言模式已切换为 轮盘辩论」 | 成功-开关启用 |
| `JCC_TEAM_ROUND_ROBIN=1 JCC_TEAM_WATERLINE=5 ... team_advance_round` | 「水位线: 0/5」（阈值由环境变量生效） | 成功-水位可配 |
| `team_set_speaking_mode {mode:"free_chat"}`（开关 off） | `ok:true`「发言模式已切换为 自由聊天」 | 成功-回滚路径不被守卫阻挡 |

修复记录：首轮验收发现 set 成功但独立进程读回 `free_chat`。根因——`TeamManager.SaveStateAsync` 序列化 `TeamStateData`，而初版只改了 `ChatRoomStateData`。修复后 `TeamStateData` 增 `SpeakingModes`/`RoundRobins` 映射并双向转换，真机复验通过（见上表第2行）。

<!-- 🤖 Auto Decision: P1 公平轮转做成零 IO 纯静态调度器（RoundRobinScheduler），而非塞进 TeamActor；原因: 公平不变量需确定性单测钉死，起 Actor 管道违背 ADR 0186/0194；替代方案: TeamActor 内联轮转（测试需起管道，已否决）；验证: dotnet test --filter RoundRobinSchedulerTests 10/10 通过 235ms，Abstractions.Models.csproj 0 警告 0 错误。 -->
<!-- 🤖 Auto Decision: P2 发言模式/轮盘状态挂进 ChatRoomState 并随房间持久化，写操作走 TeamActor 串行；原因: 复用现有去重/持久化/串行化，避免 cursor 并发错乱；替代方案: 独立内存字典（重启丢失、与房间状态割裂，已否决）；验证: 全仓 239 项目编译通过；真机 jcc.exe mcp_call team_list '{}' --json 返回 ok:true 且 47 个旧团队正常读出（新增字段默认值向后兼容）。 -->
<!-- 🤖 Auto Decision: P3 真机发现模式切换跨进程丢失，根因是持久化载体误判为 ChatRoomStateData，实为 TeamStateData；原因: SaveStateAsync 序列化 TeamStateData；替代方案: 双写两份 DTO（状态源分裂，已否决）；验证: TeamStateData 增 SpeakingModes/RoundRobins 双向转换后，真机独立进程读回 round_robin 成功，四工具闭环全通过。 -->
<!-- 🤖 Auto Decision: P4 开关守卫下沉到 TeamManager 领域层而非工具层；原因: 工具层只能挡 AI 入口，直接调 ITeamManager.SetSpeakingModeAsync 会绕过，领域层守卫覆盖所有调用路径；替代方案: 工具层守卫（已否决，有绕过口）；验证: 真机开关 off 切轮盘被拒/on 成功/切回 free_chat 放行，启动诊断 [CHAT-ROUND] roundRobin=False waterline=3，waterline=5 生效。 -->
