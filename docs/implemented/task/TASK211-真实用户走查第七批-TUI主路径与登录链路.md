# TASK211 真实用户走查第七批（TUI 主路径与登录链路）

- 状态：已完成（2026-12-12）
- 走查面：交互式 TUI（ADR 0149 默认宿主）——上一批 [TASK193](./TASK193-真实用户走查第五批.md) §5 明确「交互式 TUI 与 GUI 未在本批实操」，本轮补齐 TUI 侧。
- 起点基线：`36543b30a`（#989 多模型聊天室合入后）。本轮 4 个提交，每个都经过编译 + 真机复验。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（帧 + 原始字节流 + 进程存活）、无复现不修、一次一个根因、成功/失败/边界三路径复验、P0→P3 排序、不删文件、不自动 pull。

## 1. 走查工具（新增，可复用）

| 工具 | 位置 | 作用 |
|------|------|------|
| TUI 逐帧驱动器 | `.xxx/ux-tui/tui_drive.py`（gitignore 区，未入库） | ConPTY（pywinpty）承载真实 `jcc.exe` + 脚本化发键 + pyte 全量重放 → 每步一帧 txt/png + `stream.bin` 原始流 |

与既有 `native_tui/tool/screenshot/resize_probe/resize_probe.py` 同源原理，两点差异：

1. **支持发键**（`keys:` 步骤）—— 可驱动斜杠命令、补全弹窗、对话框，这是本轮能发现登录链路问题前提；
2. **收尾不强杀** —— `resize_probe` 在沙箱内 `proc.terminate()` 抛 `PermissionError [WinError 5]`，异常发生在写报告之前，导致证据文件全部丢失（本轮首次运行即踩到）。

## 2. 环境条件（必须如实记录，不能用个人配置冒充公共事实）

- Hub 是**本机常驻单例**（`localhost:3457` 在 `EngineApplicationBuilder` 等 5 处硬编码），`JCC_APP_DATA_FOLDER` 只隔离 jcc 侧的 `~/.jcc`，**隔离不掉 Hub**。
- 因此「隔离 appdata」≠「首跑未登录」：首帧就显示 `openai/gpt-4o-mini` 是 Hub 读同一份 `~/.jcc/auth.yml` 的真话，不是 bug。
- 要构造无凭据态，本轮用 `JCC_ENDPOINT=http://127.0.0.1:1` + `JCC_ALLOW_DIRECT_FALLBACK=1` + 隔离 appdata 绕过 Hub；该条件是「端点不可达 + 无本地凭据」，**不等于全新安装**。

## 3. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | 输入 `/login openai` 后应弹出密钥对话框并接受输入 | 界面**完全停摆**：对话框不渲染、键全吞、连 `/exit` 都退不出去。探针：`Submit start thread=13` → `ReadPassword enter thread=4` → `BeginCommandPrompt added msgs=4` → **此后主循环 tick 全停** | P0（任务不可完成） | 已修：回合改线程池执行（见 §4-1） |
| 2 | `/status` 的「API密钥」应与 banner/`/doctor` 同一事实 | banner 显示 `openai/gpt-4o-mini`、请求走 Hub，`/status` 却用告警色报 `未配置`；`/doctor` 同一时刻说「凭据与端点由本机 Hub 管理」 | P1（关键信息不可信 / 同类入口不一致） | 已修：抽出 `CredentialStatus` 单一判定（§4-2） |
| 3 | 未登录时 `/status` 该能跑（诊断就是卡住的人第一步） | 被登录门吞掉，只回 `未登录 · 请在 auth.yml 配置有效 API key 或运行 /login 后重试` | P1（诊断不可达） | 已修：`IsAvailableWithoutLogin`（§4-3） |
| 4 | `/login` 里按 ESC 取消，应说「已取消」 | 报 `API Key 不能为空` + `非交互模式无法输入密钥…`（这是交互式 TUI，且刚好弹过输入框） | P2（表述错误 / 状态误导） | 已修：取消与空提交分家 + 输入通道只看回调（§4-4） |
| 5 | 首跑应无日志串进界面 | 自动拉起 Hub 时 `[HUB] AgentHubServer 已启动 — http://localhost:3457` 曾出现视口首行，banner 被顶到第 1 行 | P3 | 待观察（仅首跑一帧，未稳定复现，按 0201「无稳定复现不改代码」记录） |

### 排除项（先当成缺陷，核实后不成立 —— 记录以防下一批重复误判）

| 现象 | 核实结论 |
|------|----------|
| `/help` 只显示最后几类（社交/法律/其他），头部命令看不见 | pyte 无 scrollback 的**采集局限**；页脚 PageUp 语义是「光标行首」（对齐基准非全屏映射），不是回看。真实终端里内容在滚动缓冲区中。非缺陷。 |
| 首帧 `jcc v0.0.0 / 当前模型未设置` 紧接 `v1.0.0 / openai/gpt-4o-mini` | 启动骨架帧 → `session_info` 换真值，两步都是真话。非缺陷。 |
| `~/.jcc/auth.yml` 路径打印成 `C:\Users\x\.xxx/ux-tui/appdata\auth.yml`（斜杠混用） | 来自本轮自设的 `JCC_APP_DATA_FOLDER`（含正斜杠），真实环境是 `~/.jcc/auth.yml`。非缺陷。 |

