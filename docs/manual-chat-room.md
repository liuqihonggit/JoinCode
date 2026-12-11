# 聊天室 / 多模型会议 · 使用手册

> 面向使用者（不是开发者）。3 分钟上手，包含「额度用完怎么办」「复会后历史在哪」等实操心结。
> 设计依据：[DSG060](proposed/design/DSG060-公平轮盘辩论发言机制.md) · [DSG061](proposed/design/DSG061-多模型会议系统配置驱动架构.md) · [ADR 0203](proposed/adr/architecture/0203-fair-round-robin-speaking-scheduling.md) · [ADR 0204](proposed/adr/architecture/0204-meeting-orchestration-separation.md)

---

## 1. 这是什么

一个「房间」里坐着多个 AI 角色，每个角色可以挂**不同的模型、不同的端点**（比如 Alice 走 DeepSeek、Bob 走本地 GLM、Carol 走公司反向代理的千问）。发言按**公平轮盘**轮流：轮到谁，谁才有一次机会说话；**没话说可以明确沉默**，沉默不丢人、也不掉线。

适合：方案评审、红蓝对抗、多模型交叉验证、需要「不同模型各自表态」的场合。

不适合：一句问答（直接用主对话即可）、需要固定人设精修的长文写作。

---

## 2. 60 秒上手

### 第 0 步 · 打开开关（一次性）

轮盘发言默认关闭，开会前必须设置，否则 `meeting_apply` 会直接拒绝：

```bash
# macOS / Linux
export JCC_TEAM_ROUND_ROBIN=1
# Windows PowerShell
$env:JCC_TEAM_ROUND_ROBIN = "1"
```

可选：水位线阈值（默认 3），一般不用改。

```bash
export JCC_TEAM_WATERLINE=3
```

密钥**只认环境变量名**，不写进配置文件：

```bash
export ALICE_API_KEY=sk-xxxx
export BOB_API_KEY=sk-yyyy
```

### 第 1 步 · 写一份 `meeting.json`

```json
{
  "meeting_name": "周会：v2 发布前风险过一遍",
  "speaking_mode": "round_robin",
  "waterline": 3,
  "budget_usd": 5,
  "members": [
    { "id": "alice", "role": "moderator", "model": "deepseek-chat",
      "provider": "openai-compatible", "endpoint": "http://127.0.0.1:8001/v1",
      "api_key_env": "ALICE_API_KEY", "quota_usd": 1.5 },
    { "id": "bob", "role": "member", "model": "glm-5",
      "provider": "openai-compatible", "endpoint": "http://127.0.0.1:8002/v1",
      "api_key_env": "BOB_API_KEY", "quota_usd": 1.5 },
    { "id": "carol", "role": "member", "model": "qwen-max",
      "provider": "openai-compatible", "endpoint": "https://llm-proxy.internal:8443/v1",
      "api_key_env": "CAROL_API_KEY", "quota_usd": null }
  ]
}
```

字段速查：

| 字段 | 必填 | 说明 |
|------|------|------|
| `meeting_name` | 是 | 团队名，**全局唯一**；同一个名字不能装配两次 |
| `speaking_mode` | 否 | `round_robin`（轮盘，默认开会用这个）/ `free_chat`（自由聊） |
| `waterline` | 否 | 水位线阈值，默认 3；见 §4 |
| `budget_usd` | 否 | 会议总池，默认 **200 USD** |
| `members[].id` | 是 | 角色 ID（英文/数字，后续所有工具都用它） |
| `members[].role` | 否 | `moderator` 会被设为主持人；不写则第一位当主持人 |
| `members[].model` | 是 | 模型 ID，原样透传给端点 |
| `members[].provider` | 是 | `openai-compatible` / `anthropic` / `azure` / `agnes` |
| `members[].endpoint` | 否 | 成员自己的端点（含端口/反代路径）；不写走全局端点 |
| `members[].api_key_env` | 是 | 存密钥的**环境变量名**；免密钥反代可写 `""` |
| `members[].quota_usd` | 否 | 该角色的额度上限；`null` = 只受会议总池约束 |

> `endpoint` 支持反向代理和不同端口：`http://127.0.0.1:8001/v1` 与 `http://127.0.0.1:8002/v1` 会各打各的。

### 第 2 步 · 装配会议

```bash
jcc mcp_call meeting_apply '{"config_path":"/绝对路径/meeting.json"}' --json
```

成功会返回 `team_id`（形如 `team_0062_20261211200919`）以及**轮转发言顺序**：

```
会议已装配 · 周会：v2 发布前风险过一遍
团队: team_0062_20261211200919  ← 后续 team_run_turn / team_get_messages 都用这个 ID
模式: 轮盘辩论 (round_robin) · 主持人: alice
总池: 5.00 USD · 成员级额度按配置各自约束
轮转发言顺序（按此配置文件顺序）: alice → bob → carol
```

也可以用环境变量省掉路径参数：

```bash
export JCC_MEETING_CONFIG=/绝对路径/meeting.json
jcc mcp_call meeting_apply '{}' --json
```

### 第 3 步 · 开会（一回合一条命令）

