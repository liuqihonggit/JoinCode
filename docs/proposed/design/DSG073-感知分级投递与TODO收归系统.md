# DSG073 — 感知分级投递、零轮冲突引导与 TODO 收归系统

- 状态：implemented
- 日期：2026-12-21
- 范围：把环境感知收进系统感知层；按 YAML 分类/开关/分级投递（紧急-轮次、一般-TODO轮次或10分钟、定时-间隔，全部结束前收尾）；初始化即检测跨分支冲突并给出预设项；TODO 三件套从 CLI 本地文件实现收回宿主内部
- 关联：[DSG072](DSG072-运行时环境感知与规则通知.md) · [DSG069](DSG069-工具命名统一与Bot-Model提示词隔离及任务归属释放.md) · [DSG068](DSG068-jcc工具三级暴露与MCP-CLI同构设计.md)

## 0. 定稿守则

1. **感知是系统能力，不是某个会话的补丁**：所有主代理、bot、子代理都走 `QueryEngine -> PerceptionSession`，每个查询各自持有环境感知源实例、游标与投递节拍，互不抢消费游标。
2. **单一配置源**：`resources/config/runtime_events.yml` 同时声明分类开关、投递等级与事件规则；代码只解释配置，不另写默认表。
3. **三级投递节拍**：
   - `1-紧急`（`urgent`）：每个迭代步立即投递；
   - `2-一般`（`normal`）：每 `interval_seconds`（默认 600 秒）或 TODO 列表轮次更新时投递；
   - `3-定时`（`timer`）：每 `interval_seconds`（默认 300 秒）投递；
   - 三者都 `flush_on_end: true`：模型准备收尾（无工具调用）时强制把未投递项回灌为必达，要求处理完再结束（受 `PerceptionSession.MaxMustDeliverRounds` 上限保护）。
4. **停用即静默**：分类 `enabled: false` 或规则 `enabled: false` 时，事件不落收件箱、不发邮件、不投递 AI；改 YAML 后重新编译即生效，无需改代码（YAML 为内嵌资源）。
5. **零轮冲突只提示不代做**：初始化（首轮 LLM 调用前）fresh 检测一次 git 跨分支/worktree 重叠，输出结构化冲突卡与预设选项；破坏性命令只作为选项文本，不自动执行、不切分支、不 stash。冲突卡按 `PerceptionSession.MaxEventChars`（默认 240，不抬高全局上限）自适应截断，超长保留闭合标签。
6. **TODO 单一真相源**：`todo_write/todo_list/todo_update` 收回宿主 `mode: host`，统一走 `ITodoService`；CLI 本地 JSON 实现已删除，CLI 只转发宿主；暴露通道仍由 `tool_exposure.yaml` 按 bot 配置（可 YAML 升 mcp）。
7. **先真机后 PR**：每阶段单测 + 构建；关键链路临时仓库/真机进程验证；完成验收回填后提交并创建 PR。

## 1. 用户五问与落实

### 1.1 零轮冲突（初始化即遇到其他分支修改同一文件）

- 位置：`QueryEngine` 装配环境感知源时（每个查询一次）先做一次轻量 `EnvironmentMonitor.Observe(cwd, scanOverlap: false)` 快照比对，再由 `EnvironmentBootstrapProbe` 执行一次 `GitWorktreeOverlapDetector.DetectAsync`（fresh，不依赖节流/快照去重；静态复用检测器、5 秒 TTL 缓存有界且同仓库并发共享在途探测、3 秒超时降级）；若存在重叠，在首轮 `PrepareTurn -> InjectPerceptionAsync` 注入 `<perception>`，早于模型第一次回复。工具调用入口不再触发环境观测/扫描。
- 卡片内容：当前分支、对方分支/worktree、文件列表、是否真实合并冲突、建议预设项：
  - `inspect_diff`（推荐/只读）：给出 `git diff --stat <cur>...<other> -- <paths>`；
  - `inspect_conflict`（存在合并冲突时）：给出 `git merge-tree --write-tree --name-only <cur> <other>` 复查命令；
  - `stash_local`（中风险，不自动执行）：给出仅针对重叠路径的 `git stash push -m jcc-conflict-<ts> -- <paths>`；
  - `continue_guarded`（低风险）：保留现状继续，写前守卫会拒绝覆盖外部改动。
- 同一冲突签名只在该查询首轮出现一次；无冲突不产生任何文本。

### 1.2 每个 bot/子代理怎么收“邮件”

