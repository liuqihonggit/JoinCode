# TASK222 真实用户走查第十八批 — 配置落盘、项目路径与命令边界

- 走查面：`jcc -p` 真实非交互入口 + `slash_call` 仅作辅助；以“用户看到的成功是否真的成功”为主线。
- 起点基线：`origin/main = 0adbf21bd`（#1008 已合入），`w2` 从主干展开。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真机、无复现不修、一次一个根因、P0→P3 排序、不删文件、不自动 pull，攒批提 PR。

## 1. 优先级与结论

| 优先级 | 问题 | 用户感受 | 结论 |
|--------|------|----------|------|
| P0 | `/advisor <model>` 显示设置成功，实际写不进 `settings.yml`，并打“回读不一致”warning | 配了顾问模型，重启就丢 | 已修：补 `CurrentSettings.advisorModel` 与 `advisor.model` 注册 |
| P1 | `JCC_APP_DATA_FOLDER` 设为绝对路径时，项目 `.jcc` 被拼到用户数据目录 | `/memory` 的“项目记忆”指向数据目录；worktree 本地设置路径跟着错 | 已修：项目目录名固定 `.jcc`，与数据根解耦 |
| P1 | `/goal clear extra`、`/goal off extra` 仍会清除目标 | 拼错参数也可能清掉目标 | 已修：生命周期子命令拒绝额外参数 |
| P2 | `/diff files` 在非 Git 目录报“工作区干净” | 以为没有改动，实际目录不受 Git 管理 | 已修：先探测 `rev-parse --is-inside-work-tree` |
| P2 | `/code-index` 在非 Git 目录打印“构建完成 0 文件” | 以为索引建好了，实际空索引 | 已修：空结果改为“未生成代码索引” |
| P2 | `/assistant status`、`/voice status` 是 Usage 声明的动作，却先报“未知参数” | 按帮助操作反而被拒 | 已修：status 走干净查询路径 |
| P2 | `/login openai --oauth2` 等拼错旗标被忽略，可能改走 API Key 登录 | 可能覆盖既有凭据 | 已修：未知旗标拒绝 |
| P3 | `/status extra`、`/files extra`、`/doctor extra` 等无参命令静默忽略参数 | 以为参数生效 | 已修：统一拒绝并给出用法 |
| P3 | `/trust remove /other/path` 只打印顶层用法，路径被忽略 | 以为移除了指定目录 | 已修：明确“只操作当前工作区” |
| P3 | `/diff files extra` 在 Git 仓库内静默按 files 执行 | 以为过滤条件生效 | 已修：拒绝多余参数 |
| P3 | `/advisor` 没有模型清单时仍接受任意模型且不提示 | 拼错模型也显示成功 | 已修：保存前告知“无法校验” |

## 2. 任务清单

