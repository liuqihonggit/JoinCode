# TASK415 — Kimi Code 最新 TUI 交互特性对照与补齐

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0241 第十三条 / 第二十五条（UI 变更须真机截图验收）；NASA 规则 JCC9504（新增行为走开关、函数体 ≤60 行）

## 1. 问题边界

- **调研范围**：对比 codex、Claude Code、Kimi Code 三家 AI 编程 CLI 的近期更新，找出对 jcc TUI「人性化、可交互」有增益且尚未具备的能力并实装。
  - **Claude Code**：CHANGELOG 最新仍为 2.1.358（2026-12-24），已在 TASK407 对照覆盖，本轮无新增条目。
  - **Codex**：稳定版最新 0.180.0（0.181 仍在 alpha），TUI 侧无新的可抄特性。
  - **Kimi Code CLI**：2.6.0（2026-11-12）→ 2.12.0（2026-12-30）更新密集，是本轮主要来源（changelog 见 `https://www.kimi.com/code/docs/kimi-code-cli/changelog.html`）。
- **本轮抄的两项**：
  1. **Follow-up Steer（Kimi 2.7.0 `/settings` Follow-up 行为 Steer，2.11.0 ACP 回合内插话）**：忙中回车提交的普通文本不再只能排队等本轮结束，而是即时注入当前运行回合——下一步（iteration）开头发送给模型，同时立即回显为用户消息。jcc 旧实现只有 `QueueBusySubmit` 单向排队。
  2. **Ctrl+C 有选区时复制选区（Kimi 2.6.0 全屏 Ctrl-C 复制选中文本）**：jcc 旧实现 `InputController.HandleRawKeyPress` 对任意键先清选区，Ctrl+C 在有选区时仍会打断/退出；现在存在选区时 Ctrl+C 优先复制并清选区，不打断回合。
- **已具备（无需抄）**：Kimi 2.6 连续工具调用/思考折叠为摘要行（jcc 已有工具折叠与 `ctrl+o` 展开）；2.6 「选中即复制 / Copy on select」对应 jcc 鼠标拖选复制（TASK 既有 `MouseController.CopySelectionIfSettled`）；2.7 `/tasks` 查看运行中 Agent（jcc 已有子代理/任务面板）；2.7 下一提示词预测 → TuiParam 体系外无对应实现，本轮不抄；2.9 全屏模式默认启动（jcc 已有 Inline/全屏双模式）；2.9 鼠标滚轮滚动速度可调（jcc 已有滚轮滚动）。
- **未抄及原因**：
  - **2.9 Ctrl+F / `/find` 会话内查找**：jcc 既有键位 `ctrl+f` 是 Emacs 光标右移，直接绑定冲突，需另设键位与查找 UI，本轮不做（记录备选）。
  - **2.10 `@` 文件补全忽略大小写、优先精确结果、包含被 `.gitignore` 忽略的文件**：jcc 的 `respectGitignore` 语义是「遵守 .gitignore、不索引被忽略文件」，与 Kimi「默认包含忽略文件」相反，属产品语义选择，不跟改；精确优先属补全排序微调，留给文件补全专项。
  - **2.11 `theme = auto` 跟随终端深浅色**：jcc 主题 auto 现为按小时切换，跟随终端需探测终端背景色（OSC 11 查询与超时回退），独立专项。
  - **2.11 工具审批复核（独立模型审核 Bash/MCP 调用）**：属引擎执行策略与成本域，不是 TUI 交互，不在本轮。
  - **2.12 终端界面简体中文 / `/reload-tui` / `/plugins reload`**：jcc 界面本身为中文；重载拆分属命令体系，不在本轮。
  - **2.6 `/settings` 折叠密度、2.10 `/compact` 忙中排期、2.12 全屏加载期保留输入**：属体验细节，留待后续按需。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| Steer 开关 | `ReplShell.FollowUpSteer`（int，默认 **0**），`TuiParams.GetInt` 读取，环境变量 `JCC_TUI_PARAM_REPLSHELL_FOLLOWUPSTEER=1` 可按次开启 | JCC9504 新增行为走开关；默认关保持既有「忙时排队」基准契约与既有单测语义 |