## 4. 修复落点映射

| # | 落点 | 说明 |
|---|------|------|
| 1 | `EngineTurnClient.HandleSubmit` | 回合不再在 Actor 线程内联执行，改 `Task.Run`。此前 Actor 内联跑斜杠命令 → 命令体同步等对话框 → Actor 永远不 `TrySetResult` → `Post` 的同步等待把 UI 主循环一起锁死。与 [ADR 0142](../adr/interaction/0142-async-permission-confirmation-handler.md) 同一条结论：同步确认不得落在 UI/Actor 线程 |
| 2 | `CredentialStatus`（新增，`compliance/slash/guard/auth/`）+ `StatusCommand` + `DoctorCommand` | 判定顺序对齐请求路径：Hub 协议 → 本地 ApiKey/环境变量 → 都无才「未配置（运行 /login）」。两处入口共用同一判定，删掉各自的特例分支 |
| 3 | `StatusCommand` / `DoctorCommand` 的 `[ChatCommand]` | 加 `IsAvailableWithoutLogin = true`（只读本地诊断，不需要凭据）。生成器随之刷新，`--no-incremental` 重建 |
| 4 | `LoginCommand.LoginWithApiKeyAsync` | `ReadPassword is null`（无输入通道）与返回 `null`（用户取消）分家；不再用 `TestEnvironmentDetector.IsNonInteractive` 判断通道 —— TUI 恒置 `ForceNonInteractive=true`，据此判断必谎报 |

## 5. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| 回合不在 Actor 线程内联执行 | `EngineTurnClient.Submit` → 所有斜杠命令 | ✅ | 修前（探针落盘）：`14:43:26.700 Submit start thread=13` / `14:43:27.574 ReadPassword enter thread=4` / `BeginCommandPrompt added msgs=4`，其后 tick 全停；修后同一入口帧：`Command` / `请输入 openai API Key:` / `❯` / `Esc to cancel`，输入 `sk-abcdef123456` 显示 `***************`，ESC 后回到 `> *` 正常输入，随后 `/status` 正常出面板；`NativeTui.Host.Tests` 191 passed |
| 凭据真相单一判定 | `/status`、`/doctor` | ✅ | TUI（Hub 托管）：`API密钥:    由本机 Hub 管理（auth.yml）`（修前为 `未配置`，告警色）；无凭据态：`未配置（运行 /login）`；`StatusCommandTest` 12 passed（新增 Hub / 本地 Key 两例） |
| 诊断命令免登录可达 | 未登录 TUI 里的 `/status`、`/doctor` | ✅ | 无凭据态 TUI：`/status` 输出完整面板，含 `供应商: -`、`当前模型: -`、`API密钥: 未配置（运行 /login）`（修前只回 `未登录 · …` 一句） |
| 取消与无通道分家 | `/login`（TUI ESC；脚本无通道） | ✅ | TUI ESC：`● === 登录到 openai ===` + `已取消登录`（修前为 `API Key 不能为空` + `非交互模式无法输入密钥…`）；无通道路径保持给 `auth.yml` 位置与格式，文案改为「当前宿主没有密钥输入通道」；`LoginCommandTest`/`StatusCommandTest`/`DoctorCommandTest` 共 34 passed |

## 6. 未验证路径与残余风险

- **GUI（NativeGui.Host）未走查**：本轮只覆盖 TUI；GUI 的同类同步交互是否有同一死锁待单独验证（`Post` 同步等待是 TUI 宿主侧实现，GUI 走 WebView2 回调，风险面不同但不能假定安全）。
- **权限确认对话框（`PermissionRequestItem`）未在本轮实操**：需 `--permission-mode ask` + 真实工具调用，会消耗模型额度，未做。
- **`/model` 选择器、`@` 文件补全、粘贴桶、消息导航**未逐项走查。
- **长输出回看**：本轮只能证明 pyte 侧裁切，真实终端滚动缓冲区行为未量化（无稳定判定手段）。
- **多模型聊天室 `/room`**：仅验到空态两步引导（`/room init` / `/room new` 文案清晰），未进会议。
- 首跑自动拉起 Hub 的 `[HUB]` 启动行偶发进视口（P3），未修。

## 7. 下一批待办（按 0201 排序）

1. 权限确认对话框真机闭环（P0 候选：确认路径同样依赖同步交互，需验证是否被同一根因覆盖）。
2. GUI 侧登录/确认链路对照走查（P1）。
3. `/room` 会议全链路（P1：新功能零走查）。
4. 首跑 Hub 启动行落屏治理（P3）。
