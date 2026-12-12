# TASK194 真实用户走查第六批（工作区与参数入口）

- 状态：进行中（2026-12-12）
- 起点基线：`00dca19f9`（#988 合入后的 main，分支 `w2` 与其同步）。
- 规矩继承 [TASK193](./TASK193-真实用户走查第五批.md) §1 与 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口（命令 + stdout/stderr + 退出码）、无复现不修、一次一个根因、三路径复验、P1→P3 排序、不删文件、不自动 pull、不并行提交。
- 本批边界：延续上一批「日常命令」，但转向**工作区 / 参数入口**——`slash_call` 内联参数、`/add-dir`、`/permissions workspace`、`/model`、`/session` 等；不重复 #986–#988 已修项。

## 1. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|------------|------|------|
| 1 | `jcc slash_call "/add-dir D:/project/other"` 该添加该目录 | 命令名在切分内联参数之前就被 `NormalizeNodeName` 取了末段：整串被当成路径，命令变成 `/other` → `未找到斜杠命令: /other` | P2 | 已修：先切内联参数，再归一化命令名 |
| 2 | 同上，参数应当被当作该命令的位置参数 | 原始参数包成 `{"args":"D:/…"}` 后，`[ChatCommandArg(Required=true)]` 的 schema 守卫仍要求 `--path`，报「缺少必填参数」 | P2 | 已修：识别裸文本信封后放行 |
| 3 | `/add-dir`（无参、无额外目录）该给出用法 | 什么都不输出，exit 0，像命令没执行 | P3 | 已修：补空态与用法提示 |
| 4 | `/model`、`/model info`、`/fast` 该说清「没有模型」 | 空模型 id 只挡 null 不挡空串：`=== 模型列表 () ===`、`当前模型: `、`供应商: ` 三处空白；空 vendor 还让列表查不到任何模型 | P2 | 已修：空值显示「未设置」、空 vendor 回退默认供应商、空列表给提示 |
| 5 | `/permissions workspace add <path>` 后应知道作用域；`remove` 空列表该说现状 | add 只说「已添加工作目录」，没说是会话级，新进程 remove 报「目录不在工作区中」像添加失败；空列表也报同一句，像路径写错 | P3 | 已修：add 补作用域与持久化入口，remove 空列表改说「当前没有额外工作目录」 |
| 6 | `/worktree` 该一眼看完 5 个 worktree | 每个条目后无条件空行，5 个目录被拉成十几行，未提交标记也飘在空行里 | P3 | 已修：条目紧凑输出，仅末尾留一个空行接总计 |
| 7 | `/release-notes`、`/upgrade` 让用户「自己去看 GitHub Releases」 | 只说「请访问/请手动访问 GitHub Releases」，不给地址；用户还得自己搜仓库 | P3 | 已修：统一给出 `https://github.com/jcc/JoinCode/releases`（可由 JCC_REPO_OWNER/NAME 覆盖） |
| 8 | `/feedback`、`/bug` 无参或 `--help` | 非交互下打印「请输入您的反馈内容:」就结束，没有任何可输入通道；`/feedback --help` 把 `--help` 当正文存了一份垃圾反馈文件 | P2 | 已修：非交互给用法，`--help`/`-h`/`help` 只打印用法不落盘 |
| 9 | `/clear` 成功（聊天历史已清空） | 紧跟着打印 6 行 `fail: IO.FileOperationService` 堆栈（TaskCanceledException / thinking_store.json），看起来像命令失败 | P2 | 已修：文件写入把取消按正常路径处理，不再打错误栈 |
| 10 | `/init --bad` 该拒绝；`/init`（AI 模式）失败该说原因 | `--bad` 被忽略直接开跑 AI，白等模型调用并注册项目配置；模型无返回时一行不说，只留「项目配置已注册」像成功 | P2 | 已修：未知参数直接拒绝并给用法；AI 无返回时说明原因并指向 `/init quick` |
| 11 | `/status` 与 `/tools` 该说同一件事 | `/status` 写 `MCP工具: 已注册`，`/tools` 同时说「没有注册的工具」；只判注册表非 null，0 个工具也报已注册 | P2 | 已修：`/status` 输出真实工具数量（0 个 / N 个 / 未注册） |
| 12 | `/advisor on` 该被当成开关而不是模型名 | 原样执行 `SetAdvisorModel("on")`，输出「顾问模型: on」+「顾问将审查主模型的工作」，用户以为已启用，实际下次请求才会失败 | P2 | 已修：`on`/`enable` 明确拒绝并给 `/advisor <model-id>` 用法 |
| 13 | `/theme auto extra` 多写的参数该被告知 | 静默忽略多余参数，输出「主题已设置为：自动」，用户以为 `auto extra` 生效 | P3 | 已修：提示「多余参数已忽略」+ 用法，仍按首个参数设置 |