1. [x] 真实入口复现 `/advisor` 写配置不落盘，补字段与注册，真机回读。
2. [x] 复现绝对 `JCC_APP_DATA_FOLDER` 下 `/memory` 项目记忆指向数据目录，修正项目目录名并真机复验。
3. [x] 复现 `/goal clear extra` 仍清除目标，补生命周期参数校验并加回归用例。
4. [x] 修 `/diff` 非 Git 假“工作区干净”、`/diff` 多余参数。
5. [x] 修 `/code-index` 空索引假成功。
6. [x] 修 `/assistant status` / `/voice status` 与 Usage 不一致。
7. [x] 修 `/login` 未知旗标静默回退。
8. [x] 统一无参信息命令参数边界，补 `/trust` 作用域说明。
9. [x] 修新增输出捕获测试的全局态竞态，Host 全量稳定通过。
10. [x] 全域构建、工具/命令策略、参考文档生成门禁全绿，提 PR。

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|----------|--------|--------|----------------|
| `advisor.model` 注册到 `ConfigKeyRegistry`，`CurrentSettings` 增 `AdvisorModel` | `AdvisorService.ConfigKey` → `ConfigurationService.SetAsync` 回读 | 键类型 string、路径 `current.advisorModel`；`ConfigKeyRegistryTests` 断言路径 | `jcc -p '/advisor gpt-4o'` 无“回读不一致”；`/config get advisor.model` 读回 `gpt-4o`；再设 `claude-3` 后短进程立即可读 |
| `ProjectConfigFolderName` 固定 `.jcc`，`LocalSettingsRelativePath` 同步 | `/memory`、worktree 本地设置、项目级配置发现 | 新增 `AppDataPathsTests`：绝对数据根下项目目录仍为 `.jcc` | 绝对 `JCC_APP_DATA_FOLDER` 下 `/memory`：项目记忆为 `~/AppData/Local/Temp/jcc-nongit-probe/.jcc/rules/project_rules.md`，用户记忆仍在数据根 |
| 目标生命周期参数守卫 `HasExtraLifecycleArgs` | `GoalCommand` 两套执行路径（GoalEngine / GoalRegistry） | clear/pause/resume/off 带额外参数时提示用法且不执行 | `/goal clear extra`、`/goal off extra`、`/goal pause extra`、`/goal resume extra` 均只输出 `未知参数: extra。用法: /goal ...` |
| `/diff` 仓库探测 + 参数守卫 | `DiffCommand` 所有 files/cached/staged/interactive 分支 | 非 Git 先提示；多余参数在探测前拒绝 | 非 Git 临时目录 `/diff files` → “当前目录不是 Git 仓库或工作区”；w2 内 `/diff files extra` → “未知参数: extra。用法: /diff [files|cached]”；`/diff files` 正常列出改动 |
| `/code-index` 空统计分支 | `CodeIndexCommand` 非交互与后台两条路径 | `FileCount == 0` 时输出“未生成代码索引”并保留原因 | 非 Git 临时目录 `/code-index` → “未生成代码索引：当前目录不是 Git 仓库，或没有可索引的源码。” |
| `ToggleCommandBase` 子类 status 查询放行 | `/assistant`、`/voice` | `OnDefaultAsync` 识别 `status`，不再走未知参数 | `/assistant status` → “长期助手模式：状态：已停用”；`/voice status` → “语音服务状态”；`bogus` 仍提示未知参数 |
| `/login` 只接受 provider 与 `--oauth`/`-o` | `LoginCommand` 参数解析 | 未知旗标在解析供应商前拒绝 | `/login openai extra`、`/login openai --oauth2`、`/login openai --oauth extra` 均输出 `未知参数`，不再进入登录流程 |
| 无参命令统一 `RejectUnexpectedArguments` | `/status`、`/version`、`/usage`、`/context`、`/summary`、`/files`、`/doctor`、`/history` | 提示 `未知参数: ...。用法: ...（不接受参数）` 后立即返回 | 8 条命令带 `extra` 全部只输出用法；无参路径 `/status`、`/version`、`/files`、`/history` 正常。`/heapdump` 保留既有“忽略参数、始终渲染诊断”的测试契约 |
| `/trust` 子命令作用域守卫 | `TrustCommand` 所有子命令 | 额外参数提示“只操作当前工作区”，不调用 `Untrust` | `/trust remove other-project`、`/trust add other-project` 均拒绝；`/trust`、`/trust list` 正常 |
| `/advisor` 空模型清单警告 | `AdvisorCommand` 空清单分支 | 仍允许保存自定义模型，但明确“无法校验”并提示 `/model` | `/advisor bogus` → “当前没有可用模型清单，无法校验顾问模型 bogus；已保存。” |
| 输出捕获测试归入 `ConsoleOutput` collection | 6 个新/改测试类 | 进程级 `TerminalHelper.SetOut` 不再并发切换 | Host 全量连续两次 1564/1564 通过（修复前首次并行出现 112 项失败，重跑仅 1 项，确认竞态） |

### 门禁结果

