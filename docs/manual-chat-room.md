# 聊天室 / 多模型会议 · 使用手册

> 面向**在 TUI 里敲斜杠命令的人**。全程一条 `/room` 起步，不用记团队 ID，不用手写工具参数。
> 设计依据：[DSG060](proposed/design/DSG060-公平轮盘辩论发言机制.md) · [DSG061](proposed/design/DSG061-多模型会议系统配置驱动架构.md) · [ADR 0203](proposed/adr/architecture/0203-fair-round-robin-speaking-scheduling.md) · [ADR 0204](proposed/adr/architecture/0204-meeting-orchestration-separation.md)

---

## 1. 这是什么

一群 AI 角色坐在同一个房间里开会，每个角色可以挂**不同的模型**（不同厂商、不同端口、甚至本地反代）。

- **公平轮盘**：轮到谁谁说，每人每轮恰好一次机会
- **沉默是一等公民**：没干货就显式跳过，不凑字数
- **双层额度**：会议总池 + 每人自己的上限，按真实 token 扣费
- **额度用完只冻结不踢出**：人还在、历史还在，充钱就能回座

适合：方案评审、红蓝对抗、多模型交叉验证。不适合：一句问答（直接对话即可）。

---

## 2. 三分钟上手

### 第 0 步 · 打开轮盘开关（一次性）

```bash
export JCC_TEAM_ROUND_ROBIN=1        # macOS / Linux
$env:JCC_TEAM_ROUND_ROBIN="1"        # Windows PowerShell
```

写进 shell 配置才能永久生效。不开这个开关只有「自由聊天」模式，没有轮盘。

### 第 1 步 · 生成配置模板

在项目目录里打开 `jcc`，敲：

```
/room init
```

得到 `.jcc/meeting.json`：

```json
{
  "meeting_name": "周会",
  "speaking_mode": "round_robin",
  "waterline": 3,
  "budget_usd": 5,
  "members": [
    {
      "id": "alice",
      "role": "moderator",
      "model": "deepseek-chat",
      "provider": "openai-compatible",
      "endpoint": "https://api.deepseek.com/v1",
      "api_key_env": "DEEPSEEK_API_KEY",
      "quota_usd": 1.5
    },
    {
      "id": "bob",
      "role": "member",
      "model": "glm-5",
      "provider": "openai-compatible",
      "endpoint": "http://127.0.0.1:8002/v1",
      "api_key_env": "BOB_API_KEY",
      "quota_usd": 1.5
    }
  ]
}
```

几个字段值得说清楚：

| 字段 | 怎么填 |
|---|---|
| `endpoint` | 官方地址，或本地反代（`http://127.0.0.1:8001/v1`）。**每个成员可以不一样** |
| `api_key_env` | **只写环境变量名**，永远不写密钥本身 |
| `quota_usd` | 这个成员的额度上限；`null` 表示只受会议总池约束 |
| `waterline` | 连续沉默几次后轮盘提示「是不是该换个话题」 |

### 第 2 步 · 设密钥

```bash
export DEEPSEEK_API_KEY=sk-xxxxx
export BOB_API_KEY=sk-yyyyy
```

免密钥的反代把值设成空串即可。

### 第 3 步 · 开会

```
/room new
```

```
正在装配会议「周会」…
会议已装配 · 周会
团队: team_0067_20261211205035
模式: 轮盘辩论 (round_robin) · 主持人: alice
总池: 5.00 USD · 成员级额度按配置各自约束
轮转发言顺序（按配置文件顺序）: alice → bob
成员:
  · alice — deepseek-chat @ https://api.deepseek.com/v1（额度 1.50 USD，密钥环境变量 DEEPSEEK_API_KEY）
  · bob — glm-5 @ http://127.0.0.1:8002/v1（额度 1.50 USD，密钥环境变量 BOB_API_KEY）

已进入这个聊天室。敲 /room 推进一回合，/room help 看全部命令。
```

### 第 4 步 · 一直往下开

```
/room
```

每敲一次推一回合，轮到谁、说了什么、花了多少都会打出来：

```
=== 周会 · 推进 1 回合 ===
第 1/1 回合，正在等成员发言…
alice（openai-compatible/deepseek-chat @ https://api.deepseek.com/v1）: 我支持先补真实调用链路。配置层再漂亮，没有真请求就只是骨架。
   花费 0.0023 USD · 剩余 4.9977 USD · token 182/15
```

> `meeting_apply` / `/room new` 进过房间之后，`/room` 就一直是「推进一回合」，不用再带房间名。
> 想连开 5 轮：`/room say 5`。

---

## 3. 常用命令一览

| 命令 | 作用 |
|---|---|
| `/room` | 推进一回合（没进房间时自动选/列出会议） |
| `/room say 5` | 连续推进 5 回合 |
| `/room log 30` | 看最近 30 条发言 |
| `/room who` | 成员在线状态 + 各自额度花费 + 会议总池 |
| `/room ls` | 列出所有会议（`*` 标当前房间） |
| `/room in 周会` | 进入某个会议（支持名字片段；重名列出候选） |
| `/room out` | 退出当前房间（只清指针，数据全在） |
| `/room init` | 生成 `.jcc/meeting.json` 模板 |
| `/room new [路径]` | 按配置开会并进入 |
| `/room topup 5` | 给会议总池充 5 USD |
| `/room topup 1 bob` | 给 bob 自己的额度充 1 USD |
| `/room rejoin alice 2` | 让冻结的 alice 回座，顺带充 2 USD |
| `/room model alice qwen-max --endpoint http://127.0.0.1:8003/v1` | 换模型/修端点，不重建房间 |
| `/room help` | 全部命令 |

