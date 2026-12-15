# TASK249-真实用户走查第二十一批-斜杠命令体验补全（无真实凭据 MockServer 真机）

- 状态：已实现（部分覆盖项未验证，见 §4）
- 前置：TASK214（斜杠命令体验专项走查）已合入；本批在无真实 API Key 条件下用 OpenAI MockServer 造流式/补全响应，把 TASK214 遗留的模型回合命令逐项跑通。

## 1. 范围

`/model` 动态模型 ID 补全、`/compact`、`/init`（quick + AI 写入）、`/insights`（基础 / deep / report）、`/ask`、`/goal`（启动 / status / clear）、`/upgrade check`、权限确认对话框（真实工具调用触发）、GUI 宿主（NativeGui.Host）。

## 2. 真机环境（可复现）

- 目标：`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`（不在 PATH）。
- MockServer：`artifacts/bin/OpenAI.MockServer/Debug/net10.0/JoinCode.OpenAI.MockServer.exe --port 9901 --config .xxx/ux-slash/mockserver.json`；另有 9902（`/init` 脚本化 write 工具调用）、9903（权限对话框 bash 工具调用）。
- 隔离 appdata：`.xxx/ux-slash/appdata*`（`JCC_APP_DATA_FOLDER` 指过去），不触碰真实 `~/.jcc`。
- 环境变量：`JCC_ENDPOINT=http://localhost:990x`、`OPENAI_API_KEY=sk-mock-local-only`、`JCC_VENDOR=openai`、`JCC_MODEL_ID=gpt-4o`；走查关掉与本任务无关的干扰项 `JCC_DTOT=0`、`JCC_ROUND_GATE=off`（后者关闭原因见 §4 观察项 3）。
- TUI 逐帧驱动：`python .xxx/ux-tui/tui_drive.py --out .xxx/ux-slash/run-xxx ... --steps "send:/cmd;key:Enter;wait:9000;dump:frame"`。

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|---|---|---|---|
| 模型清单合并不把「未上报上下文窗口」写成 0 | `ModelListMerger.BuildFromRemote/SupplementLocal` → `ContextWindowResolver` | `ModelInfo.DefaultContextWindow`（200K，与未知模型同值）+ 两处合并回落；显式配置 0 仍强校验报错 | 修复前：MockServer 的 `/models` 不带 `context_length`，`models.yml` 落 0，第二回合抛 `CFG001 contextWindow 配置无效（0）` 并退出（`-p hello` 实测）；修复后：`models.yml contextWindow: 200000`，回合正常；已被旧版本写坏的 appdata 下一次启动自愈 |
| `/init` 项目级路径固定 `.jcc` | `InitCommand.RulesRelativePath/projectJccDir` + `ProjectRulesLoader` 两条扫描路径 + `MemoryFreshnessNote` | 改用 `AppDataConstants.Paths.ProjectConfigFolderName`；删除无人消费且必然失败的 `project.directory/initialized` 伪注册；骨架提示改用真实文件名 `settings.yml` | 修复前：`/init quick` 打印 `✓ 创建 D:/project/w3/.xxx/ux-slash/appdata/rules/project_rules.md`，项目目录 0 文件；修复后 `.xxx/ux-slash/proj2` 生成 `.jcc/rules/project_rules.md`、`.jcc/settings.yml`、`.jcc/current/`；AI 模式在 `proj3` 由 MockServer 脚本化 `write` 工具调用真机落盘并回显「项目规则已生成」 |
| 美学分析器线性时间匹配 | `MultiFieldAnalyzer` → `ToolAestheticMiddleware` | `RegexOptions.NonBacktracking`，Warning 只记结论、栈留 Debug | 修复前 `/init` 输出 `warn: McpToolRegistry.ToolAestheticMiddleware … RegexMatchTimeoutException` 整段栈；修复后同一路径无该输出 |
| `/insights`、`/insights deep` 打印模型结果 | `InsightsCommand.AiInsightsAsync/DeepInsightsAsync` | 拿到 `SendMessageAsync` 返回值后 `TerminalHelper.WriteLine(result)`，空值才走告警 | 修复前 TUI（`run-insights3/04`）只有「正在分析会话数据…／正在生成会话洞察…」两行，正文丢失；修复后 `run-insights4/04` 出现模型正文，`run-insights5/08` deep 同样出正文；`/insights report` 生成 `usage-data/report.html`（375B）并打印统计 |
| 注入提示只出现一次 | `ChatService.SendMessageAsync` | 去掉与 `PreChatMiddleware` Content 事件重复的拼接 | 修复前 pipe `/insights` 输出两条相同 `[系统提示: 检测到 'change' 关键词…]`；修复后一条 |
| `/goal status` 只读 | `GoalCommand`（引擎/Registry 两条路径） | 新增 `status`/`show` 子命令（Usage、ArgumentHint、Enum 同步） | 修复前 `/goal status` 被当成初始提示直接 `StartAsync`（真机打印「◎ /goal 已启动 ID: goal_0001…」并伴随 `AgentWorktreeService` 异常）；修复后输出「当前没有活跃目标」；TUI `run-goal/08` 显示 `◎ /goal 运行中` 状态详情，`/goal clear` 回「目标已清除」 |
| 权限确认对话框真实链路 | 引擎 `bash` 工具 → `TuiPermissionBridge` → `PermissionCoordinator` → 三档对话框 | 本批无改动（TASK220 已修），本批补真实工具触发验收 | `run-perm2`：对话弹出 `Tool use / Bash / 工具 'bash' 可能执行危险操作…` 三档选项 + 「Booping… (bash 剩余 111s)」，Enter 允许后工具执行输出 `perm-dialog-ok` 并接续模型最终回复；`run-perm3`：Esc 拒绝后工具结果 `Error: 用户拒绝工具执行: bash`，回合正常收尾 |
| `/model` 动态模型 ID 补全 | `ModelPickerAssembly.LoadModelArgumentValues` → `ReplShell.ApplyPickerHints` | TASK214 已实现，本批补真机证据 | `run-model-arg/07` 输入 `/model ` + Tab 后候选为 `default, info, gpt-4o, gpt-4o-mini, o3-mock`（即 MockServer 动态清单，而非写死值） |

