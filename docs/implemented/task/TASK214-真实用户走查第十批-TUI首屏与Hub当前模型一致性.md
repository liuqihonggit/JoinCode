# TASK214 真实用户走查第十批（TUI 首屏与 Hub 当前模型一致性）

- 状态：已完成（2026-12-12）
- 走查面：TASK213 收尾后的 TUI 首屏、Hub 当前模型/凭据提示、环境变量 Key 的重启指引。
- 起点基线：`180b948ab`（TASK213 合并后）。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口、无复现不修、一次一个根因、P0→P3 排序。

## 1. 环境真值（2026-12-12 夜）

| 项 | 真机状态 |
|----|----------|
| `~/.jcc/auth.yml` | 五个供应商键均为空值 |
| 唯一凭据 | 环境变量 `DEEPSEEK_API_KEY`（User + Process），上游 401 invalid |
| Hub `/config/default` | `loggedIn=false`，`currentProfile=deepseek`，deepseek `model=deepseek-v4-pro`，models=`[deepseek-v4-flash, deepseek-v4-pro]` |
| TUI 首屏（修复前） | row0 = `[HUB] AgentHubServer 已启动 — http://localhost:3457`（内部日志落到 TUI 首屏） |
| TUI banner（修复前） | `deepseek/deepseek-v4-flash`，但 Hub 当前模型是 `deepseek-v4-pro` |

## 2. 问题台账

| # | 真实输入 / 预期 | 修复前实际（真机证据） | 级别 | 处置 |
|---|-----------------|------------------------|------|------|
| 1 | TUI 首屏应只显示产品内容 | row0 出现 `[HUB] AgentHubServer 已启动 — http://localhost:3457`，内部生命周期日志污染首屏 | P2（观感/信任） | 已修 §3-1 |
| 2 | banner 当前模型应与 Hub 一致 | Hub `/config/default` 的 deepseek 当前模型是 `deepseek-v4-pro`，banner 却显示 `deepseek-v4-flash`（取了 `/v1/models` 顺序首项） | P1（信息不一致） | 已修 §3-2 |
| 3 | 环境变量 Key 失效时，重启指引要真正生效 | 提示写「重启 jcc / jcchub」，但仅重启 jcc 不会重建已运行的 Hub，旧环境变量仍被读取 | P1（按提示操作仍失败） | 已修 §3-3 |
| 4 | 错误文案统一中文 | 错误体以 `Provider 'deepseek'` 开头，与产品中文文案不一致 | P3（措辞） | 已修 §3-4 |
| 5 | 未配置任何凭据时应给出可登录列表 | 原提示只有 `/login <供应商>` 占位符，新手不知道供应商名 | P3（可操作性） | 已修 §3-4 |
| 6 | 未登录原因不应在首屏、状态栏、提交结果重复三次 | 真机 TUI：同一条长文案同时出现在 SystemNotice、footer、登录门 ToolResult；footer 还被截断 | P1（噪音/可读性） | 已修 §3-5 |
| 7 | 启动凭据探测不应额外拉模型目录 | `EngineSession.CreateAsync` 调 `TryGetCredentialAsync` 时内部走 `FetchAsync`，额外请求 56 个模型 | P3（启动开销） | 已修 §3-6 |

## 3. 修复明细

### 3-1 TUI 首屏去掉 Hub 内部日志

`HubLaunchCoordinator` 的 `[HUB] AgentHubServer 已启动 — …` 从 `Console.Error.WriteLine` 改为 `Diag.WriteLine`：TUI 的 stderr 会进首屏，内部生命周期日志不属于用户界面；失败/超时仍写 stderr（用户需要看到真实失败）。

### 3-2 banner 跟随 Hub 当前模型

`EngineApplicationBuilder.LoadHubConfigAsync` 在本地 settings 的 active profile 模型为空时，用 `/config/default` 里当前 profile 的 `Vendor.Model` 作为 `configuredModel`；`SelectHubModel` 命中同名模型。真机 banner 从 `deepseek-v4-flash` 变为 `deepseek-v4-pro`，与 Hub 日志/`/status` 一致。