- 收件单位是**查询**：主代理、每个 bot、每个子代理都由 `QueryEngine` 创建独立 `PerceptionSession` 与 `EnvironmentPerceptionSource`；源初始化时以当前事件日志末尾为基线（不重放历史旧事件），之后每个迭代步读取新增事件。因此不存在主会话消费游标后子代理收不到的问题。
- 投递节拍按事件规则的 `delivery` 等级过滤：紧急每步；一般按 10 分钟或 TODO 轮次；定时按间隔；收尾前统一强制收尾。
- 空闲会话不唤醒（没有后台线程/定时器进程）；只有正在运行的查询会在自己的步进点收到。
- 不同 bot 的差异通过后续 profile 级覆盖扩展；当前全局分类开关已可停用任一域。

### 1.3 感知分类与开关

`runtime_events.yml` 版本 2：

- `categories`：`git` / `file` / `system`，每项 `enabled` + `label`；可停用任一域（无生产者的预留分类已删除）。
- `delivery`（DSG074 起 `version: 3`，详见 [DSG074](DSG074-环境推荐与通知状态机.md)）：`urgent` / `normal` / `timer`，声明 `label`、`triggers`（触发原语列表：`every_step` / `round` / `every_commit` / `interval` / `timer`）、`interval_seconds`、`timer_seconds`、`flush_on_end`；不再使用混合 cadence 枚举。
- `rules`：每个事件 kind 声明 `category`、`enabled`、`hint`、`email`、`delivery`、`bootstrap`；唯一行为语义为 `hint`（投递 AI）与 `email`（通知人），冗余的 `action` 字段已删除。默认仅保留 4 条实际事件规则（`git_worktree_overlap` / `file_stale_write` / `git_branch` / `git_commit`）。
- 严格解析 fail-fast：未知分类/等级/trigger、缺字段、时间参数与 trigger 不匹配、`every_step` 混用、类型错误、重复键立即报错；测试锁定默认 YAML。

### 1.4 TODO 从 CLI 收回系统内部

- 事实：CLI `jcc-tool-agent` 的 `todo_*` 是 `mode: local`，直接读写 `.jcc/todo/todos.json`；宿主 `TodoToolHandlers`/`ITodoService` 是另一套内存 DAG，TaskProgressTracker、轮次闸门等系统能力读不到 CLI 写入，且 `EffectiveTools` 不允许 local 工具 YAML 升 mcp。
- 决定：将 `todo_write`、`todo_list`、`todo_update` 在 `agent/node.yaml` 改为 `mode: host`，由宿主 `TodoToolHandlers` 统一调用 `ITodoService`（同一份文件 + 同一份内存 DAG）；CLI 本地 handler 与文件读写实现已删除，只保留节点声明并由 `jcc-tool-agent` 转发宿主。重生成 `cli_groups.yaml` / `tool_catalog.yaml`。
- 真机发现并修复：跨进程调用 `todo_update` 时新进程 `TodoService` 未先加载持久化 TODO，导致误报“待办事项不存在”；已在 `WriteTodosAsync` / `UpdateTodoAsync` 开头 `EnsureTodosLoadedAsync`，真机重测通过。
- 收益：
  1. TODO 变更立即进入 `ITodoService`，TaskProgressTracker/系统感知可感知；
  2. `todo_*` 成为二级 host 成员，`tool_exposure.yaml` 的 `profiles.<bot>.overrides` 可直接写 `todo_write: mcp`（无需改代码）；
  3. TODO 轮次更新由宿主 handler 调用内部信号 `EnvironmentPerceptionSignals.NotifyTodoRound()`，触发所有活跃查询的 `normal` 级投递检查点。
- 扩展方式：以后要让某 bot 首轮直接看到 TODO 工具，只需在 `tool_exposure.yaml` 该 profile 的 `overrides` 增加三条 `todo_*: mcp`。

### 1.5 真机验证与 PR

- 单测：Infra.Utils 584/584、CliNodes 233/233、Brain.Other 769/769、Vault.Other 406/406、Brain.Context 1004/1004 全过；静态门禁 `Verify-FeatureFlagCatalog.py` 通过。
- 构建：Infrastructure、Brain.Query、Brain.ContextServices、Vault、CLI、agent CLI 均 0 警告 0 错误。
- 真机：临时 git 仓库（main 与 feature/other 修改同一文件 `src/shared.cs`）+ 临时隔离 `JCC_APP_DATA_FOLDER` 运行 `EnvironmentBootstrapProbe.ProbeAsync`，返回 1 条 conflict（severity=critical, merge=True），预设 XML 507 字符包含 4 个预设；临时仓库执行 `jcc tool call agent todo_write/todo_list/todo_update` 跨进程读写持久化状态全部成功；`jcc inbox --format json` 正常读取 v2 规则；`jcc-tool-agent --list-local` 为 26 个且不含 todo，`todo_write -h` 显示 `执行方式: host`。

## 2. 代码落点