| 忙中回车路由 | `SubmitController` 忙分支：开关开 + 无附件 + 非斜杠命令 + 引擎 `Steer(text)` 返回 true → 立即回显 `UserMessageItem` 并清空输入；否则回落 `QueueBusySubmit` | 斜杠命令（如 `/compact`）与带附件消息不适合注入当前回合；引擎拒收（无运行中回合、未装配邮箱）时不能丢消息，回落排队最稳妥 |
| 注入何时生效 | 引擎在**下一 iteration 开头**把 steer 文本 `AddUserMessage` 进入查询历史，当前进行中的模型请求不打断 | 对齐 Kimi「下一步生效」语义；不打断正在流式输出的请求，避免请求重发与状态错乱 |
| 引擎接口 | `IReplEngine` 新增默认成员 `bool Steer(string text) => false`；`LazyEngine` / `PromptTransparencyEngine` / `CommandPickerEngine` / `ClarifyModeEngine` 全链转发；`BridgeEngine.Steer` → `BridgeClient.Steer` 写 `BridgeRequest.Steer` | 默认 false 让不支持的实现（如 FakeReplEngine 老用例）零改动保持行为；转发链不丢能力 |
| 桥协议 | `BridgeRequest` 新增 `[JsonDerivedType(typeof(Steer), "steer")]` 与 `sealed record Steer(string Text)`；两侧 `BridgeProtocol.SupportedRequestTypes` 同步 `"submit, interrupt, steer, set_permission_mode, stop_task, quit"`；`BridgeServeLoop.DispatchRequest` 新增 `steer` 分支与 `DispatchSteer` | 请求是旁路投递（不开启新回合），`DispatchSteer` 返回 false（无响应帧），错误带 `AckSeq`/`QueryId` |
| 主机侧投递 | `EngineTurnClient.Steer(text)`：文本空 / 邮箱空 / 会话 id 空 → false；否则 `ISteerInputMailbox.Enqueue(sessionId, text)` 返回 true；会话 id 经 `sessionProvider` 实时取 `IChatContextManager.SessionId`，缺省回退 `engine.SessionId` | 会话可能中途切换（/new、/resume），必须实时解析当前会话而非构造期快照 |
| 引擎主代理路径注入 | `SessionController`：`BindMainAgentPorts` 取 `ISteerInputMailbox`，`IterationStartInjector` 与 `HasPendingIterationInput` 纳入 steer 邮箱；`InjectMainAgentIterationInputsAsync` 开头 `DrainAll(_turnSessionId)` 并逐条 `history.AddUserMessage`；`StreamResponseAsync` 记录本轮 `_turnSessionId` | 真机复测发现 TUI 走的主代理路径**绕过 `QueryLoopMiddleware`**（仅中间件路径有 `DrainSteerIntoQueryHistory`），只在中间件侧注入会让 steer 静默丢失；主代理路径必须自己排空 |
| 注入邮箱为空/拒收 | `DispatchSteer` 对空文本报 error「steer 缺少 text 字段，已忽略本次注入。」；`steerInput` 为 null 报 error「引擎未装配轮内注入邮箱（ISteerInputMailbox）…」；TUI 侧 `Steer` 返回 false 时回落排队 | 诊断友好，且不吞用户输入 |
| Ctrl+C 选区复制 | `ReplShell.CtrlCCopySelection`（static readonly，`TuiParams.GetInt("ReplShell.CtrlCCopySelection", 1)`，默认 **1**）；`MouseController.TryCopyCurrentSelection()` 无选区/空白返回 false；`InputController.HandleRawKeyPress` 的选区清理块之前：`Ctrl+C && host.TryCopySelection()` → return（不打断、不清选区以外的状态） | 复制是低风险高频操作且不改打断判定：无选区时 Ctrl+C 仍走原打断/退出；默认开让用户立刻受益，`=0` 可退回旧行为 |
| 文档同步 | `docs/reference/params.md` 由 `Sync-OrgReferenceDocs.py` 重新生成（TUI 参数 100 → 102）；`docs/README.md` implemented task 267 → 268 | 生成物禁止手改；计数与门禁对账 |