```bash
jcc mcp_call team_run_turn '{"team_id":"team_0062_20261211200919"}' --json
```

一次 `team_run_turn` = **点名一位 → 用它自己的模型真实请求 → 按真实 token 扣费 → 发言落库**。回执长这样：

```
=== 会议回合 · spoke ===
被点名者: alice
使用模型: openai-compatible/deepseek-chat @ http://127.0.0.1:8001/v1
选择: 发言
token: 输入 180 / 输出 15
本次花费: 0.0023 USD
会议账单: 已花 0.0023 / 剩余 4.9978 USD
发言内容:
我支持先补真实调用链路。……
轮次: 第 1 轮 · 水位 0/3
```

想连开多回合就多执行几次（或用 shell 循环）：

```bash
for i in 1 2 3 4 5 6; do
  jcc mcp_call team_run_turn '{"team_id":"team_0062_20261211200919"}' --json
done
```

随时查看记录与账单：

```bash
jcc mcp_call team_get_messages '{"team_id":"team_0062_20261211200919","limit":20}' --json
jcc mcp_call team_get_budget   '{"team_id":"team_0062_20261211200919"}' --json
```

---

## 3. 模型该怎么回（发言协议）

每次点名，被点名的模型会收到：会议简报（预算/成员状态）+ 最近 10 条消息 + 三选项。模型必须用下列三种前缀之一开头：

| 回复开头 | 含义 | 结果 |
|----------|------|------|
| `SPEAK: 正文…` | 我要发言 | 正文广播进房间，水位清零，费用按 token 结算 |
| `PASS` | 这轮没干货，主动沉默 | 不产生消息，水位 +1，轮到下一位 |
| `YIELD: 理由…` | 让贤给下一位 | 不产生消息，水位 +1，下一位优先 |

**不按格式回**会降级为「整段当发言」而不是报错——宁可多说一句，也不丢内容。回执里 `解析:` 一行会写明命中了哪个分支或降级了。

> 为什么沉默不写进聊天记录：沉默是一等公民，不是异常。记录里只留真正说出口的话；谁被点名、选了什么，看每回合回执。

---

## 4. 轮盘怎么转（公平性）

- **顺序 = `meeting.json` 成员顺序**。`alice → bob → carol` 就是 `alice` 先、`carol` 最后收尾。
- **一轮内每人恰好一次机会**，不论他说了、沉默了还是让贤了；一轮走完 `Round + 1`。
- **水位线（waterline）**：连续「没有实质新内容」的次数。沉默和让贤各 +1，发言清零。水位 ≥ 阈值时，提示词会告诉模型「现在有积压、值得说」，但**不改变轮到谁**——公平不受水位影响。
- **掉线/冻结的成员自动跳过**，不占名额，也不需要改配置。

---

## 5. 钱怎么算

两层账本，先成员、后总池：

```
成员额度（quota_usd，可无）
  └─ 单次发言前：预估成本 ≤ 成员剩余？
         ├─ 不够 → 该角色冻结（掉线），会议继续
         └─ 够 → 预占估值 → 真实请求 → 按返回 token 冲正 → 差额退回
会议总池（budget_usd，默认 200）
  └─ 总池不够 → 全员无法发言，会议实质结束（需要充值）
```

- 计价默认：输入 `0.01 USD / 1K token`、输出 `0.03 USD / 1K token`（`ModelPricingTable` 默认值）。
- 回执里的「本次花费 / 已花 / 剩余」都是**真实 token 结算后**的数字，不是估算。
- 小额（< 0.01 USD）显示 4 位小数，避免一次发言在两位小数下全显示 `0.00`。

---

## 6. 额度用完 / 掉线了怎么办

### 结论：**冻结，不踢出**

额度不足时该角色被冻结（`IsActive=false` + 掉线记录），**不从房间移除**：

- 成员身份、模型画像、历史发言、账本全部保留；
- 轮盘自动跳过它，其他人继续开会；
- 冻结原因三种：`额度耗尽` / `连续错误`（默认连续 3 次请求失败）/ `手动停权`。

### 充值了，怎么让它回来说话

**不会自动重试。** 冻结是有意的止损，回不回座必须由你显式决定（否则端点挂了会无限重试烧钱）。

一条命令搞定「充值 + 复会」：

```bash
jcc mcp_call team_rejoin_member '{"team_id":"team_0062_...","member_id":"alice","add_quota_usd":"5"}' --json
```

```
成员 alice 已复会（重新入座）
成员额度: 0.0010 → 5.00 USD
冻结原因: QuotaExhausted · 成员 alice 的额度不足：本次需 0.0265 USD，剩余 0.0010 USD。……
离线期间新消息: 2 条（自 12-12 04:10）
下一步: team_run_turn 继续开会。注意轮盘不插队——复会只是回到队列，具体这一回合轮到谁由当前游标决定。
```

分开做也可以：

