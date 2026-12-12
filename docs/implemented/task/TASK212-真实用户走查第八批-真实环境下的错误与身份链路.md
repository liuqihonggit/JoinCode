# TASK212 真实用户走查第八批（真实环境下的错误与身份链路）

- 状态：已完成（2026-12-12）
- 走查面：交互式 TUI 的**错误呈现**与**查询身份**链路（接 [TASK211](./TASK211-真实用户走查第七批-TUI主路径与登录链路.md) §7 待办）
- 起点基线：`41692c9a6`（TASK211 文档提交后）。本轮 6 个提交，每个都经过编译 + 真机复验。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（帧 + 原始字节流）、无复现不修、一次一个根因、P0→P3 排序、不删文件、不自动 pull。

## 1. 环境真值（本批最重要的方法论教训）

**环境会漂，测试前必须重新抓真值，不能沿用上一批的结论。** 本批 4 小时内外环境变了三次：

| 时刻 | banner | Hub `/config/default` | `/v1/models` | 真实可用性 |
|------|--------|----------------------|--------------|-----------|
| 开批 | `openai/gpt-4o-mini` | `loggedIn=true`，6 供应商、`currentProfile=""` | 46 个模型 | openai 无 key → 401 |
| 中途（重启 Hub 后） | `当前模型未设置` | `loggedIn=true`，4 供应商 | `[]` | 全不可用 |
| 收尾 | `deepseek/deepseek-v4-flash` | 同上 | `[]` | `DEEPSEEK_API_KEY` 上游 401 invalid |

关键事实（与 TASK211 §2 的假设修正）：

1. `~/.jcc/auth.yml` 五个供应商**全为空值**；唯一凭据来自**供应商环境变量** `DEEPSEEK_API_KEY`（User + Process 作用域），且该 key 已被上游判为 invalid。
2. 因此「Hub 托管凭据 = 在 auth.yml」是**错的**。凡面向用户的文案点名 `auth.yml`，都会把用户引到一个空文件。
3. `~/.jcc/auth.json`（Nov 17）是历史遗留文件；当前代码里 `AuthFileName = auth.yml`、`McpAuthFileName = auth.json`，两者语义已分家，不应混谈。
4. Hub 的 `loggedIn` 只表示「至少一个供应商有非空 key」，**不代表当前供应商可用**（真机：`loggedIn=true` 而 openai 必然 401）。

## 2. 问题台账

| # | 真实输入 / 预期 | 修复前实际（真机证据） | 级别 | 处置 |
|---|-----------------|------------------------|------|------|
| 1 | 报错要能读到可操作建议 | Hub 400 的完整文案是「…检查网络与凭据是否有效，或运行 /login 重新登录后再试」，120 列里只渲染到「检查网络与」，**后半个建议被 `frame.Right` 硬裁**。根因：`ErrorMessageItem` 只按 `\n` 拆行、无 width-aware 折行 | P1（关键信息不可达） | 已修 §3-1 |
| 2 | 重开 Hub 后第一条消息应正常 | 报 400「已检测到供应商凭据，但 Hub 还没从上游拉到任何模型 —— 检查网络与凭据是否有效」。真因是 Hub `Start()` 里模型目录**异步拉取**，用户抢跑；把内部时序说成用户的网络故障（每次重启 Hub 必现） | P0（任务不可完成 / 归因错误） | 已修 §3-2 |
| 3 | 401 要给出走得通的下一步 | 只说「运行 /login openai」，而本机 5 个供应商里只有 deepseek 有凭据、默认供应商恰好是没凭据的 openai —— 用户被指去配一个**用不上的 key**，手边可用的却没提 | P1（引导成死胡同） | 已修 §3-2 |
| 4 | 凭据位置提示不能指错文件 | `/status`「由本机 Hub 管理（auth.yml）」、`/doctor`「…管理: C:\Users\…\auth.yml」、TUI 未登录提示「请在 auth.yml 配置有效 API key」、非交互启动行「~/.jcc/auth.yml」——四处同源文案全部点名一个**全空**的文件 | P1（同类信息不可信） | 已修 §3-3 |
| 5 | `/model` `/vendor` 之后继续提问，回答应显示 | 界面打出「新查询已提交到后台（q-ccf…）— 前台仍在跟踪 q-e99…」，此后**回答与报错全被缓冲进后台，前台毫无反应**，ctrl+b 也切不回来（转后台要求 IsBusy，而本地命令从未置忙） | P0（会话事实性变哑） | 已修 §3-4 |

