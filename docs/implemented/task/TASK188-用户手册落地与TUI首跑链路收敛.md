# TASK188: 用户手册落地与 TUI 首跑链路收敛

- 状态：已完成
- 日期：2026-12-09
- 前序：TASK185（操作面收敛 99→96 命令、README 3 屏）、TASK187（首跑引导三态 + 裸 /login 选择器）
- 目标：把「用户手册」写成可照做的一页纸，并按手册逐屏真机走查，修掉 TUI（默认形态）首跑断头路。

## 手册（docs/manual.md）

3 屏：① 装（放 PATH，`jcc --version`）② `jcc` → `/login`（选供应商、贴 Key，模型自动选好）③ 说人话。
日常命令 8 条 + 3 个键 + 脚本 4 条 + 出错对照表。配置文件/环境变量不出现在第一页。

## 对标（别人工程的简要引入）

| 工程 | 第一屏结构 | 共性 |
|------|-----------|------|
| Claude Code Quickstart | 装 → 运行 → 登录 → 第一条命令；权限模型压成一个键 | 3 步内开聊；配置文件不上首页 |
| Codex CLI README | 装 → 跑 → 登录；配置单独成页 | 同上 |
| opencode | 运行 → `/connect` 选供应商 | 认证走交互选择器，不要求记供应商名 |
| Crush | 运行 → 内置供应商/模型选择器 | 同上 |
| Gemini CLI | `npx` 运行 → 选认证方式 | 同上 |

结论：手册只保留「装 / 登录 / 说人话」，其余全部下沉到 reference 与 FAQ。

## 真机走查发现的断头路（手册驱动）

| # | 现象（真机证据） | 处置 |
|---|------------------|------|
| 1 | **Hub 模式 TUI 登录门误关**：本地 `Provider.ApiKey` 恒为空（凭据由 Hub 持有），`session_info.LoggedIn=false` → 有 Key、聊天都成功了，下一条输入却被「未登录」拦住 | 修：`/config/default` 下发 `loggedIn`（Hub 按 auth.yml/env 判定）；TUI 登录态以它为准 |
| 2 | **/login 登录后必须重启**：登录只写 auth.yml，TUI 不重拉 Hub 模型、不发新的 session_info；横幅仍是「当前模型未设置」，模型选择器为空 | 修：认证命令结束 → `OnAuthStatus` → `AuthStatusChanged` 桥事件 → 宿主重拉模型、自动选模型、刷新 session_info |
| 3 | 横幅显示 `hub/当前模型未设置`（hub 是内部协议名） | 修：`BuildSessionInfoEvent` 隐藏 hub 供应商前缀 |
| 4 | `-p` 横幅写 `API Key: 未配置`，但对话实际成功（Hub 持有凭据） | 修：Hub 模式改为「凭据与端点由本机 Hub 管理」 |
| 5 | 首跑没有步骤说明（只有 footer 状态「未登录」）；手册承诺的信任问答在 TUI 不存在 | 修：未登录时输出一条「首次使用：输入 /login …」系统旁白；手册与 README 删除不存在的信任步骤与 `--trust` |
| 6 | `--trust` 在两个主路径均未强制（`-p` 管线无 WorkspaceTrustStep，TUI 不检查），README 却教用户加 | 修（文档）：README/手册删除 `--trust`；代码侧信任门留待安全专题，不在本轮删除 |
| 7 | `/login` 列表只有裸供应商名，新手不知道 `azure/agnes/sensenova` 还要 Endpoint | 修：列表标注「（内置端点）/（需自备 Endpoint）」 |

## 变更面

- `modules/services/hub/server`：`HubConfigDefaultResponse.LoggedIn` + `/config/default` 下发。
- `modules/abstractions/abstractions_configuration`：客户端 DTO 增 `LoggedIn`。
- `modules/apps/engine/app/builder`：`SelectHubModel` / `ApplyHubModelsToConfigLoader` 公开（启动与登录后刷新共用同一选择规则）。
- `modules/apps/engine/commands/slash/SlashCommandRunner`：接收当前回合 `IEventConsumer`（认证命令上报 OnAuthStatus 的通道）。
- `native_tui`：`BridgeEvent.AuthStatusChanged` + 驱动回调 + ReplShellOptions.OnAuthSettled。
- `modules/apps/native_tui_host`：`HubSessionProbe`、登录后刷新（含自动选模型/持久化）、首跑提示、banner 去 hub 前缀。
- `modules/apps/cli`：`-p` 横幅不再误报「API Key 未配置」。
- `modules/composition/slash/guard/auth/LoginCommand`：供应商列表端点标注。
- 文档：`docs/manual.md`（新增）、README Quick Start、docs/README 导航。

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| Hub `/config/default.loggedIn` | `HubSessionProbe` → `session_info.LoggedIn` | ✅ | 真机：真实 Hub + mock 上游（127.0.0.1:18086），验收器首探 `SessionInfo(vendor=,model=,loggedIn=False)`，登录后 `loggedIn=True` |
| 认证结算桥事件 | `LoginCommand.OnAuthStatus` → `InProcessEventConsumer` → 驱动回调 | ✅ | 真机：`event AuthStatusChanged(success=True,err=)`；单测 LoginGate+Driver 76/76、LoginCommand 14/14 |
| 登录后自动刷模型 | `EngineSession.RefreshHubSessionAsync` | ✅ | 真机：`event SessionInfo(vendor=deepseek,model=mock-deepseek,loggedIn=True)` + `event SystemNotice(登录成功：deepseek / mock-deepseek —— 直接输入问题开始)` + `catalog models: mock-deepseek`；对话 `assistant: 你好，我是 mock。`；单测 EngineSessionTests 11/11（含 Hub 登录态覆盖/横幅去 hub） |
| 首跑提示 / banner 去 hub / `-p` 横幅 | TUI 首屏、`-p` 输出 | ✅ | 真机 TUI 渲染日志：横幅 `jccv1.0.0`（无 hub/），首屏出现「首次使用：输入 /login …」；`-p` 原样输出 `供应商: deepseek \| 模型: mock-deepseek \| 流式: 是` / `凭据与端点由本机 Hub 管理（~/.jcc/auth.yml，/login 即生效）` / `你好，我是 mock。` |
| 手册与 README | `docs/manual.md`、README | ✅ | 按手册逐条对照真机走查（上 6 行即走查产物）；`--trust`/信任步骤已从手册与 README 删除 |

## 收尾验证（2026-12-09）

- 全仓编译 `Build-AllDomains.ps1`：generators / JoinCode.slnx / native_tui / native_gui 全部 True（退出码 0）。
- 测试：Hub.Tests 62/62、NativeTui.Tests 3448/3448、NativeTui.Host.Tests 191/191，零失败。
