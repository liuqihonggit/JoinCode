# TASK213 真实用户走查第九批（Hub 凭据真实性与 401 链路）

- 状态：已完成（2026-12-12）
- 走查面：Hub 模式的**登录态/凭据状态/模型选择/401 错误提示**链路；接 [TASK212](./TASK212-真实用户走查第八批-真实环境下的错误与身份链路.md) §5 遗留的「Hub loggedIn 只表示有 Key」。
- 起点基线：`85c407c9f`（TASK195 文档提交后）；工作区包含 TASK212 之后未提交的 TUI 裸 `@` 补全修复与 Hub 401 包装初稿，本批接手后补齐并验收。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口、无复现不修、一次一个根因、P0→P3 排序、不删文件、不自动 pull。

## 1. 环境真值（2026-12-12 重新抓取，不沿用上一批结论）

| 项 | 真机状态 |
|----|----------|
| `~/.jcc/auth.yml` | 五个供应商键均为空值（61 B） |
| 供应商环境变量 | `DEEPSEEK_API_KEY` 在 User + Process 作用域有值（35 字符）；OPENAI/ANTHROPIC 为空 |
| Hub `/health` | `{"status":"ok","agents":0,"providers":6}` |
| Hub `/config/default`（修复前） | `loggedIn=true`、`currentProfile=deepseek`、6 个 vendor |
| Hub `/v1/models` | 56 个模型（openai 18 / anthropic 11 / deepseek 2 / agnes 10 / sensenova 8 / zhipu 7） |
| 真实请求 | `POST /v1/chat/completions` → HTTP 401，上游原文 `Authentication Fails, Your api key: ****5856 is invalid` |
| TUI 修复前 | banner `deepseek/deepseek-v4-pro`、footer 未提示，`/status` 的「API密钥」显示绿色「由本机 Hub 管理」 |

关键事实：**「有 Key」≠「Key 能用」**。`loggedIn` 原先只看 `HasAnyConfiguredApiKey()`；唯一 Key 来自环境变量且被上游 401 时，Hub 仍报已登录、TUI 登录门仍放行，用户每次提问都撞 401。

## 2. 问题台账

| # | 真实输入 / 预期 | 修复前实际（真机证据） | 级别 | 处置 |
|---|-----------------|------------------------|------|------|
| 1 | Key 被上游拒绝时，错误要能读到供应商与下一步 | Hub 原样透传 `Authentication Fails, Your api key: ****5856 is invalid`；没有供应商名、没有下一步 | P0（关键信息不可达） | 已修 §3-1 |
| 2 | `/login` 应是真正有效的下一步 | Key 来自环境变量 `DEEPSEEK_API_KEY`，`/login` 只写 auth.yml；环境变量优先，登录后仍用旧 Key → 永远 401 | P0（引导成死循环） | 已修 §3-1 |
| 3 | Hub 不能一边说已登录一边每次 401 | `/config/default` 返回 `loggedIn=true`；TUI 登录门放行；`/status` 绿色「由本机 Hub 管理」 | P0（关键信息不可信） | 已修 §3-2 / §3-3 |
| 4 | 当前模型应与 Hub 实际选择一致 | Hub `currentProfile=deepseek`，TUI banner 却是 `openai/gpt-4o-mini`（`/v1/models` 注册表首项被当成当前模型） | P1（同类信息不一致） | 已修 §3-3 |
| 5 | 上游 401 在 Anthropic 协议下也应有同样可读提示 | `ForwardAnthropicAsync` 对 401 仍原样翻译上游错误，没有供应商名/Key 来源 | P1（协议分叉） | 已修 §3-1 |
| 6 | 模型目录不能把所有目录模型都当成可用 | `/v1/models` 仍列 56 个模型，未标注无凭据供应商；TUI 模型选择器不区分 | P2（可完成但易选错） | 本批记录，未改目录协议；错误提示已兜底 |

## 3. 修复明细

### 3-1 401/403 统一包装，按 Key 来源给下一步

- 新增 `ResolvedApiKey`（Key + 环境变量名）：Hub 解析凭据时保留来源。Key 来自环境变量时提示「更新该环境变量后重启 jcc / jcchub」；来自登录存储时才提示 `/login`。
- OpenAI 兼容路径与 Anthropic 路径共用 `BuildKeyRejectedMessage`：点明供应商、保留上游原句、说明可能失效/欠费/封禁，不再出现「不知道是哪个供应商」。
- 不点名 `auth.yml`：真机 auth.yml 全空，点名文件会把用户引到空文件（延续 TASK212 §3-3）。
- `/login` 成功后若检测到同名环境变量仍存在，输出警告：环境变量优先于登录凭据，避免「登录成功但请求仍失败」的错觉。

### 3-2 Hub 登录态改为「有可用凭据」

- `_rejectedKeys`（供应商 → 被拒 Key 值）在聊天 401/403 与模型列表拉取 401/403 时登记；同一个 Key 值才视为被拒，换 Key 自动解除。
- `GET /config/default` 的 `loggedIn` 改为「至少一个供应商有 Key 且未被拒」，新增 `credentialHint`：无可用凭据时返回可执行原因（含环境变量名）。
- `FetchModelsAsync` 不在模型列表为空时清空配置里的当前模型：否则请求会从「Key 未配置」变成「模型不属于任何供应商」，把用户引向错误方向。

