# TASK212 — 多模型会议系统配置驱动架构实现清单

> 状态：done（P0 方案 / P1 成员模型字段 / P2 双层账本 / P3 掉线提示 / P4 配置驱动 / P5 真实调用链路 全部落地并真机验收；A7 YAML 零件登记实测后判定不做，理由见 P4.2）
> 日期：2026-12-12
> 方案：[DSG061](../design/DSG061-多模型会议系统配置驱动架构.md) · 决策：[ADR 0204](../adr/architecture/0204-meeting-orchestration-separation.md)
> 节奏：**每个零件 → 纯逻辑单测 → 编译 → 真机验收 → commit**；PR 按用户决定暂缓，代码留本地 w4 分支。

## 任务清单（完成即打勾）

### P0 方案文档（本轮已完成）
- [x] P0.1 调研模型接入点/额度/零件化现状（源码坐实）
- [x] P0.2 落 DSG061 设计（两层边界 + 三层组装 + JSON 样例 + 双层额度 + 零件清单）
- [x] P0.3 落 ADR 0204 架构决策（两层分离 + 零件化 + 成员级连接画像）
- [x] P0.4 落 TASK212 清单与四列验收表

### P1 成员模型字段与连接画像
- [x] P1.1 `TeamMemberInfo` 增 `ModelRef{Provider,ModelId,Endpoint,ApiKeyEnv,QuotaUsd}` + JsonContext 显式注册 `ModelRef`（record 属性随 `List<TeamMemberInfo>` 自动可达）
- [x] P1.2 `connection-profile` 零件：`ConnectionProfile.Project` 纯函数（endpoint URL 校验 / key 经注入 resolver 解析，零 IO）
- [x] P1.3 关键点单测 8/8（任意端口 URL / 密钥只取环境变量值不落名字 / 未设置环境变量按空串 / 非法 endpoint / 缺 provider / 缺 api_key_env / 空 ModelRef / 每成员不同模型端点）
- [x] P1.4 全仓 239 项目编译通过 → 重编 CLI → 真机 team_list 49 个旧团队正常读出（无 ModelRef 向后兼容）→ commit
- 说明：端点投影真机链路（连接画像 → IQueryServiceFactory.Create → 实际发请求）在 P4 装配层接入后验收；P1 真机聚焦数据契约兼容性与纯函数单测。

### P2 双层额度账本
- [x] P2.1 `BudgetLedger` 零件：双层记账纯逻辑（EstimateCost / Check 双层准入 / Reserve 预占 / Settle 按实际 token 冲正 / Cancel 回滚）
- [x] P2.2 `MeetingBudget` 不可变状态 + `MeetingBudgetData` DTO 双向转换 + 挂 `ChatRoomState.Budget` + `TeamStateData.MeetingBudgets` 持久化载体 + JsonContext 注册
- [x] P2.3 关键点单测 10/10（默认 200 / 双层顺序 / 超限分层 / 无成员额度只用会议池 / 预占挤占 / 冲正按实际 / 成员隔离 / Cancel / DTO 往返 / 成本公式）
- [x] P2.4 全仓 239 项目编译通过 → 重编 CLI → 真机 49 房间账本落盘含默认 200 + 独立进程读回无回归 → commit
- 说明：账本是纯逻辑零件，真实 token 扣减链路（连接画像 → 查询服务 → usage → Settle）在 P4 装配层接工具入口后验收；P2 真机覆盖 save/load 往返与旧数据兼容。

### P3 掉线判定与开会提示
- [x] P3.1 `PresencePolicy.Decide` 零件：额度不足→QuotaExhausted / 连续错误达阈值→TooManyErrors / 否则在线；`MemberOfflineRecord` 落账本
- [x] P3.2 轮盘跳过 offline：`UpdateBudgetInternalAsync` 掉线时同步置 `IsActive=false`，复用 `GetOrderedActiveMembers` 既有过滤（不改调度器）
- [x] P3.3 `MeetingBrief.Build` 零件：总池余额 + 成员额度/在线状态提示；`team_get_budget` 工具消费
- [x] P3.4 三工具落地（team_get_budget / team_budget_check / team_mark_offline）+ ITeamManager 两方法 + UpdateBudgetCmd + JsonContext 注册
- [x] P3.5 单测 6/6 + 全仓 239 项目编译 + 真机验预算简报/准入通过拒绝/掉线跳过/独立进程持久化 → commit