```bash
# 只加钱，不改在线状态（总池或某成员）
jcc mcp_call team_top_up '{"team_id":"team_0062_...","amount_usd":"5","member_id":"alice"}' --json
jcc mcp_call team_top_up '{"team_id":"team_0062_...","amount_usd":"5"}' --json   # 给会议总池

# 只复会，不花钱（端点是修好了、或手动停权后恢复）
jcc mcp_call team_rejoin_member '{"team_id":"team_0062_...","member_id":"alice"}' --json
```

### 要换模型 / 修端点呢

**不用重建团队**（重建会丢历史），直接改这个角色的画像：

```bash
jcc mcp_call team_set_member_model '{"team_id":"team_0062_...","member_id":"carol","endpoint":"http://127.0.0.1:8004/v1","model":"local-7b"}' --json
```

可改字段：`model` / `provider` / `endpoint` / `api_key_env` / `quota_usd`（绝对值）。改完下一回合生效，在线状态和历史不受影响。

> 心智模型：**额度、模型、座位是三件事**。
> 充值 ≠ 复会；复会 ≠ 换模型。各自的命令分开，谁都不会背着你改别的。

---

## 7. 复会之后，聊天记录还在吗

在。分三层看：

| 关心的事 | 存在哪 | 怎么看 |
|----------|--------|--------|
| 房间里说过的话 | 房间消息历史，成员冻结/删除都不清 | `team_get_messages`（`limit` 控制条数） |
| 我下线期间发生了什么 | 复会回执会报「离线期间新消息 N 条」+ 起始时间 | 再 `team_get_messages` 回看 |
| 下一轮发言的上下文 | 自动带最近 10 条进提示词 | 无需操作，模型自己能看到 |

**水位线不是「已读游标」**。它统计的是连续沉默次数，用来判断「是否有积压值得说」；拿它当已读位置会同时破坏公平与语义。真要「未读」，房间广播会同时投递到每个成员的**文件邮箱**（`MailboxMessage.IsRead` 标记未读），私信也走邮箱——但房间历史本身以 `team_get_messages` 为准。

---

## 8. 手动主持（不让 CLI 替你调模型）

如果你的 agent 自己就能产出文本，可以只借轮盘调度，不借模型调用：

```bash
# 1) 建房间（也可以继续用 meeting_apply 建，只借用它的配置）
jcc mcp_call team_create '{"team_name":"手工评审会","initial_members":["alice","bob","carol"]}' --json
# 2) 开轮盘（moderator 必须是团队里的 owner/admin）
jcc mcp_call team_set_speaking_mode '{"team_id":"team_...","mode":"round_robin","moderator_id":"alice"}' --json
# 3) 点名
jcc mcp_call team_advance_round '{"team_id":"team_..."}' --json
# 4) 交选择：speak / silent / yield
jcc mcp_call team_speech_choice '{"team_id":"team_...","speaker_id":"alice","choice":"speak","content":"我的看法是……"}' --json
# 5) 重复 3-4
```

`team_run_turn` = 3+4 自动版，并额外负责「真实请求 + 计费 + 掉线判定」。

---

## 9. 常见问题

| 现象 | 原因 | 处置 |
|------|------|------|
| `轮盘辩论模式未启用` | 没设开关 | `export JCC_TEAM_ROUND_ROBIN=1` |
| `团队名称 '…' 已存在` | 团队名唯一，同名不能装两次 | 只改额度/复会 → `team_top_up` / `team_rejoin_member`；换配置 → 改 `meeting_name`；清空重来 → `team_delete` |
| `成员 X 的 provider '…' 未命中已启用的 llm-providers 节点` | profile 没启用该协议 | 改用已启用协议，或在 profile 启用 |
| `请求成员 X 的模型失败（HTTP …）` | 端点不通 / 密钥环境变量没设 | 查 `endpoint` 可达性、`api_key_env` 是否已 export；修好端点后不用重建，`team_set_member_model` 改即可 |
| `成员 X 已掉线（额度耗尽）` | 成员额度低于单次预估 | `team_rejoin_member add_quota_usd=…`，或 `team_top_up` 后复会 |
| `会议总池额度不足` | 总池见底 | `team_top_up`（不传 `member_id`）再复会冻结成员 |
| `no_speaker` | 全员被冻结 | `team_get_budget` 看状态，逐个充值/复会 |
| `busy` | 同进程另一个回合还在等模型 | 等上一次 `team_run_turn` 返回再调 |
| 回执 `解析: 未命中格式，整段按发言处理` | 模型没按 `SPEAK:/PASS/YIELD:` 回 | 可在提示词里强调格式；不影响内容落库 |

---

## 10. 已知边界

- **一场会议同一时刻只应有一个驱动者**。跨进程并发调 `team_run_turn` 时，CAS 占位只在同进程生效：可能两人被点名、账本少记一笔（见 DSG061 §6.6）。串行开会即可规避。
- **团队名单次装配后顺序固定**为首次装配顺序；改顺序要重建团队（历史会丢）。
- **同名会议不能重复装配**：这是有意的，避免静默改写既有历史/账本。
- **单会话单团队**限制沿用原有团队机制（同一 session 已存在团队时不允许再创建）。
- 沉默/让贤不产生房间消息，这是设计选择，不是缺陷。