| 模块 | 变更 |
|---|---|
| `resources/config/runtime_events.yml` | v2：categories(git/file/system) + delivery + rules(category/enabled/hint/email/delivery/bootstrap)；移除 action 与无生产者预留规则 |
| `Infrastructure.Diagnostics/environment/RuntimeEventRules.cs` | 解析 v2；`Categories`/`DeliveryLevels`；`IsEnabled(kind)` |
| `EnvironmentEventRouter.cs` | 尊重 `EnvironmentInbox` 总开关；分类/规则停用即丢弃（不落 inbox、不发通知） |
| `EnvironmentHintPublisher.cs` | 已归档删除（QueryLoopMiddleware 调用点移除后无消费者） |
| `GitWorktreeOverlapDetector.cs` | 新增 `DetectAsync` fresh 查询（不依赖节流/快照）；仓库根判断复用 `GitRepoLocator` |
| `EnvironmentConflict.cs` | 冲突 DTO + 预设命令/XML 格式化；`EnvironmentBootstrapProbe` 静态复用检测器 + 有界缓存 + 在途去重 + 超时 |
| `RuntimeEventSettings.cs` | 数值参数入口；新增 `BootstrapCacheTtl` / `BootstrapProbeTimeout` / `SmtpTimeout`（`BootstrapCacheTtlMs`/`BootstrapProbeTimeoutMs`/`SmtpTimeoutMs`） |
| `AgentStateCommands.cs` / `AgentCommands.cs` | 删除 CLI 本地 todo 文件实现与分发，`local_count` 29→26 |
| `TodoService.cs` / `TodoToolHandlers.cs` | TODO 读写先加载持久化状态；写成功通知 TODO 轮次 |
| `Brain.Query/.../EnvironmentPerceptionSource.cs` | 系统感知源：0轮冲突（按 `MaxEventChars` 自适应预算）、按 delivery 策略驱动 `EnvironmentDeliveryMachine` 状态机投递（DSG074）、字节偏移增量读取、结束前 flush |
| `Infrastructure.Diagnostics/.../EnvironmentDeliveryMachine.cs` / `EnvironmentNotifyGate.cs` | 推荐投递三态状态机（显式触发原语守卫转换）与人工通知冷却两态门控（DSG074） |
| `QueryEngine.cs` / `PerceptionSession.cs` / `IPerceptionSource.cs` | 查询边界轻量 `Observe(scanOverlap:false)` + 装配环境源；`IEndFlushPerceptionSource` 收尾前 flush |
| `QueryLoopMiddleware.cs` | 移除旧邮箱 hint 注入，避免与系统感知重复 |
| `EnvironmentInbox.cs` / `InboxCommand.cs` | 事件日志按 `EnvironmentInbox.MaxLogBytes` 压缩保留；`ReadSince` 增量读取；游标支持按 kind 标记已读（`--kind X --mark-read` 不清其他类型） |
| `agent/node.yaml` + `TodoToolHandlers.cs` | TODO 三件套改 host；写成功发 TODO 轮次信号 |
| `tool_exposure.yaml` 文档注释 | 给出 bot 级 `todo_*: mcp` 的 YAML 示例 |
| 测试 | Infra/Utils：规则/投递/冲突探测；Brain.Other：感知源；CliNodes：tools 暴露契约与 TODO 升 mcp；Vault.Other：TodoService/TodoToolHandlers |

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| 感知分类/等级 YAML v2 | `runtime_events.yml`、`RuntimeEventRules`、`Router` | 已实现 | 已验收：规则 v2 解析/停用/分类测试通过；`jcc inbox` 真机正常 |
| 0 轮冲突引导 + 预设 | `EnvironmentConflict`、`EnvironmentBootstrapProbe`、`EnvironmentPerceptionSource`、`QueryEngine` | 已实现 | 已验收：临时双分支仓库真机探测 1 条 critical 冲突、4 个预设 XML；单测含 fresh 不写 inbox/快照 |
| 三级投递与收尾 flush | `EnvironmentPerceptionSource`、`PerceptionSession`、`IEndFlushPerceptionSource` | 已实现 | 已验收：感知源 4 项测试覆盖 urgent/normal/todo 轮次/间隔/timer/停用/结束 flush；`PerceptionSession` 测试全过 |
| TODO 收回宿主 + YAML 升 mcp | `agent/node.yaml`、`TodoToolHandlers`、`TodoService`、`EffectiveTools` 契约 | 已实现 | 已验收：CLI local_count 26（无 todo）、host 46、653 总数不变；`todo_write/list/update` 真机跨进程读写成功；YAML 升 mcp 测试通过 |
| 真机与 PR | 临时仓库探测 + `jcc inbox` + TODO 转发 + PR | 已实现 | 已验收：上述真机项均通过，变更已提交并创建 PR |