### P4 装配与傻瓜化配置
- [x] P4.1 `MeetingConfig` DTO + `MeetingConfigValidator`（零 IO 纯静态）+ `MeetingConfigLoader`（IO 经注入的 `IFileSystem`，禁止 `File.*`）+ 源生成 JsonContext；单测 12/12
- [x] P4.2 ~~YAML profile 追加 `meeting-runtime` consumer~~ → **改为「实测后决定不做」**：实测证明**不会启动失败**（`JCC_PROFILE_DIR` 指向含该 consumer 的 profile，`team_list` 正常返回），真实后果是 `--dump-nodes --verify` 报 `declaredWithoutFactory`（5 条死声明、`isConsistent:false`）。不做理由：5 个零件是零 IO 纯静态函数、各自只有一种实现，声明成可替换节点是假选择，且要在没有第二种实现前先抽象 5 个接口（违背 ADR 0194「零件只覆盖真有替换价值处」）。**原标注「写进 profile 会启动失败」是推测，已证伪。**
- [x] P4.3 `JCC_MEETING_CONFIG` 环境变量（`JccEnvVar.MeetingConfig` + `SubCommandInfo`）+ 加载诊断 `[MEETING-CONFIG]`；未设置时明确报错而非静默走默认
- [x] P4.4 编译（测试项目链路 0 警告 0 错误、CLI 0 警告 0 错误）→ 真机验收 5 条路径全过 → commit

### P5 真实调用链路（A2/A3 闭合 —— 原「最要紧的缺口」）
- [x] P5.1 `MeetingTurnPrompt` 零件：上下文+水位+预算+三选项 → 提示词（纯函数，超长发言截断）
- [x] P5.2 `SpeechReplyParser` 零件：`SPEAK:/PASS/YIELD:` → `SpeechChoice`+正文；不守格式降级整段发言；空内容降级沉默
- [x] P5.3 `MeetingTurnRunner`（编排层）：点名→连接画像→双层准入→预占→真实请求→按实际 token 冲正→发言落库；异常回滚预占并累计连续错误
- [x] P5.4 `MemberErrors` 连续错误计数进账本 + DTO + JsonContext（跨进程生效）
- [x] P5.5 `IQueryServiceFactory` 注册进容器（`AddKernelWithPlugins` / `AddLlmServices` 两处，CLI 走前者）
- [x] P5.6 `team_run_turn` 工具（`SecurityClass` AutoAllowed=false，会真实花钱须确认）+ 工具名常量
- [x] P5.7 单测 22/22（解析 13 + 用量/账本 9）
- [x] P5.8 真机 6 类路径：发言计费 / 沉默 / 让贤 / 不守格式降级 / 端点不通连续 3 次掉线 / 成员额度不足立即掉线

> P4 范围收缩的诚实说明（已闭合）：`provider` 是否命中已启用节点这一项**已接入**——`TeamToolHandlers` 注入 `LlmProviderDeclaration`，投影为 `isProtocolEnabled` 委托，同时喂给 `MeetingConfigLoader`（配置期）与 `MeetingTurnRunner`（运行期）；未注入时不做该项校验并如实标注。

### P6 用户视角真机走查（dogfood）与可用性修复

自己按用户路径从零走一遍：写 `meeting.json` → `meeting_apply` → 连跑 3 回合 → 看记录/账单 → 配额耗尽 → 想恢复。**走查本身暴露了 5 个真问题**，全部修复并复验：

- [x] P6.1 用户手册 [manual-chat-room.md](../../manual-chat-room.md)（README / docs/README / manual 三处入口）
- [x] P6.2 顺序缺陷：配置写 `alice→bob→carol`，实际点名 `alice→carol→bob`。根因是 `CreateTeamAsync` 在无序集合上逐成员 `GetUtcNow()`，微秒抖动打乱 `JoinedAt`（轮盘稳定序的键）。修复：先固定顺序快照，再按 `+1 tick` 单调赋值。
- [x] P6.3 金额显示缺陷：一次发言 0.0023 USD，账单/成员花费全显示 `0.00`；`quota_usd: 0.001` 显示成 `0.00`（看起来像配额为 0）。修复：`MeetingBudget.FormatUsd`（<0.01 保 4 位，其余 2 位），账单/简报/装配回执统一用它。
- [x] P6.4 恢复路径缺失：额度耗尽的提示写着「请在 meeting.json 提高 quota_usd」——但会议已装配，改文件不会生效，用户被指到死路。修复：文案改为指向运行时命令，并新增三个工具：
  - `team_rejoin_member`（解冻复会；可 `add_quota_usd` 同时充值）
  - `team_top_up`（总池 / 成员额度充值；不动在线状态）
  - `team_set_member_model`（换模型 / 修端点 / 改密钥变量名 / 改额度上限，不重建团队）