## 4. 未验证与残余（不含糊，逐条列出）

1. **GUI 宿主（NativeGui.Host）交互未验证（BLOCKED）**：原生窗口能启动（`appdata-gui/dumps/startup_timing.log`：`[DSH-WEB] listening http://127.0.0.1:63972/`、`window created`），但停在工作区选择阶段（`directory pick result=<cancelled>`），原生文件夹选择框无法用自动化稳定点击；按用户要求不再用内置浏览器充当 GUI 验收手段。GUI 共享层的本批改动（`ChatService` 去重、`InsightsCommand` 打印）由非 GUI 单测覆盖（`Composition.Tests` 18 绿、`Brain.Context.Tests` 979 绿），**GUI 渲染/权限对话框仍未验证**。
2. `/goal` 自主回合的内容在主界面不可见：GoalSpec 收集回合跑在子代理（`sessions/<id>/subagents/agent-*/transcript.jsonl`），TUI 只显示「运行中」与轮数/Token。用户看不到 AI 的提问，等于收集式目标难以交互。属架构层缺流式回传，本批未动（记为新观察项）。
3. `/goal` 在一次性进程里启动会打 `AgentWorktreeService … ObjectDisposedException`（进程退出与 worktree 创建竞争）。TUI 常驻进程未复现，未定位根因，未修。
4. 命令内部提示词会触达关键词注入：`/insights` 的英文 prompt（`Code changes`）命中 `change`，注入 `StructuredTaskWorkflow` 并向用户显示 `[系统提示: 检测到 …]`。是否让命令内部提示词跳过关键词注入需要 `ChatMiddlewareContext` 新增来源标记，本批未改。
5. `/upgrade` 只验证了「无更新源」分支（本机未配置更新源）；`download/apply` 与「有新版本」分支未真机验证。
6. `/ask` 在 TUI 走 `ClarifyModeEngine` 装饰器（不经过 CLI 命令），功能可用但**没有** CLI 侧那个「╔══ 需求澄清模式 ══╗」横幅，模式感弱（P3 观察项，未改）。
7. 权限对话框文案中英混排（`Do you want to proceed?` / `1. Yes …` 来自引擎英文提示，按钮区中文提示为 TUI 自带），未统一（P3）。

## 5. 回归测试

- `Guard.Config.Tests`：23 绿（新增「远程未上报窗口回落保守默认」「两侧都缺窗口时修正旧 0」）。
- `Host.Tests`：`InitCommandTests` 11 绿（新增「隔离 appdata 绝对路径时项目文件仍落项目」）、`GoalCommand*` 2 绿（新增「status 不启动新目标」）。
- `Composition.Tests`：`InsightsCommandTest` 18 绿（新增「deep 打印模型正文」）。
- `Brain.Context.Tests`：979 绿（`ChatService` 去重后全量）。

<!-- 🤖 Auto Decision:
决策: ①"未知上下文窗口"统一回落 200K 且不写 0；②项目级路径一律用 ProjectConfigFolderName(.jcc)；③命令拿到模型结果必须自己打印；④/goal 增加 status 只读子命令。
原因: 真机（MockServer + 隔离 appdata）暴露四个 P1/P2：CFG001 崩溃、/init 写进用户目录、/insights 丢正文、/goal status 误启动目标；均是用户一眼可见、且机器生成配置导致用户无法自救的类型。
替代方案: ①在 ContextWindowResolver 把 0 当未知（否决：TASK061 要求显式 0 报错，会让用户手写错误静默通过）；②保留 project.directory 伪注册（否决：schema 无此键，回读必然不一致且无人消费）；③让 ChatService 流式自己渲染（否决：命令宿主无渲染器，且会把结果写进会话历史）；④/goal status 提示用户改用无参形态（否决：用户肌肉记忆就是 status，误启动还要建 worktree）。
验证: 见 §3 验收表与 §5；每项修复均「编译 → 真机复现/验收 → 本地提交」。
-->