### 排除项（先当成缺陷，核实后不成立）

| 现象 | 核实结论 |
|------|----------|
| `/model` 回车"没反应" | 第一次回车**就弹出了选择器**（120×30 下 46 项列表）。此前看到的"无反应"发生在 Hub 模型目录为空 + 未登录态，命令被登录门拦下并给了提示，属不同状态。非缺陷。 |
| `/status` 显示「供应商: openai」而 `currentProfile` 为空 | 客户端按目录首项投影，`Catalog.cs:63-67` 已明确「不把注册表第一个冒充用户选择」。显示当前所用供应商本身正确；真正的死胡同在 401 文案（#3）。 |
| 首帧 `jcc v0.0.0` / footer「未登录」紧接真值 | 骨架帧 → `session_info` 换真值，两步都是真话。同上批结论。 |
| `Task.Delay`/`Wait` 等 30+ 处 `style-allow` sync-block | 均为框架边界（PTY 关闭、串行邮箱、stdin 泵），有理由注解且经 `Verify-StyleGate.py` 校验。非缺陷。 |

## 3. 修复明细

### 3-1 错误消息按帧宽折行（`native_tui`）

- `ErrorMessageItem` 改为按内容宽度折行并缓存（`MeasureHeight` 与 `Render` 同参数保证行数一致），复用既有 `PermissionTextWrap.Wrap`（CJK 列宽感知）；折行宽 = 内容宽 − `MessageRenderer.ErrorBodyIndent`(2)，与 `● ` / 续行缩进同源。
- 测试：新增 `LongError_WrapsByFrameWidth_KeepingActionableTail`（60 列下必须折行且尾句可见），修正两处因折行而变化的行高断言。8/8 绿。
- 真机：401 文案跨 3 行完整显示（`run29`）。

### 3-2 Hub 冷启动等待 + 401 给出可切换供应商（`services/hub`）

- `HandleChatCompletionsAsync` 解析供应商前 `await AwaitFirstModelFetchAsync()`：仅当「目录空 + 首次拉取未完成」时等待，上限 5s。拉取已结束仍为空 → 立即走错误分支（真故障不被拖住）。
- 401 文案新增 `ConfiguredProviderNames()`：有其它已配置供应商时给「可直接切到已配置的供应商：/model（deepseek）」。
- 真机：停 Hub 后立刻提问 → 从 400「没拉到模型」变为 401「…可直接切到已配置的供应商：/model（deepseek）」（`run29`），一次验证等待与文案两件事。

### 3-3 凭据位置文案不再点名 auth.yml（四处同源）

- `CredentialStatus`（Hub 分支）→「由本机 Hub 管理（客户端不可见）」
- `DoctorCommand` →「凭据与端点由本机 Hub 管理 — 客户端不可见，Hub 未启动时 jcc 会自动拉起」
- `SubmitController`（TUI 未登录提示）→「未登录 · 运行 /login 配置凭据后重试」
- `NonInteractiveExecuteStep` →「凭据与端点由本机 Hub 管理（客户端不可见，/login 即生效）」
- 测试：Composition 34 绿。真机：`run30`（/status + /doctor）、`run31`（未登录提示）。

### 3-4 前台查询身份陈旧自愈（`native_tui`）