- `pwsh -NoProfile -File non_deliverables_tools/scripts/Build-AllDomains.ps1 -Full`：239 个项目通过，02:31.97。
- `Verify-ToolNodes.ps1`：13 组 / 636 个工具，声明与现实一致。
- `Verify-ToolExecutionPolicy.py`：node.yaml 与执行语义注册表一致（control=228/sync=93/bounded=260/backend=55）。
- `Verify-SlashCommandPolicies.py`：97 命令 / 100 参数通过。
- `Gen-UserReferenceDocs.py`：97 命令 / 35 CLI 参数 / 159 环境变量，无差异（路径说明已随 `docs/reference/config-files.md` 同步）。
- `dotnet test Host.Tests`：1564/1564 连续两次通过。
- `Abs.Core.Tests` 的 `AppDataPathsTests`：29/29；`Guard.Config.Tests` 的 `ConfigKeyRegistryTests`：13/13。

## 4. 提交清单（按根因，按提交顺序）

1. 顾问模型写入 settings 的真实字段。
2. 非 Git 目录不再误报工作区干净。
3. 无参信息命令拒绝多余参数。
4. 顾问模型无法校验时明确告知。
5. 目标生命周期子命令拒绝多余参数。
6. 语音状态查询回归测试（`main` #1009 已先合入实现，本批复用其实现，测试保留）。
7. 助手状态查询回归测试（`main` #1009 已先合入实现，本批复用其实现，测试保留）。
8. 空目录不再假报代码索引构建完成。
9. 登录拒绝未知旗标避免误走 API Key。
10. 信任命令拒绝路径参数并说明作用域。
11. 绝对数据目录不再带偏项目 `.jcc` 路径。
12. 差异范围拒绝多余参数。
13. 文档同步项目配置目录说明。
14. 输出捕获用例串行执行避免全局态竞态。
15. 本走查台账。

> 历史整理：`main` #1009 合入后与第 6、7 项冲突；核对确认 #1009 的 `ToggleActionExtensions.FromValue(args) != ToggleAction.Status` 比本批字面量判断覆盖更全，最终采用主干实现，本批只保留两项回归测试。其余冲突（`LoginCommand`）自动合并后同时保留“未知旗标拒绝”和主干“默认供应商取当前配置”两项改动。

## 5. 未验证与残余

- `/skills list`、`/memory list`、`/tasks list` 仍不支持显式 `list`；它们默认无参即列表，属于下一批可做的别名一致性优化，未在本批扩大范围。
- `/bridge status extra`、`/peers extra` 等低频状态命令仍可能忽略多余参数，未逐条覆盖。
- `/login` 的交互式 provider 选择与 OAuth 流程未做真机端到端（避免写真实凭据）；本批只验证参数边界。
- `/code-index` 正例只确认命令进入构建日志，未等待完整索引统计；空目录反例已完整验证。
- 首次 Host 全量并行出现的 112 项失败是新增测试自身的全局输出竞态，不是产品缺陷；已通过串行集合修复并连续两次全量验证。

<!-- 🤖 Auto Decision:
决策: 项目级 `.jcc` 目录名固定为 `.jcc`，不再复用可能为绝对路径的 AppDataFolder；无参命令统一拒绝多余参数；输出捕获测试统一进 ConsoleOutput collection。
原因: 真实入口复现用户数据根绝对路径时项目记忆被指向数据根；多个命令的 Usage 声明与实际行为不一致，且拼错参数可能触发清除/登录等副作用；测试并行验证暴露全局输出竞态。
替代方案: ①只改 `/memory` 展示而不动路径模型（否决：worktree 本地设置仍有同一根因）；②让 `/advisor` 空清单直接拒绝（否决：会误伤合法的自定义模型）；③新增测试独立 TestOutput 服务（成本高，现有 ConsoleOutput collection 已足够）。
验证: `/advisor` 写后回读；绝对数据根 `/memory`；`/goal clear extra` 不清除；`/diff` 非 Git；`/code-index` 空目录；Host 全量 1564 连续两次；239 项目全量构建与工具/命令/文档门禁全绿。
-->