### 3-3 三个界面共用同一真相

- TUI `HubSessionProbe` 读取 `credentialHint`；`SessionInfo` 增加 `LoginHint`，footer 与登录门拦截提示显示真实原因（如「环境变量 DEEPSEEK_API_KEY 被上游拒绝」），不再一律「运行 /login」。
- `/status`、`/doctor` 在 Hub 协议下额外探测 `/config/default`：无可用凭据时显示 warning 色原因；有可用凭据才显示「由本机 Hub 管理」。
- Hub 模式加载 `/config/default` 提前到模型选择之前，使用 `currentProfile` 作为首选供应商；banner 与 `/status` 的供应商/模型不再被 `/v1/models` 首项（openai）冒充。
- 非交互启动行不再写「/login 即生效」：环境变量优先于登录写入，改为「不可用时以 Hub 错误提示为准」。

### 3-4 TUI 裸 `@` 文件补全（接手前未提交的修复）

- `SuppressedToken` 从空串哨兵改为 `null = 未抑制`：裸 `@` 的 token 是空串，原实现刚键入 `@` 就被判为已抑制，真机表现「输入 @ 毫无反应，再打一个字才出列表」。
- 新增 `IsAtTokenSuppressed` 具名判定与回归测试；Esc 抑制同一 token、token 变化后重新建议。

## 4. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| `ResolvedApiKey` 来源解析 + 401/403 包装 | OpenAI / Anthropic 聊天转发 | ✅ | ✅ 新 Hub 请求 `deepseek-v4-pro`：HTTP 401，错误体明确「Provider 'deepseek' … 环境变量 DEEPSEEK_API_KEY … 更新该环境变量后重启」 |
| `/config/default` 的 `loggedIn`/`credentialHint` | TUI 登录门、`/status`、`/doctor`、Hub 配置加载 | ✅ | ✅ 新 Hub：`loggedIn=false`，`credentialHint=凭据已被上游拒绝：deepseek（环境变量 DEEPSEEK_API_KEY）…` |
| `HubSessionProbe` / `SessionInfo.LoginHint` / footer | TUI 启动与提交拦截 | ✅ | ✅ TUI 首屏 row4/row9 显示真实原因；提交「你好」被登录门拦截并显示同一原因 |
| `/status`、`/doctor` Hub 探测 | 状态面板 | ✅ | ✅ TUI `/status`：供应商 deepseek / 模型 deepseek-v4-flash / API密钥 warning；`jcc -p "/doctor"` 显示同一 warning |
| `NonInteractiveExecuteStep` 启动行 | `jcc -p` 输出 | ✅ | ✅ `jcc -p "/status"`：启动行显示「不可用时以 Hub 错误提示为准」，不再承诺 `/login 即生效` |
| Hub `currentProfile` 参与模型选择 | banner / `/status` 当前供应商 | ✅ | ✅ TUI banner 从 `openai/gpt-4o-mini` 变为 `deepseek/deepseek-v4-flash` |
| 裸 `@` 补全 | TUI 输入 `@` | ✅ | ✅ `NativeTui.Tests`：`BareAt_ImmediatelyShowsFileSuggestions`、`EscapeSuppressesCurrentToken_NewTokenSuggestsAgain` 通过（102 项相关测试全绿） |
| `_rejectedKeys` 会话内记录 | 401 记忆与换 Key 解除 | ✅ | ✅ Hub 测试 7 项（含 `ConfigDefault_AfterUpstreamRejectsKey_ReportsLoggedOutWithHint`）通过；真机重启后模型列表 401 即触发提示 |

## 5. 未验证与残余风险

- **模型目录未标注可用性**（#6）：`/v1/models` 仍返回 56 个模型，含无 Key 的 openai/anthropic/agnes/sensenova/zhipu。TUI 模型选择器仍可选中，随后请求会被 401 兜底提示。要标注需扩展 `/v1/models` 协议与模型选择器描述链路，本批未做。
- **Anthropic 401 包装仅编译验证**：本机唯一凭据是 deepseek（OpenAI 兼容协议），没有 Anthropic Key，无法真机走通 `ForwardAnthropicAsync` 的 401 分支。
- **`credentialHint` 依赖新 Hub**：旧 Hub 不下发该字段时，客户端回退原「由本机 Hub 管理」/「未登录 · 运行 /login」文案；TUI 需要与 Hub 同版本发布。
- **非交互启动行不展示具体原因**：`NonInteractiveExecuteStep` 只把「/login 即生效」改为「以 Hub 错误提示为准」；具体 `credentialHint` 由紧随其后的请求错误给出，启动行未直接展示环境变量名。
- **Hub agent 注销、权限确认对话框**：TASK212 §5 阻塞项仍在，本批未触碰。

## 6. 下一步建议（按 0201 排序）

1. 无可用凭据时给 `/v1/models` 每个模型增加 `available` 标记，并在 `/model` 选择器标注「无凭据/被拒」——减少选中必然 401 的模型。
2. 把 `credentialHint` 接入 `NonInteractiveExecuteStep` 的启动行（需跨 Slash/CLI 暴露只读探测服务）。
3. 继续 TASK212 遗留的权限确认真机路径（需要一份可用 Key 才能产生真实工具调用）。