## 3. 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ReplShell.FollowUpSteer` / `ReplShell.CtrlCCopySelection` 两个 TuiParam | `ReplShell` 实例属性 / static readonly | ✅ | ✅ `Verify-FeatureFlagCatalog.py` 通过；`docs/reference/params.md` 重新生成含两条（TUI 参数 100→102） |
| `SubmitController` 忙分支 steer 路由 | `ReplShell` 提交主路径 | ✅ | ✅ `SteerSubmitTests` 4 条（受理→Steers+回显+清输入且不 Submit/不排队；拒收→回落排队；关→不调 Steer 排队；`/compact`→不 steer 入队）；真机 `st412-steer-echo2.png` 回车即回显 `pivotB` 且不在排队面板 |
| `IReplEngine.Steer` 默认成员 + 4 个转发引擎 + `BridgeEngine`/`BridgeClient` | TUI 各转发链、桥客户端 | ✅ | ✅ `BridgeProtocolTests.WriteRequest_Steer_CarriesTextField`；`SteerSubmitTests` 全过 |
| `BridgeRequest.Steer` + 两侧 `BridgeProtocol` 派生注册与 `SupportedRequestTypes` | TUI Core ↔ Host ↔ Engine 协议 | ✅ | ✅ `BridgeProtocolTests` 1 条 + `EngineTurnClientTests` 3 条（投递成功、会话切换实时取、缺邮箱/空会话/空文本返回 false） |
| `BridgeServeLoop.DispatchSteer` + `BridgeServeCommand.CreateSteerInput` | `jcc bridge serve` 分派 | ✅ | ✅ `BridgeServeLoopTests` 新增 3 条（投递不开启回合、缺邮箱报诱导性 error、空文本报错不投递）；`BridgeJsonContractTests.Serialize_Steer_CarriesTextField` |
| `EngineTurnClient.Steer` + `EngineSession` 装配 `steerMailbox`/`sessionProvider` | 主机侧连接引擎 | ✅ | ✅ `NativeTui.Host.Tests` 202/202（含新增 3 条） |
| `SessionController` 主代理路径步首排空 steer 输入 | TUI 实际运行的引擎回合路径 | ✅ | ✅ `SessionControllerMainAgentPersistenceTests.MainAgentPath_IterationStart_DrainsSteerInputIntoQueryHistory`（步首 pending true→false、历史含 steer 文本）；真机 mock 日志 3 次请求均含 `user: pivotB` |
| `MouseController.TryCopyCurrentSelection` + `InputController` Ctrl+C 优先复制 | 鼠标选区 + 键盘输入 | ✅ | ✅ `CtrlCSelectionCopyTests` 2 条（拖选后 Ctrl+C→Copies=["hello","hello"]、选区清空、Interrupts=0；再按 Ctrl+C→Interrupts=1；无选区忙时 Ctrl+C→Interrupts=1）；真机拖选难用 SendInput 复现，见 §6 |
| 文档计数与参考页同步 | `docs/README.md`、`docs/reference/params.md` | ✅ | ✅ 本文档 + `Sync-OrgReferenceDocs.py --check` 通过 |

## 4. 真机验收记录

