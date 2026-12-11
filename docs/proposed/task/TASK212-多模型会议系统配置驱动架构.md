# TASK212 — 多模型会议系统配置驱动架构实现清单

> 状态：in_progress（P0 方案 + P1 成员模型字段/连接画像已实现验收）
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
- [ ] P4.1 meeting.json schema + 校验（fail-closed 错误诱导四要素）
- [ ] P4.2 YAML profile 追加 `meeting-runtime` consumer + 零件 id 登记
- [ ] P4.3 `JCC_MEETING_CONFIG` 环境变量接配置路径 + 启动诊断
- [ ] P4.4 全量编译 → 完整真机验收（成功/失败/边界）→ commit

## 四列验收表

| 功能点 | 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|--------|----------|--------|--------|----------------|
| A1 成员模型字段 + 每成员不同模型 | `ModelRef` DTO | connection-profile | ✅ | ✅ 单测 8/8（每成员不同 modelId/endpoint）+ 真机 49 旧团队兼容 |
| A2 成员级 endpoint（反向代理/不同端口） | `ProviderConfig.Endpoint` 复用 | IQueryServiceFactory.Create | ✅ | ✅ 单测含端口 URL 原样保留；真机发请求链路待 P4 装配 |
| A3 双层额度账本（默认 200 USD） | `BudgetLedger` 纯逻辑 + `MeetingBudgetData` | 发言前/后（P4 接工具） | ✅ | ✅ 单测 10/10 + 真机 49 房间账本落盘 totalUsd=200 / 独立进程读回 |
| A4 额度不足掉线 | `PresencePolicy` + `MemberOfflineRecord` | team_mark_offline → IsActive=false → 轮盘跳过 | ✅ | ✅ 单测 6/6 + 真机标记 bob 掉线后连续 4 轮只点 carol/alice（跳过 bob） |
| A5 开会提示预算/成员状态 | `MeetingBrief.Build` | team_get_budget | ✅ | ✅ 真机简报显示总池 200 + 3 成员额度状态 + bob 离线原因（独立进程读回） |
| A6 傻瓜化 JSON 配置 | meeting.json schema + 校验 | 编排层加载 | ☐ | ☐ |
| A7 YML 零件组装可替换 | YAML profile + PartKind | NodeProfileLoader | ☐ | ☐ |
| A8 公平轮盘（复用） | RoundRobinScheduler | meeting-runtime | ✅ | ✅ DSG060 真机 9 路径 |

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

### P1 编译/单测记录
- `dotnet build Abstractions.Models.csproj`：0 警告 0 错误
- `Build-AllDomains.ps1 -Changed -IncludeUntracked`：全仓 239 项目通过（契约面命中 TeamModels.cs 自动升级全仓）
- `dotnet build JoinCode.csproj`：0 警告 0 错误
- `dotnet test --filter ConnectionProfileTests`：8/8 通过 64ms

<!-- 🤖 Auto Decision: P1 连接画像做成零 IO 纯静态零件（ConnectionProfile.Project），密钥经注入的 apiKeyResolver 解析而非直读 Environment；原因: 纯函数可确定性单测钉死"密钥只取环境变量值不落名字"红线，直读环境会让单测依赖外部状态违背 ADR 0186；替代方案: 构造函数注入 IConfiguration（需起 DI 容器，高频环超预算，已否决）；验证: 8/8 单测含密钥不落明文断言，全仓 239 项目编译通过，真机 49 个旧团队无新字段正常读出。 -->
<!-- 🤖 Auto Decision: P2 账本采用「预占+冲正」两阶段（Reserve 锁估值 / Settle 按实际 token 记账），准入是硬门槛但已在飞的发言不追回超估值；原因: 会议预算是硬上限，纯事后结算会让"额度不足掉线"滞后失效，而强行截断已生成的回复不合理；替代方案: 仅事后结算允许透支（否决，破坏硬上限语义）/ 预占即扣死不冲正（否决，实际 token 常低于乐观估值会误扣）；验证: 10/10 单测含双层顺序/预占挤占/冲正按实际/成员隔离，真机 49 房间账本落盘 totalUsd=200 且独立进程读回无回归。 -->
<!-- 🤖 Auto Decision: P3 掉线不塞进 TeamManager 的 AdvanceRound 判额度（通讯层不感知额度，DSG061 分层红线），改为 PresencePolicy 纯零件产出判定、team_mark_offline 工具落到账本 Offline 记录 + IsActive=false，轮盘跳过复用 GetOrderedActiveMembers 既有 IsActive 过滤；原因: 保通讯层纯净且零改调度器；替代方案: TeamManager 内判额度直接跳过（否决，领域层耦合编排逻辑且难单测）；发现并修复: 源生成器只接受 string 工具参数，budget_check 的 decimal 参数改 string+TryParse；验证: 单测 6/6，真机标记 bob 掉线后连续 4 轮跳过 bob，独立进程简报读到离线原因。 -->