- [x] P6.5 同名装配死路：同名会议第二次 `meeting_apply` 只报「名称已存在」。改为给出四选一处置（改额度用 top_up、改模型用 set_member_model、换配置改 `meeting_name`、清空重来先 `team_delete`），**不静默复用**（会改历史）、**不静默重建**（会丢历史）。
- [x] P6.6 复会语义定稿并写进 DSG061 §6.7：冻结不踢出、不自动重试、钱/座位/模型三动作正交、水位线不当已读游标、复会不插队。
- [x] P6.7 单测 +3（顺序保序、小额金额格式、复会清离线+清错误）；相关集 56/56 通过。

### P7 TUI 入口（`/room`）— 修正「只有 AI 能用」的定位错误

P6 的验收方式全错在定位上：全程用 `jcc mcp_call meeting_apply …` 这类**给 AI 用的工具调用**在验证，而真实用户是打开 TUI 敲 `/` 命令。用户一句「你这个是面向 AI 的启动参数测试方式」直接点破——功能当时对人是不可达的（`/room` 根本不存在，`slash-commands.md` 里没有聊天室任何入口）。

- [x] P7.1 新增 `/room` 斜杠命令（`ChatCommandName.Room`，别名 `chatroom`/`cr`，`Category=Agent`），12 个子命令：`init` / `new` / `ls` / `in` / `out` / `say` / `log` / `who` / `topup` / `rejoin` / `model` / `help`
- [x] P7.2 会话状态：`~/.jcc/teams/current-room` 记住「当前房间」，进过一次之后 `/room` 就是「推进一回合」，不用每次重复团队 ID；房间被删时自动清指针
- [x] P7.3 **装配逻辑下沉**：`TeamToolHandlers.meeting_apply` 里那套建团队/挂模型/设模式/设预算抽成 `MeetingAssembler`（`Core.Agents.Meeting`），工具层与命令层共用一份；`MeetingControl`（充值/复会/换模型）同理。不让命令层再抄一遍
- [x] P7.4 `/room init` 生成 `.jcc/meeting.json` 模板（已存在则拒绝覆盖，避免冲掉用户配置）
- [x] P7.5 文案转向用户：额度不足的处置从 `team_rejoin_member(add_quota_usd)` 改为 `/room rejoin <成员> 2`
- [x] P7.6 金额格式二次修正：`5 - 0.0023 = 4.9977` 在两位小数下显示 `5.00`（像没花钱）。改为「最多 4 位、至少 2 位、去尾零」
- [x] P7.7 真机 TUI 验收（不是 `mcp_call`）：终端开 `jcc` → `/room` → bob 沉默计费 0.0024 → `/room who` 显示两人额度与花费 → `/room model alice deepseek-chat --quota 2` 参数解析正确
- [x] P7.8 单测 +14（命令层 6：help 无服务可达 / 模板幂等 / 未知子命令 / 参数不足用法 / 无房间引导；装配器 8：开关预检不建团队 / 同名冲突不重建 / 缺成员 / 模式别名）
- [x] P7.9 手册重写为 TUI 优先（[manual-chat-room.md](../../manual-chat-room.md)），MCP 工具降为附录对照表

## 四列验收表