环境：`python .xxx\tui_accept.py launch st412 JCC_TUI_PARAM_REPLSHELL_FOLLOWUPSTEER=1` 启动 120×36 独立 **conhost** 窗口的真实 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`，直连本地 `mock_llm.py 34567 rich`（`MOCK_SLOW=7`，让回合持续足够久以在期间敲入插话）；按键用 `.xxx/wt_send.py` 真实 SendInput，截图用 `.xxx/tui_accept.py shot`；mock 请求日志 `.xxx/tui/mock-requests.jsonl`。截图位于 `.xxx/shots/`：

| 场景 | 操作 | 截图与观察结果 |
|---|---|---|
| 开启 FollowUpSteer 启动 | 环境变量 `JCC_TUI_PARAM_REPLSHELL_FOLLOWUPSTEER=1` | `st412-steer-idle2.png`：正常进入输入框占位 `❯ 输入消息…`，footer `全放行 已开启（shift+tab 切换） · esc 打断` |
| 忙中插话即时回显 | 提交 `hello`，约 1.2 秒后键入 `pivotB` 回车 | `st412-steer-echo2.png`：先显示 `> hello`，下方立刻出现用户消息 `> pivotB`（不在排队面板），随后 `✻ 构思中…（思考中）`、footer `esc 打断` |
| 插话进入模型请求 | 等待回合继续（工具调用 + 7 秒 mock 延迟） | `st412-steer-done2.png`：回合正常完成并继续渲染 rich 回复，`pivotB` 未作为新回合重发 |
| mock 请求日志核对 | 解析 `.xxx/tui/mock-requests.jsonl`（`.xxx/check_steer_log.py`） | 共 3 次 `/chat/completions` 请求，**req1/req2/req3 的 messages 均包含 `role=user` 内容 `pivotB`**：`req1 msgs=5 → user pivotB`、`req2 msgs=8 → user pivotB`、`req3 msgs=11 → user pivotB` |

关键屏幕文字摘录：

```
❯ hello
❯ pivotB
✻ 构思中…（思考中）
全放行 已开启（shift+tab 切换） · esc 打断
```

**首轮真机暴露的缺陷（已修）**：首轮只修了 `QueryLoopMiddleware` 侧排空，mock 日志 4 次请求（`mock-requests-run1.jsonl`）均不含 steer 文本——查明 TUI 主代理路径绕过 `QueryLoopMiddleware`，补 `SessionController` 注入后第二轮真机复测通过（见上）。首轮截图留档 `st412-steer-idle.png`、`st412-steer-echo.png`、`st412-steer-done.png`（仅证明回显，不作模型侧证据）。

## 5. 验证记录

- `dotnet test native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj -c Debug --no-restore` 全量 → **3569/3569 通过**（基线 3562 + 新增 7：`SteerSubmitTests` 4、`CtrlCSelectionCopyTests` 2、`BridgeProtocolTests` 1），日志 `.xxx/logs/test-412-tui-2.log`；`CtrlCSelectionCopyTests` 为过 null-forgiving 门禁把 Harness 从 `Shell = null!` 字段赋值改为构造函数注入、`FrontBuffer` 改用 `Assert.NotNull` 后复跑全量 **3569/3569** 通过（`.xxx/logs/test-412-tui-3.log`）。
- `NativeTui.Host.Tests` 全量 → **202/202 通过**（新增 3 条 `EngineTurnClientTests`），日志 `.xxx/logs/test-412-host.log`。
- `Host.Tests` 过滤 `BridgeServeLoopTests|BridgeJsonContractTests|SessionControllerMainAgentPersistenceTests` → **56/56 通过**（52 + 新增 4：BridgeServeLoop 3、BridgeJsonContract 1、SessionControllerMainAgentPersistence 1），日志 `.xxx/logs/test-412-host2.log`。
- 编译：`Build-AllDomains.ps1 -Changed` 通过 7 个项目（用时 00:20.93），日志 `.xxx/logs/build-412-changed-5.log`；测试重构后复编 7 个项目用时 00:23.98（`.xxx/logs/build/20270102-005951-changed.log`）。此前 TUI-only 改动 4 个项目通过 `.xxx/logs/build-412-changed-3.log`。两次失败日志 `build-412-changed-3/4` 系真机 TUI 进程 `jcc.exe` 占用 `artifacts\bin\JoinCode\Debug\net10.0\*.dll`（MSB3021/MSB3027），关闭窗口后重编通过。
- 参考页：`Sync-OrgReferenceDocs.py --check` 通过（`docs/reference/params.md`：TUI 参数 100 → 102，`[OK] 组织层参考页最新`）；`Gen-UserReferenceDocs.py --check` 通过（`[OK] 参考页与源码一致`）。
- 文档计数：`docs/README.md` implemented task 267 → 268。
- 本地全量 CI 门禁并行 54 项 → **54 通过 / 0 红 / 0 超时**（`.xxx/gates_parallel.py`，日志 `.xxx/logs/gates-parallel-412-2.log`），含 `Verify-DocMetadata.py`、`Verify-TaskNumbering.py`、`Verify-FeatureFlagCatalog.py`、`Verify-LineEndings.py`、`Verify-StyleGate.py`、`Verify-NullForgivingBudget.py`（首次跑出 `Verify-NullForgivingBudget.py` 1 红：`CtrlCSelectionCopyTests.cs` 新增 1 处 null-forgiving，重构消除后复跑通过：生产 0 处 / 测试存量 857 处 / 225 文件与基线一致）。

## 6. 未验证与说明

- **Ctrl+C 选区复制真机未验证**：本环境 SendInput 无法可靠完成「鼠标拖选 → 键盘 Ctrl+C」组合（`wt_send.py` 仅键盘注入、无拖选手势），真机验收以源码审查 + `CtrlCSelectionCopyTests` 2 条单测为准；`ReplShell.CtrlCCopySelection` 默认开，无选区时 Ctrl+C 打断/退出行为不变（有单测断言 `Interrupts=1`）。
- **Kimi 未抄项**：见 §1 未抄清单（Ctrl+F 与 Emacs 键位冲突、`@` 补全 respectGitignore 语义相反、主题跟随终端、工具审批复核等）；本轮只做两项高价值交互，其余留作后续备选。
- **FollowUpSteer 默认关**：按 JCC9504 开关原则与既有排队基准契约，`ReplShell.FollowUpSteer` 默认 0；真机验收通过环境变量 `JCC_TUI_PARAM_REPLSHELL_FOLLOWUPSTEER=1` 开启。若要默认开启需另行评估既有 `QueuedSubmitTests` 基准语义。
- Auto Decision 记录：

<!-- 🤖 Auto Decision: FollowUpSteer 默认 0 走 TuiParam 开关，忙中回车仅在开关开且无附件/非斜杠命令/引擎受理时注入当前回合，否则回落排队；原因: 遵守 JCC9504 新增行为走开关并保持既有忙时排队基准契约，斜杠命令与附件不适合注入，引擎拒收时不能丢用户消息；替代方案: 默认开启并改写排队语义（否决，破坏现有 QueuedSubmitTests 基准与用户预期）；验证: SteerSubmitTests 4 条 + 真机 st412-steer-echo2.png + mock 日志 3/3 请求含 pivotB。 -->
<!-- 🤖 Auto Decision: steer 注入点在引擎 iteration 开头消费（QueryLoopMiddleware 与 SessionController 主代理路径各自 DrainAll），而非打断当前请求重发；原因: 对齐 Kimi「下一步生效」语义，避免打断进行中的流式请求；替代方案: 打断当前 LLM 请求并合并文本重发（否决，请求重发成本高且易与工具执行态冲突）；验证: SessionControllerMainAgentPersistenceTests 1 条 + 真机 mock req1-3 均含 user pivotB。 -->
<!-- 🤖 Auto Decision: Ctrl+C 有选区时复制选区走 ReplShell.CtrlCCopySelection（默认 1），在 InputController 选区清理块之前拦截，且仅当 TryCopyCurrentSelection 返回 true 才吞键；原因: 复制为低风险高频操作且不影响无选区时 Ctrl+C 打断/退出；替代方案: 默认关或新增独立快捷键（否决，用户要求抄过来即默认可用）；验证: CtrlCSelectionCopyTests 2 条（有选区 Copies 2 次 Interrupts=0；无选区 Interrupts=1）。 -->