### 3-3 环境变量 Key 的重启指引改为重启 jcchub

`BuildKeyRejectedMessage`、`BuildCredentialHint`、`LoginCommand` 警告统一改为「更新该环境变量后重启 jcchub（或结束 Hub 让 jcc 自动拉起）」：环境变量是 Hub 进程启动时读取的，只重启 jcc 不会让常驻 Hub 重新读取。

### 3-4 文案统一为「供应商」

`Provider '{name}'` 用户可见文案改为 `供应商 '{name}'`；无任何凭据时的提示补上「可用：openai, anthropic, …」实际供应商列表。

### 3-5 未登录提示分层：完整原因一次、状态栏短文案、提交结果只说未发送

- Hub `/config/default` 新增 `credentialShortHint`（如「未登录 · 更新 DEEPSEEK_API_KEY 后重启 jcchub」）。
- TUI `SessionInfo` 透传 `LoginShortHint`；`ReplBridgeDriver` 的 footer 用短文案。
- `Program` 在已有短文案时不再输出首启 SystemNotice（完整原因仍可从 `/status` / `/doctor` 查看）。
- 登录门拦截的 ToolResult 只显示「消息未发送：未登录，请先处理下方状态栏提示」，具体原因留在 footer，避免三处长文案重复。

### 3-6 启动凭据探测不再重复拉模型目录

`EngineSession.CreateAsync` 只需要凭据态；`HubSessionProbe.TryGetCredentialAsync` 直接走 `TryFetchCredentialAsync`，不再经 `FetchAsync` 额外请求 `/v1/models`。模型目录仍由 `EngineApplicationBuilder` 的启动请求负责。

## 4. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| `HubLaunchCoordinator` 成功日志改 `Diag` | TUI 首屏 | ✅ | ✅ TUI 首屏 row0 从 `[HUB] AgentHubServer 已启动` 变为 ` ▐▛███▜▌ jcc v1.0.0` |
| `GetHubCurrentModel` 补充 configuredModel | Hub 模式 banner/`/status` | ✅ | ✅ TUI banner `deepseek/deepseek-v4-pro`；`jcc -p "/status"` 当前模型 `deepseek-v4-pro` |
| 重启指引改为 jcchub | 401 错误、credentialHint、/login 警告 | ✅ | ✅ `jcc -p "你好"` 错误体：`…更新该环境变量后重启 jcchub（或结束 Hub 让 jcc 自动拉起）…` |
| 中文供应商文案 + 可用供应商列表 | Hub 401/凭据提示 | ✅ | ✅ 同一真机输出：`供应商 'deepseek' 的 API Key 被上游拒绝…` |
| `NonInteractiveExecuteStep` 启动行 | `jcc -p` 输出 | ✅ | ✅ `jcc -p "/status"`：启动行显示「不可用时以 Hub 错误提示为准」，不再承诺 `/login 即生效` |
| `credentialShortHint` + footer 短文案 | TUI 首屏 / 登录门 | ✅ | ✅ 真机 TUI：第一屏无长 SystemNotice，footer 显示 `未登录 · 更新 DEEPSEEK_API_KEY 后重启 jcchub`；提交后 ToolResult 显示 `消息未发送：未登录，请先处理下方状态栏提示` |
| `TryGetCredentialAsync` 探测收敛 | TUI 启动 | ✅ | ✅ `NativeTui.Tests` 119 项通过；启动只请求 `/config/default`，模型目录由启动模型拉取负责 |
| 编译 | JoinCode / Engine / Hub / NativeTui.Host | ✅ | ✅ 均 0 警告 0 错误 |

## 5. 未验证与残余风险

- `/model` 在未登录态仍被登录门拦截，用户需先 `/login`；本批未改变该策略。
- 未配置任何凭据时的「可用供应商列表」仅编译验证：本机始终有 `DEEPSEEK_API_KEY`（虽然 401），无法走到 `configuredCount == 0` 的分支。
- `/v1/models` 仍不逐项标注无凭据供应商（TASK213 §5 遗留，P2）。
- Anthropic 401 包装仍仅编译验证（本机无 Anthropic Key）。