| 功能点 | 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|--------|----------|--------|--------|----------------|
| A1 成员模型字段 + 每成员不同模型 | `ModelRef` DTO | connection-profile | ✅ | ✅ 单测 8/8 + 真机两成员各自模型名进请求体 |
| A2 成员级 endpoint（反向代理/不同端口） | `ProviderConfig.Endpoint` 复用 | IQueryServiceFactory.Create | ✅ | ✅ 真机 alice→`:8001`、bob→`:8002`，mock 侧逐条落盘（含 model 名） |
| A3 双层额度账本（默认 200 USD）+ 真实 token 结算 | `BudgetLedger` 纯逻辑 + `MeetingBudgetData` | `team_run_turn` 前后 | ✅ | ✅ 真机按 165/15 真实 token 结算 0.0021 USD，预占释放，跨进程读回 |
| A4 额度不足冻结（不踢出） | `PresencePolicy` + `MemberErrors` + `Offline` 记录 | team_mark_offline / 回合执行器 → IsActive=false → 轮盘跳过 | ✅ | ✅ 真机：成员额度不足立即冻结；连续 3 次失败冻结；冻结后 `no_speaker`；房间历史与成员身份保留 |
| A5 开会提示预算/成员状态 | `MeetingBrief.Build` | team_get_budget + 提示词预算段 | ✅ | ✅ 真机简报 + 真机 prompt 含预算行 |
| A6 傻瓜化 JSON 配置 | `MeetingConfig` + `MeetingConfigValidator` + `MeetingConfigLoader` | meeting_apply 工具 | ✅ | ✅ 单测 12/12 + 真机一键装配 + provider 已启用校验已接 |
| A7 YML 零件组装可替换 | YAML profile + PartKind | NodeProfileLoader | ☐ 不做 | ☐ 实测不启动失败但 `isConsistent:false`；决定不造假选择（见 P4.2） |
| A8 公平轮盘（复用） | RoundRobinScheduler | meeting-runtime | ✅ | ✅ DSG060 真机 9 路径 |
| A9 真实回合（点名→成员模型→结算→发言） | `MeetingTurnRunner` + Prompt + Parser | team_run_turn | ✅ | ✅ 真机 6 类路径全过 |
| A10 运行时恢复（充值 / 复会 / 换模型） | `BudgetLedger.MarkOnline` + `SetMemberModelAsync` | team_top_up / team_rejoin_member / team_set_member_model | ✅ | ✅ 真机：0.001→1.00 充值复会、离线原因与错过条数、改模型后 mock 收到 `qwen-max-2026` |
| A11 用户手册 | `docs/manual-chat-room.md` | README / docs/README / manual 三处入口 | ✅ | ✅ 按手册从零走通全流程（dogfood） |

## 真机验收命令记录（施工逐条回填真实输出）

> 格式：`命令` → `真实输出摘要` → 覆盖路径（成功/失败/边界）