别名：`/chatroom`、`/cr`。

---

## 4. 模型该怎么回（发言协议）

每次轮到某人，提示词里都给了上下文、水位线和三个选项。模型用一行开头表态：

| 回复开头 | 含义 | 结果 |
|---|---|---|
| `SPEAK: 正文…` | 有话要说 | 广播到房间，水位清零 |
| `PASS` | 这轮没干货 | 不广播，水位 +1 |
| `YIELD: 理由` | 让给别人 | 转交下一位，下轮还能轮到自己 |

**不守格式不会失败**：整段当发言处理（丢格式比丢内容轻）。空回复才算沉默。

---

## 5. 轮盘怎么转（公平性）

- 按 `meeting.json` 里 `members` 的**声明顺序**转，不是随机顺序
- 一轮里每人恰好一次，一轮结束回到第一个
- 冻结/掉线的成员自动跳过
- 复会**不插队**：只是回到候选队列，这一回合轮到谁仍由当前游标决定

---

## 6. 钱怎么算

**两层**，谁先耗尽谁拦：

1. **成员级**：`quota_usd` 到了 → 该成员冻结，会议继续
2. **会议级**：`budget_usd` 到了 → 整场会议停

计费走**真实 token**，不是估算：

```
发言前：按乐观估值预占（防并发超支）
发言后：按回包 usage 冲正（实际花多少记多少）
```

金额显示最多 4 位、至少 2 位小数，所以 `0.0023` 不会显示成 `0.00`，`4.9977` 也不会显示成 `5.00`。

---

## 7. 额度用完 / 掉线了怎么办

### 只冻结，不踢出

冻结 = 不在线 + 离线原因。**成员身份、模型画像、历史发言、账单全都留着**，轮盘跳过它，会议继续开。

三种冻结原因：额度不足 / 连续错误（默认 3 次）/ 手动停权。

踢出是另一件事——「暂时没钱」和「不要这个角色」不该是同一个动作。

### 充值了怎么回来

```
/room rejoin alice 2
```

一条命令：加 2 USD 额度、清离线记录、清连续错误、重新激活。

只想加钱不动座位：

```
/room topup 2 alice
```

**不会自动重试**。冻结是有意止损，端点修没修好、钱够不够，得你说一句它才动——也避免「端点挂了 + 额度回滚」变成无界重试烧钱。

### 换模型 / 修端点

模型下线、端点写错时用它，**不重建房间、不丢历史**：

```
/room model alice qwen-max --endpoint http://127.0.0.1:8003/v1 --quota 3
```

改完下一回合生效，在线状态和历史都不受影响。

---

## 8. 复会之后，记录还在吗

三层各管一段，都不用你操心：

| 你关心的 | 在哪 | 怎么看 |
|---|---|---|
| 房间里说过的话 | 房间消息全量保留 | `/room log 50` |
| 我离线期间发生了什么 | 复会回执按离线时间点报条数 | 再 `/room log` |
| 下一轮发言的上下文 | 每次现算最近 10 条 | 自动带进提示词 |

> **水位线不是已读游标**。它统计连续沉默次数，当已读位置用会同时破坏公平性和水位语义。

---

## 9. 常见问题

| 现象 | 原因与处置 |
|---|---|
| `/room` 报「未知子命令」 | 子命令拼错，`/room help` 核对 |
| `/room new` 报「轮盘模式未启用」 | 没设 `JCC_TEAM_ROUND_ROBIN=1`，或配置里写了 `free_chat` |
| `/room new` 报「会议名已被占用」 | 团队名唯一。改名开会（历史从零），或对现有团队用 `/room topup`、`/room model` |
| 回合失败「额度不足」 | 提示里已经是 `/room rejoin` / `/room topup` 写法，照抄 |
| 回合失败「端点不通」 | 连续 3 次自动冻结该成员。修好端点后 `/room rejoin <成员>` |
| 金额显示 `0.00` | 已修：小额按 4 位显示。若仍见到，说明不是同一条账单路径 |
| 找不到会议了 | `/room ls`；`/room` 会自动清掉指向已删除房间的指针 |
| 想换一套成员 | 改 `meeting.json` 的 `meeting_name` 再 `/room new`（新房间，历史另起） |

---

## 10. 已知边界

- **一场会议同一时刻只应有一个驱动者**。两个进程同时 `/room` 会双双点名且账本丢记账（跨进程读改写竞态，见 DSG061 §6.6）。TUI 单窗口不会遇到。
- **`/room` 不会自动持续开**。一次一回合，节奏由你控制——刻意的：自动连开会在你离开时把钱烧完。
- **密钥只在环境变量里**。`api_key_env` 写变量名，任何时候都不落明文。

---

## 附录 · 给 AI / 自动化用的等价工具

TUI 命令与 MCP 工具**共用同一份底层实现**（`MeetingAssembler` / `MeetingControl` / `MeetingTurnRunner`），行为一致。需要脚本化时用这些：

| 斜杠命令 | MCP 工具 |
|---|---|
| `/room new` | `meeting_apply` |
| `/room` / `/room say n` | `team_run_turn`（每次一回合） |
| `/room log n` | `team_get_messages` |
| `/room who` | `team_get_budget` |
| `/room topup` | `team_top_up` |
| `/room rejoin` | `team_rejoin_member` |
| `/room model` | `team_set_member_model` |

命令行直调：

```bash
jcc slash_call room '{"action":"say","args":"3"}'
jcc mcp_call team_get_budget '{"team_id":"team_0067_20261211205035"}'
```