## 2. 修复落点映射

| # | 落点（文件 / 组件） | 说明 |
|---|---------------------|------|
| 1 | `SlashCommandExecutors.ExecuteAsync` | 先按首个空格切出内联参数，再对命令名归一化 |
| 2 | `SlashCommandArgValidator.Validate` | 裸文本信封（仅一个 `args` 字段）跳过 required/enum/type 校验，交给命令自身解析 |
| 3 | `AddDirCommand.ShowCurrentDirectories` | 无额外目录时打印「当前没有额外工作目录」+ 用法 |
| 4 | `ModelCommand` 的 `ShowModelPickerAsync` / `ShowModelInfoAsync` / `GetCurrentProvider`、`FastCommand` | 空/空白模型 id 显示「未设置」；空 vendor 回退默认供应商；空列表打印「该供应商没有可用模型」+ 选择提示 |
| 5 | `PermissionsCommand.AddWorkspaceDirectoryAsync` / `RemoveWorkspaceDirectoryAsync` | add 成功追加作用域与 `--remember` 入口；remove 在空列表时改说现状与用法 |
| 6 | `WorktreeCommand.ListWorktreesAsync` | 去掉每条目后的无条件空行 |
| 7 | `JccEndpointsResolver.ReleasesPageUrl` + `ReleaseNotesCommand` / `UpgradeCommand` | 新增发布页地址常量，两处提示输出可点链接 |
| 8 | `FeedbackCommand.ExecuteAsync` | 非交互空参给用法；`--help`/`-h`/`help` 早退且不写反馈文件 |
| 9 | `FileWriter.WriteAsync` 的 catch | `OperationCanceledException` 原样上抛，不再按「写入失败」记错误日志 |
| 10 | `InitCommand.ExecuteAsync` / `AiDrivenInitAsync` | 未知参数拒绝并给用法；模型无返回时输出原因与 `/init quick` 退路 |
| 11 | `StatusCommand.ExecuteAsync` | 统计 `ToolRegistry.GetAllToolsAsync` 真实数量，替代 `is not null` 的「已注册」 |
| 12 | `AdvisorCommand.ExecuteAsync` | `on`/`enable` 不再当模型 id 写入，改报用法 |
| 13 | `ThemeCommand.ExecuteAsync` | 参数多于 1 个时提示已忽略的多余参数并给用法 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|----------|--------|--------|------------------------|
| 内联参数先切分再归一化 | `jcc slash_call "/add-dir D:/…"`、`"/statusline off"` | ✅ | `/add-dir D:/project/w2/.xxx/ux9/proj` → `已添加工作目录: D:\project\w2\.xxx\ux9\proj (仅本次会话)` exit 0（修复前 `未找到斜杠命令: /proj`）；`/statusline off` → `状态栏: 已禁用` exit 0；`/tasks detail 9999` → `未找到任务: 9999` exit 0 |
| 裸文本信封跳过 schema required | 同上命令的 `{"args":"D:/…"}` 路径 | ✅ | `/add-dir D:/project/w2/.xxx/ux9/proj` 直接添加成功，未再出现「缺少必填参数: --path」；`Host.Tests` 19 项通过（新增 2 个信封用例） |
| `/add-dir` 空态提示 | 无参、无额外目录、工作区服务缺失 | ✅ | `/add-dir` → `当前没有额外工作目录` + `用法: /add-dir <path> [--remember]` exit 0；`Composition.Tests` 14 项通过（新增 2 个空态用例） |
| `/model` 空值不再空白 | `/model`、`/model info`、`/fast`、空 vendor | ✅ | `/model` → `=== 模型列表 (openai) ===` + `（该供应商没有可用模型）` + `当前模型: 未设置` + 选择提示；`/model info` → `供应商: openai`、`主模型: 未设置`；`/fast` → `(当前模型: 未设置)`；`Composition.Tests` 17 项通过（新增 2 个空值用例） |
| `/permissions workspace` 作用域与空态 | add / remove | ✅ | `add D:/project/w2/.xxx/ux9/proj` → `已添加工作目录：…` + `作用域: 仅本次会话；要跨会话保留请用 /add-dir <path> --remember`；随后 `remove` → `当前没有额外工作目录` + `用法: /permissions workspace add <path>`；`Composition.Tests` 28 项通过（新增 2 个用例） |
| `/worktree` 紧凑列表 | 5 个 worktree 的仓库 | ✅ | 输出为 7 行：标题 + 5 条目录（当前项 `*`、有改动项紧随 `[有未提交更改]`）+ 空行 + `总计: 5 个 worktree`（修复前每条之间都有空行） |
| 发布页地址 | `/release-notes`、`/upgrade` | ✅ | `/release-notes` → `请访问发布说明页面: https://github.com/jcc/JoinCode/releases`；`/upgrade` → `请手动访问发布页: https://github.com/jcc/JoinCode/releases`；`Composition.Tests` 23 项通过（Worktree/ReleaseNotes/Upgrade） |
| `/feedback` 空参与 `--help` | `/feedback`、`/feedback --help`、`/bug -h` | ✅ | 三者都输出 `用法: /feedback [反馈内容]` + 示例，不再出现「请输入您的反馈内容:」死提示，也不再生成反馈文件；`Composition.Tests` 6 项通过（新增 2 个用例） |
| `/clear` 不再打错误栈 | `/clear` 连续 3 次 | ✅ | 每次只有 `聊天历史已清空，上下文已释放`，无 `fail:` 堆栈（修复前每次都跟 6 行 TaskCanceledException） |
| `/init` 参数与失败提示 | `/init --bad`、`/init quick` | ✅ | `--bad` → `未知参数: --bad` + `用法: /init [quick]`，不再开跑 AI；`/init quick` → 正常生成骨架与规则文件；`Host.Tests` 10 项通过（新增 1 个未知参数用例） |
| `/status` 工具数一致 | `/status` 与 `/tools` | ✅ | `/status` → `MCP工具:    0 个`，与 `/tools` 的「没有注册的工具」一致；`Composition.Tests` 11 项通过（新增/改写 2 个用例） |
| `/advisor` 开关词 | `/advisor on`、`/advisor`、`/advisor off` | ✅ | `on` → 拒绝 + `用法: /advisor <model-id>（/advisor off 关闭）`；空参仍显示未启用；`off` → `顾问模式：已禁用`；`Composition.Tests` 13 项通过（新增 2 个开关词用例） |
| `/theme` 多余参数 | `/theme auto extra`、`/theme dark` | ✅ | `auto extra` → `多余参数已忽略: extra` + 用法 + `主题已设置为：自动（匹配终端）`；`/theme dark` 行为不变；`Composition.Tests` 15 项通过（新增 1 个用例） |

## 4. 未验证路径与残余风险

- 交互式 TUI 未实操：`/model` 选择器、`/theme` 选择器、`/feedback` 的「请输入」交互分支均走非交互回退，未在真实 TTY 验证。
- `/worktree` 只验证了无 session 明细的仓库；带「智能体/分支/创建时间/[恢复现有]」多行明细的排版未复验。
- `/init` 的 AI 成功路径需要可用模型，本次只验证了拒绝未知参数、`quick` 与「AI 无返回」提示。
- `/clear` 已验证空会话连续三次；真实长对话（大量消息 + 并行后台落盘）下的取消噪声未压测。

## 5. 收尾验收数据（2026-12-12）

- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → 通过 239 个项目。
- `python non_deliverables_tools/scripts/Gen-UserReferenceDocs.py` → 无差异（97 命令 / 35 CLI 参数 / 158 环境变量）。
- 测试：Host.Tests 1552、Composition.Tests 1306、Guard.Config.Tests 1527、Guard.Hooks.Tests 659、Integration.Tests 524（跳过 1）全部通过。
- 本批 13 个提交，逐条对应 §1 的 13 行台账。