| `dotnet test ... --filter ConnectionProfileTests` | 通过 8/8，64ms | 成功-端口URL/密钥环境变量/每成员不同模型；失败-非法endpoint/缺provider/缺key_env/空ref |
| `mcp_call team_list '{}' --json`（新 exe） | `ok:true` 共 49 个旧团队全部列出 | 边界-旧数据无 ModelRef 字段向后兼容 |
| `mcp_call team_get_speaking_mode`（team_0048，新 exe） | `ok:true` 模式读回正常 | 边界-轮盘状态含新 DTO 序列化不崩 |
| `mcp_call team_list '{}' --json`（P2 新 exe） | `ok:true` 49 个旧团队全部列出 | 边界-旧数据无 MeetingBudgets 字段向后兼容 |
| `mcp_call team_set_speaking_mode`（team_0049）→ 读 state.json | `meetingBudgets 房间数: 49`；`team_0049 账本: {"totalUsd": 200, "spentUsd": 0, "reserved": {}, "memberSpent": {}}` | 成功-账本随 save 落盘且默认 200 USD |
| `mcp_call team_get_speaking_mode`（team_0049，独立进程） | `ok:true` `发言模式: 轮盘辩论 (round_robin)` | 成功-LoadStateAsync 解析含 MeetingBudgets 的 state.json 无回归 |
| `mcp_call team_get_budget`（team_0050） | `总池 200.00 USD，剩余 200.00 USD` + 3 成员在线 | 成功-开会提示默认预算与成员状态 |
| `mcp_call team_budget_check`（alice, 0.05 / bob, 300） | `准入通过·alice` / `准入拒绝·bob 层级 Meeting` | 成功-小额准入；失败-超额拒绝 |
| `mcp_call team_mark_offline`（bob, quota_exhausted）→ advance ×4 | `成员 bob 已掉线`；4 轮依次为 carol/alice/carol/alice（无 bob） | 成功-掉线后轮盘跳过 |
| `mcp_call team_get_budget`（独立进程） | `· bob：离线（额度耗尽）` | 成功-掉线状态跨进程持久化 |
| `mcp_call meeting_apply {config_path: meeting-bad.json}` | 6 条字段错误一次列出：`speaking_mode` 非法 / `waterline 0` / `budget_usd 0` / `model 空` / `endpoint` 缺 scheme / `api_key_env` 疑似明文（打码 `sk***4a`） | 失败-配置违规 fail-closed 且四要素齐全 |
| `JCC_TEAM_ROUND_ROBIN=1 mcp_call meeting_apply {config_path: meeting-ok.json}` | `团队: team_0051_…` `模式: 轮盘辩论 (round_robin) · 主持人: alice` `总池: 150.00 USD` + 成员逐行列出 | 成功-一份 JSON 装配会议（成员端点 `:8001`/`:8002` 各自保留） |
| 核对 `state.json`（meeting 团队） | `mode=1`（RoundRobin）；`budget={"totalUsd":150,…}`；memberDetails 两条各带 `model{provider,modelId,endpoint,apiKeyEnv,quotaUsd}`，无明文密钥 | 成功-装配结果跨进程落盘 |
| `mcp_call team_get_budget`（team_0051，独立进程） | `总池 150.00 USD，剩余 150.00 USD`；`alice：在线，成员额度 50.00 USD`；`bob：成员额度 未单设（用总池）` | 成功-预算与成员额度读回一致 |
| `JCC_TEAM_WATERLINE=4 mcp_call team_advance_round` ×2（team_0051） | `被点名者: alice` `水位线: 0/4` → `被点名者: bob` | 成功-装配后的会议可直接轮盘发言 |
| `mcp_call meeting_apply {config_path: meeting-noflag.json}`（开关 off） | `轮盘辩论模式未启用：请设置 JCC_TEAM_ROUND_ROBIN=1…`；state.json 中 `p4-noflag-1212` 计数 0 | 边界-开关预检在建团队之前，不留孤儿团队 |
| `JCC_MEETING_CONFIG=… mcp_call meeting_apply '{}'` | `团队: team_0053_…` `模式: 轮盘辩论` | 成功-路径只给环境变量即可装配 |
| `mcp_call meeting_apply '{}'`（未设环境变量、未传路径） | `未设置 JCC_MEETING_CONFIG（环境变量名: JCC_MEETING_CONFIG）。处置: 设置…或改用路径参数` | 失败-缺配置明确报错，不静默走默认 |

### P5 真实链路真机验收（本地 mock OpenAI 端点，端口 8001/8002/8003/8004/8006）

> 验收环境：自建 `mock_llm.py` 按端口模拟不同模型，回包带 `usage`，请求逐条落盘（端口/模型/Authorization/prompt 字符数），用于坐实「每成员真的打到自己那个端点」。

| `meeting_apply`（alice→:8001 quota 2, bob→:8002） | `团队: team_0057_…` 总池 5.00 USD，两成员端点各自保留 | 成功-装配 |
| `team_run_turn`（bob） | `被点名者 bob / glm-5 @ :8002 / 沉默（命中 PASS）/ token 183-1 / 0.0019 USD` | 成功-真实请求+沉默+计费 |
| `team_run_turn`（alice） | `deepseek-chat @ :8001 / 发言（命中 SPEAK）/ token 165-15 / 0.0021 USD / 余额 4.9979` | 成功-真实请求+发言+计费 |
| mock 落盘 `/d/tmp/mock-llm-8001.log`、`8002.log` | `{"port":8001,"model":"deepseek-chat","prompt_chars":495}` / `{"port":8002,"model":"glm-5","prompt_chars":491}` | 成功-**每成员不同端点与模型真生效**（不是全局单例） |
| 读 `state.json` 账本 | `{"totalUsd":5,"spentUsd":0.0021,"reserved":{},"memberSpent":{"bob":0,"alice":0.0021},"offline":{},"memberErrors":{}}` | 成功-按真实 token 结算、预占已释放、错误已清零、跨进程读回 |
| YIELD 端点（:8003） | `选择 让贤 / 命中 YIELD / 转交理由已提取 / 0.0020 USD` | 成功-三选项之让贤 |
| 不守格式端点（:8004） | `选择 发言 / 未命中约定前缀，整段按发言处理（不丢内容）` | 边界-模型不守格式 |
| 端点不通（:8006）×3 | 第 1、2 次 `failed`（HttpRequestException 目标计算机积极拒绝）；第 3 次 `offline`：连续 3 次错误（阈值 3） | 失败→掉线-错误计数跨进程累计 |
| 成员额度 0.001 × 总池 3.00 | `offline`：本次需 0.0263 USD，剩余 0.0010 USD，附「提高 quota_usd 或设 null」处置 | 失败-成员层额度不足立即掉线 |
| 掉线后再 `team_run_turn` | `no_speaker`：没有可点名的在线成员 | 边界-轮盘正确跳过离线成员 |