- `ForegroundQueryId` 只在 `TurnCompleted`/`TurnInterrupted` 释放；`/model` `/vendor` 由 `CommandPickerEngine` 本地消费，**不产生任何回合事件** → 身份永久占位，之后每次提交都被判为"后台查询"而被缓冲。
- 修法：`SubmitToEngine` 提交前，若 `!IsBusy`（引擎已空闲 = 无在途回合）则释放该陈旧身份。不动接口契约（ADR 0165「调用方可忽略返回值」），不碰 6 个引擎实现。
- 真机：`/vendor` 切到 deepseek 后提问，修复前界面只留一行"已提交到后台"且无后续；修复后错误在前台显示（`run35`，与 §3-1 折行同时生效）。测试 121 绿。

## 4. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| `ErrorMessageItem` 按宽折行 | 所有 `BridgeEvent.Error`（TUI 错误行） | ✅ | ✅ `run29`/`run35`：401 长文案跨 3 行完整可见 |
| `AwaitFirstModelFetchAsync` | `HandleChatCompletionsAsync` | ✅ | ✅ `run29`：重启 Hub 后立即提问不再报"没拉到模型" |
| `ConfiguredProviderNames` | 401 错误体 | ✅ | ✅ `run29`：提示「/model（deepseek）」 |
| `CredentialStatus`/`DoctorCommand` Hub 文案 | `/status`、`/doctor` | ✅ | ✅ `run30`：两处均显示"客户端不可见" |
| `SubmitController` 未登录文案 | TUI 登录门 | ✅ | ✅ `run31`：`未登录 · 运行 /login 配置凭据后重试` |
| `NonInteractiveExecuteStep` 启动行 | `jcc -p` 输出 | ✅ | ⚠️ 仅编译验证（无有效凭据无法跑通 `-p` 全流程） |
| 前台身份自愈 | `SubmitToEngine` | ✅ | ✅ `run35`：切换供应商后提问，错误回到前台 |

## 5. 未验证与残余风险

- **权限确认对话框仍未实操**（TASK211 §6 遗留延续）：需要 `--permission-mode ask` + 一次真实工具调用，而本轮收尾时本机**没有任何可用凭据**（`DEEPSEEK_API_KEY` 上游 401 invalid，`auth.yml` 全空），无法产生真实工具调用。验收方法已备：`/vendor` 切到有凭据供应商 → `Shift+Tab` 两次进「询问模式」（`auto→plan→ask`）→ 提一个需要 Bash 的请求。**此项为本批唯一阻塞项。**
- **GUI（NativeGui.Host）未走查**：同类同步交互风险面不同，需单独批次。
- **Hub `agents` 计数泄漏**：真机 `agents` 从 1 累积到 2（每开一次 TUI 会话 +1）。根因：`UnregisterAgentAsync` 只有 CLI 非交互路径（`core/commands/core/Program.cs:299`）调用，TUI 宿主退出时不注销（`agentId` 可从 `Config.Provider.AgentId` 取得）。后果是 Hub 永不被判为空闲 → `RetireStaleHub` 不执行 → 升级后仍跑旧 Hub（"改了没生效"）。属运维面，改动退出路径风险大于收益，本批只记录。
- **仍有两处面向用户的 `auth.yml` 文案**（P3，未修）：`native_tui_host/Program.cs:466`「密钥只存本机 ~/.jcc/auth.yml」、`StartupErrorPrinter.cs:68`「指向 auth.yml 中已有非空键的供应商」。仅在特定启动错误出现，影响面小。
- 长输出回看（真实终端滚动缓冲区行为）仍无稳定量化手段，同上批。

## 6. 下一批待办（按 0201 排序）

1. **权限确认对话框**（阻塞项，需先具备可用凭据）——P0 风险最高：若与 TASK211 #1 同族，用户第一次批准工具就被卡死。
2. **Hub agent 注销**（TASK212 §5）——影响升级生效判定与 Hub 生命周期。
3. GUI 主路径走查（首跑 → 登录 → 第一句话），对齐本批错误链路检查点。
