# TASK212 — 多模型会议系统配置驱动架构实现清单

> 状态：in_progress（P0 方案 + P1 成员模型字段/连接画像已实现验收）
> 日期：2026-12-12
> 方案：[DSG060](../design/DSG060-多模型会议系统配置驱动架构.md) · 决策：[ADR 0204](../adr/architecture/0204-meeting-orchestration-separation.md)
> 节奏：**每个零件 → 纯逻辑单测 → 编译 → 真机验收 → commit**；PR 按用户决定暂缓，代码留本地 w4 分支。

## 任务清单（完成即打勾）

### P0 方案文档（本轮已完成）
- [x] P0.1 调研模型接入点/额度/零件化现状（源码坐实）
- [x] P0.2 落 DSG060 设计（两层边界 + 三层组装 + JSON 样例 + 双层额度 + 零件清单）
- [x] P0.3 落 ADR 0204 架构决策（两层分离 + 零件化 + 成员级连接画像）
- [x] P0.4 落 TASK212 清单与四列验收表

### P1 成员模型字段与连接画像
- [x] P1.1 `TeamMemberInfo` 增 `ModelRef{Provider,ModelId,Endpoint,ApiKeyEnv,QuotaUsd}` + JsonContext 显式注册 `ModelRef`（record 属性随 `List<TeamMemberInfo>` 自动可达）
- [x] P1.2 `connection-profile` 零件：`ConnectionProfile.Project` 纯函数（endpoint URL 校验 / key 经注入 resolver 解析，零 IO）
- [x] P1.3 关键点单测 8/8（任意端口 URL / 密钥只取环境变量值不落名字 / 未设置环境变量按空串 / 非法 endpoint / 缺 provider / 缺 api_key_env / 空 ModelRef / 每成员不同模型端点）
- [x] P1.4 全仓 239 项目编译通过 → 重编 CLI → 真机 team_list 49 个旧团队正常读出（无 ModelRef 向后兼容）→ commit
- 说明：端点投影真机链路（连接画像 → IQueryServiceFactory.Create → 实际发请求）在 P4 装配层接入后验收；P1 真机聚焦数据契约兼容性与纯函数单测。

### P2 双层额度账本
- [ ] P2.1 `budget-ledger` 零件：双层记账纯逻辑（发言前预估 / 发言后结算 / 先成员后会议池）
- [ ] P2.2 `MeetingBudget` DTO + 持久化（默认 200 USD / 成员扣减明细）
- [ ] P2.3 关键点单测：默认 200 / 双层扣减顺序 / 超限判定 / 成员无额度时只用会议池
- [ ] P2.4 编译 → 真机验额度扣减与开会提示 → commit

### P3 掉线判定与开会提示
- [ ] P3.1 `presence-policy` 零件：额度不足/连续错误 → 成员掉线 + 原因
- [ ] P3.2 轮盘点名接入掉线判定（跳过 offline 成员）
- [ ] P3.3 `meeting-brief` 零件：开会提示（总池余额 + 成员额度状态）
- [ ] P3.4 编译 → 真机验掉线跳过与开会提示 → commit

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
| A3 双层额度账本（默认 200 USD） | `budget-ledger` 零件 | 发言前/后 | ☐ | ☐ |
| A4 额度不足掉线 | `presence-policy` 零件 | 轮盘点名跳过 | ☐ | ☐ |
| A5 开会提示预算/成员状态 | `meeting-brief` 零件 | 会议启动 | ☐ | ☐ |
| A6 傻瓜化 JSON 配置 | meeting.json schema + 校验 | 编排层加载 | ☐ | ☐ |
| A7 YML 零件组装可替换 | YAML profile + PartKind | NodeProfileLoader | ☐ | ☐ |
| A8 公平轮盘（复用） | RoundRobinScheduler | meeting-runtime | ✅ | ✅ DSG059 真机 9 路径 |

## 真机验收命令记录（施工逐条回填真实输出）

> 格式：`命令` → `真实输出摘要` → 覆盖路径（成功/失败/边界）

| `dotnet test ... --filter ConnectionProfileTests` | 通过 8/8，64ms | 成功-端口URL/密钥环境变量/每成员不同模型；失败-非法endpoint/缺provider/缺key_env/空ref |
| `mcp_call team_list '{}' --json`（新 exe） | `ok:true` 共 49 个旧团队全部列出 | 边界-旧数据无 ModelRef 字段向后兼容 |
| `mcp_call team_get_speaking_mode`（team_0048，新 exe） | `ok:true` 模式读回正常 | 边界-轮盘状态含新 DTO 序列化不崩 |

### P1 编译/单测记录
- `dotnet build Abstractions.Models.csproj`：0 警告 0 错误
- `Build-AllDomains.ps1 -Changed -IncludeUntracked`：全仓 239 项目通过（契约面命中 TeamModels.cs 自动升级全仓）
- `dotnet build JoinCode.csproj`：0 警告 0 错误
- `dotnet test --filter ConnectionProfileTests`：8/8 通过 64ms

<!-- 🤖 Auto Decision: P1 连接画像做成零 IO 纯静态零件（ConnectionProfile.Project），密钥经注入的 apiKeyResolver 解析而非直读 Environment；原因: 纯函数可确定性单测钉死"密钥只取环境变量值不落名字"红线，直读环境会让单测依赖外部状态违背 ADR 0186；替代方案: 构造函数注入 IConfiguration（需起 DI 容器，高频环超预算，已否决）；验证: 8/8 单测含密钥不落明文断言，全仓 239 项目编译通过，真机 49 个旧团队无新字段正常读出。 -->