### P5.9 已知边界（实测，未修，不掩盖）

| 两个进程同时对 team_0061 调 `team_run_turn`（端点延迟 4s） | A: spoke 0.0020 / B: spoke 0.0020，账本只显示已花 0.0020（实际 0.0040） | 边界-**跨进程并发会双双点名且丢记账**；CAS 占位仅同进程有效；根治需会议级跨进程租约 + 账本 RMW 收进 Actor，另开任务 |

### P6 dogfood 真机记录（按用户路径从零走）

| 场景 | 真实输出 | 判定 |
|------|----------|------|
| 不加开关直接 `meeting_apply` | `轮盘辩论模式未启用：请设置环境变量 JCC_TEAM_ROUND_ROBIN=1` | 失败-门禁清晰（但外层 `ok:true`，见下） |
| 装配 3 人（alice/bob/carol） | 回执新增 `轮转发言顺序: alice → bob → carol` | 装配回执自证顺序 |
| 连跑 3 回合（修复前） | `alice → carol → bob` | **缺陷**：声明顺序被时钟抖动打乱 |
| 连跑 3 回合（修复后） | `alice → bob → carol`，第 3 回合 `本轮已遍历完成` | 顺序=声明顺序 |
| 一次发言 0.0023 USD 后看简报（修复前） | `已花 0.00 USD` / `剩余 5.00 USD` | **缺陷**：小额全被四舍五入成 0 |
| 同上（修复后） | `已花 0.0023 USD` / `剩余 4.9978 USD` | 金额可读 |
| `quota_usd: 0.001` 装配（修复前） | `额度 0.00 USD` | **缺陷**：看起来像配额为 0 |
| 同上（修复后） | `额度 0.0010 USD` | 金额可读 |
| 额度耗尽（新文案） | `⚠ 成员已掉线: …本次需 0.0267 USD，剩余 0.0010 USD。处置: 用 team_rejoin_member（add_quota_usd 充值并复会）…` | 指向可执行命令 |
| `team_rejoin_member add_quota_usd=2` | `成员额度: 0.0010 → 2.00 USD` / `冻结原因 QuotaExhausted` / `离线期间新消息 0 条` | 解冻+充值一步完成 |
| 复会后连续两回合 | `bob → alice` | 复会不插队（游标不变） |
| `team_top_up` 总池 5 | `5.00 → 10.00 USD · 剩余 9.99` | 只加钱，不动座位 |
| `team_top_up` 成员 0.5 | `1.50 → 2.00 USD · 已花 0.0024` | 成员级充值 |
| `team_set_member_model` 改 carol 模型 | mock 端点日志出现 `"model": "qwen-max-2026"` | 改模型真实驱动请求 |
| 同名 `meeting_name` 再装配 | 四选一处置（top_up/set_member_model/改 meeting_name/先 team_delete） | 不静默复用、不静默重建 |

### P4.2 实测记录（纠正原结论）

| `JCC_PROFILE_DIR=<含 meeting-runtime 的外部 profile> jcc mcp_call team_list` | 正常返回 60 个团队，**未启动失败** | 证伪「写进 profile 会启动失败」 |
| `jcc --dump-nodes --json` | `verification.declaredWithoutFactory` 列出 5 条 `meeting-runtime:*`，`isConsistent:false` | 真实后果是一致性门禁红（死声明），非启动崩 |

### P1 编译/单测记录
- `dotnet build Abstractions.Models.csproj`：0 警告 0 错误
- `Build-AllDomains.ps1 -Changed -IncludeUntracked`：全仓 239 项目通过（契约面命中 TeamModels.cs 自动升级全仓）
- `dotnet build JoinCode.csproj`：0 警告 0 错误
- `dotnet test --filter ConnectionProfileTests`：8/8 通过 64ms

<!-- 🤖 Auto Decision: P1 连接画像做成零 IO 纯静态零件（ConnectionProfile.Project），密钥经注入的 apiKeyResolver 解析而非直读 Environment；原因: 纯函数可确定性单测钉死"密钥只取环境变量值不落名字"红线，直读环境会让单测依赖外部状态违背 ADR 0186；替代方案: 构造函数注入 IConfiguration（需起 DI 容器，高频环超预算，已否决）；验证: 8/8 单测含密钥不落明文断言，全仓 239 项目编译通过，真机 49 个旧团队无新字段正常读出。 -->
<!-- 🤖 Auto Decision: P2 账本采用「预占+冲正」两阶段（Reserve 锁估值 / Settle 按实际 token 记账），准入是硬门槛但已在飞的发言不追回超估值；原因: 会议预算是硬上限，纯事后结算会让"额度不足掉线"滞后失效，而强行截断已生成的回复不合理；替代方案: 仅事后结算允许透支（否决，破坏硬上限语义）/ 预占即扣死不冲正（否决，实际 token 常低于乐观估值会误扣）；验证: 10/10 单测含双层顺序/预占挤占/冲正按实际/成员隔离，真机 49 房间账本落盘 totalUsd=200 且独立进程读回无回归。 -->
<!-- 🤖 Auto Decision: P3 掉线不塞进 TeamManager 的 AdvanceRound 判额度（通讯层不感知额度，DSG061 分层红线），改为 PresencePolicy 纯零件产出判定、team_mark_offline 工具落到账本 Offline 记录 + IsActive=false，轮盘跳过复用 GetOrderedActiveMembers 既有 IsActive 过滤；原因: 保通讯层纯净且零改调度器；替代方案: TeamManager 内判额度直接跳过（否决，领域层耦合编排逻辑且难单测）；发现并修复: 源生成器只接受 string 工具参数，budget_check 的 decimal 参数改 string+TryParse；验证: 单测 6/6，真机标记 bob 掉线后连续 4 轮跳过 bob，独立进程简报读到离线原因。 -->
<!-- 🤖 Auto Decision: P4 配置读取改「注入 IFileSystem 的实例加载器 + 零 IO 纯校验器」两层，而不是静态类直读 File；原因: JCC9001 明令禁止直连 File.*（测试要 0 磁盘），且校验规则必须能在不起文件系统的前提下确定性单测；替代方案: 静态 Loader 内读文件（否决，编译期即被 JCC9001 拦下，且规则与 IO 混在一起）；开关预检前移到 CreateTeamAsync 之前（原因: 否则开关关闭时已建团队才发现切模式失败，留下半配置孤儿团队，真机验证 state.json 中 noflag 团队计数为 0）；范围收缩: YAML meeting-runtime consumer 未做（零件未登记为 NodeFactory 节点，写入 profile 会启动失败），provider 已启用校验未接（ProviderCatalog 为实例对象、工具层未持有），两项均如实标注为缺口；验证: 单测 12/12，真机 5 类路径（违规拒绝/一键装配/跨进程读回/开关边界/缺配置报错）全过。 -->
<!-- 🤖 Auto Decision: P5 真实发言链路做成「MeetingTurnRunner 编排器 + Prompt/Parser 两个纯函数零件」，执行器只调 ITeamManager 既有方法、不进 TeamManager；原因: ADR 0204 红线要求通讯层不感知额度与模型，若把真实请求塞进 AdvanceRoundInternal 会让通讯层同时背通信与计费两职责，且无法确定性单测；替代方案: 在 TeamManager.AdvanceRound 内直接发请求（否决，破坏分层且 Actor 邮箱会被网络等待阻塞）/ 让外部 agent 自己调 LLM 再把文本塞进 team_speech_choice（否决，那就没验到 ModelRef 驱动请求，A2/A3 永远悬空）；在途互斥改用 ConcurrentDictionary CAS 令牌而非 SemaphoreSlim（JCC4008 禁显式锁）；usage 从 metadata["Usage"] 读并兼容 prompt_tokens/input_tokens 两种命名（第一版读 ApiMessage.TokenUsage 导致真机记账 0.0000，属真机发现的缺陷已修）；不守格式降级为整段发言而非报错（真机 plain 模式验证，丢格式比丢内容轻）；验证: 单测 22/22，真机 6 类路径（发言计费 0.0021 USD / 沉默 / 让贤 / 不守格式 / 端点不通连续 3 次掉线 / 成员额度不足立即掉线），mock 端点落盘坐实两成员分别打到 8001/8002 且模型名各自正确。 -->
<!-- 🤖 Auto Decision: P4.2 原标注「YAML 写 meeting-runtime 会启动失败」经实测证伪，改判为「不做」而非「阻塞待办」；原因: 用 JCC_PROFILE_DIR 指向含该 consumer 的 profile 后 CLI 正常启动，真实后果只是 --dump-nodes --verify 报 declaredWithoutFactory（死声明、isConsistent=false）；把 5 个零 IO 纯静态零件声明成可替换节点，要在没有任何第二实现前先抽象 5 个接口，造出「换一行 YAML 换实现」的假选择，违背 ADR 0194「零件化只覆盖真有替换价值处」；替代方案: 造 5 个 ICapabilityNode 薄壳把 verification 刷绿（否决，为指标造死声明）/ 真接消费点让工具从 registry 取 meeting-runtime（否决，单一实现下只是把 new 换成查表，抽象成本换不来能力）；会议的可替换性由 meeting.json 承担且已真机验证；验证: team_list 在外部 profile 下正常返回 60 团队，--dump-nodes 输出 verification 明细。 -->
<!-- 🤖 Auto Decision: P6 额度耗尽定为「冻结不踢出」，恢复拆成三个正交动作（team_top_up 加钱 / team_rejoin_member 回座 / team_set_member_model 换模型），且不做自动重试；原因: 成员身份、历史、账本是长期资产，踢出等于为了「暂时没钱」销毁上下文；而钱、座位、模型混在一个命令里会让「我只想修端点」误触发扣费或「我只想加钱」误让人回座；不自动重试是因为端点故障叠加额度回滚会形成无界重试，且用户无法表达「先别说话」；替代方案: 额度恢复自动复会（否决，同上）/ 复用 team_add_member 把冻结者重新加入（否决，会重建成员、丢 JoinedAt 与历史归属）/ 用改 meeting.json 重装配恢复（否决，会议已装配后改文件无效，正是 dogfood 撞到的死路）；历史续接不改任何存储：房间消息全留、复会按离线时间点报遗漏条数、下一轮上下文现算最近 10 条，水位线明确不当已读游标（邮箱 IsRead 才是未读）；同名装配改「四选一处置」而非静默复用/重建（原因: 一个改历史、一个丢历史，都不能替用户决定）；金额显示抽 MeetingBudget.FormatUsd 统一小额 4 位小数（原因: 真机上 0.0023 USD 全显示 0.00，用户以为没扣钱）；验证: 单测 +3 全过（顺序保序/小额格式/复会清离线清错误），真机顺序 alice→bob→carol、0.001→2.00 复会、改模型后 mock 收到 qwen-max-2026、同名冲突四选一文案。 -->
<!-- 🤖 Auto Decision: P7 把「装配/充值/复会/换模型」从 MCP 工具层下沉成 MeetingAssembler / MeetingControl 两个服务层零件，工具层与 /room 命令层共用；原因: 原先这些逻辑只活在 TeamToolHandlers 里，TUI 用户完全不可达（用户实测时点破「这是面向 AI 的启动参数测试方式」），而让命令层再抄一份必然与工具层漂移；替代方案: (a) 让命令层直接调 MCP 工具（否决，命令层拿不到工具返回值语义，报错只能整串文本）/ (b) 命令层复制一份装配逻辑（否决，两份实现注定不一致）/ (c) 只做文档说「用 mcp_call」（否决，那就是用户批评的原罪）；会话状态存 ~/.jcc/teams/current-room 而非进程静态（原因: slash_call 与 TUI 是不同进程，纯静态会丢「当前房间」）；help/init/out 三个子命令刻意放在团队服务检查之前（原因: 容器没起来时用户至少还能看用法和生成模板）；参数解析加 ExpandArgs 兼容「整串塞进一个字段」的宿主（原因: slash_call 会把 `alice qwen-max --quota 1` 当一个参数，按位置取会误报参数不足）；验证: 真 TUI 界面敲 /room、/room who、/room model --quota 2 全部生效，命令层单测 6/6、装配器单测 8/8。 -->
