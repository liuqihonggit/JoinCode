# TASK425 — 统一协议 P8：兄弟 exe 的 `--help` / `--jcc-complete` 消费面

- 状态：完成（P8 已通过 PR #1250 合并；P9 续写并本机真机验收通过，待 PR/CI）
- 日期：2027-01-03
- 关联：[ADR 0271](../adr/architecture/0271-jcc-unified-protocol-single-truth.md) · [TASK424](TASK424-JCC统一协议-分期施工总账.md) · [ADR 0241](../adr/architecture/0241-jcca-project-style-regulation.md) · [ADR 0243](../adr/architecture/0243-governance-elasticity-and-binary-verification.md) · [ADR 0080](../adr/engineering_ci_test/0080-manual-exe-testing-guide.md)

## 0. 目标

在 TASK424 P7 已让 6 个兄弟 exe 接入 `--jcc-schema` 的基础上，把同一份 `resources/protocol/<exe>.yaml` 的投影面补齐到**根 `--help`** 与**本地 `--jcc-complete`**：

- 每个兄弟 exe 的根帮助文本、选项表、子命令概览、示例全部从协议模型渲染，不再由各自手写文案或参数解析器拼装。
- 每个兄弟 exe 的本地 `--jcc-complete --path <路径> --partial <前缀>` 与 `jcc --jcc-complete --exe <name>` 跑同一套 `ProtocolCompletion` 引擎、同一份 YAML。
- 改一份 YAML 一处，兄弟 exe 的 `--jcc-schema`、`--help`、本地 `--jcc-complete` 与跨 exe 发现/补全同时变化。
- 不改动 `jcc` 宿主既有的富帮助（主题/格式）与动态补全链路；`jcc-gh pr --help` 等分组级帮助仍由原路径处理（见 §3 边界）。

## 1. 实现

- **共享协议入口扩展**：`ProtocolEntry.TryHandle` 新增可选参数 `includeHelpAndCompletion`（默认 false 保持 jcc 现有调用不变）；兄弟 exe 的 Program 一行入口传 `true`：
  - `--jcc-complete --path --partial`：调用同一 `ProtocolCompletion.Complete` 输出候选（每行一个，exit 0；缺值 exit 3）。
  - `--help`/`-h`（可选 `--help-format text|markdown|man`）：从 `ProtocolHelpRenderer.RenderOverview` 投影根帮助；非 text 格式复用 `JccProtocolHelp` 开关门控。
  - 有子命令的协议只在参数中没有其他位置 token 时接管根帮助（保护 `jcc-gh pr --help` 分组帮助）；无子命令协议直接接管根帮助。
  - 开关：复用 `JccProtocol`（总开关）、`JccProtocolSchema`、`JccProtocolComplete`、`JccProtocolHelp`；不新增开关。
- **Text 根帮助渲染**：`ProtocolHelpRenderer.RenderOverview(protocol, HelpFormat.Text)` 新增终端投影：`exe — summary`、用法、选项（短名/类型/必填/可重复/默认值/枚举候选）、子命令概览、根示例；Markdown/Man 维持原有输出。
- **6 个兄弟 exe 接线**：`jcc-update`、`jcchub`、`jccperception`、`jcc-sandbox`、`jcc-gh`、`jcc-rg` 的 Program 首行统一传 `includeHelpAndCompletion: true`；6 份协议 YAML 与 `jcc.yaml` 的 `exe.capabilities` 补齐 `help`/`complete` 声明。
- **单测**：`ProtocolHelpRendererTests` 新增 TextOverview 用例（覆盖选项、子命令、示例同源渲染）。

## 2. 验收

- **构建**：`dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore --nologo -v:q` → 0 个警告 / 0 个错误（00:01:15.06）。按用户约定未跑本地全量 `Build-AllDomains.ps1` 与 Release AOT，交 PR CI。
- **6 个兄弟 exe 根 `--help`**：`artifacts/bin/JoinCode/Debug/net10.0/` 下 `jcc-update.exe --help`、`jcchub.exe --help`、`jccperception.exe --help`、`jcc-sandbox.exe --help`、`jcc-gh.exe --help`、`jcc-rg.exe --help` 均 exit 0，首行均为 `<exe> — <YAML exe.summary>`，并列出 YAML 中的选项/子命令/示例：
  - `jcc-update --help` 列出 7 个选项、2 条示例；`jcchub --help` 列出 `--port`/`--host`；`jccperception --help` 列出 12 个选项；`jcc-sandbox --help` 输出摘要与示例；`jcc-gh --help` 列出 4 个根选项与 32 个分组；`jcc-rg --help` 列出根选项与示例。
  - 回归：`jcc.exe --help` 仍输出宿主原帮助（首行 `JoinCode - AI 智能体命令行工具`）；`jcc-gh.exe pr --help` 仍输出原分组帮助（`分组: pr` / `可用子命令 (19)`）。
- **本地补全与跨 exe 补全一致**：同一输入下比较 `<exe> --jcc-complete --path '' --partial <p>` 与 `jcc --jcc-complete --exe <exe> --path '' --partial <p>`：
  - `jcc-update --jcc-complete --path '' --partial --w` → `--wait-pid` / `--wait-seconds`（两路一致，exit 0）
  - `jcchub --jcc-complete --path '' --partial --` → `--port` / `--host`；`jccperception --jcc-complete --path '' --partial --tick` → `--tick-ms`；`jcc-gh --jcc-complete --path '' --partial p` → `pr` / `project`；`jcc-rg --jcc-complete --path '' --partial --files` → `--files` / `--files-with-matches`；`jcc-sandbox --jcc-complete --path '' --partial --` → 空候选；以上两路输出逐字一致（same=True，exit 0）。
- **错误与格式路径**：`jcc-gh --jcc-complete --path` → `--path 缺少值` exit 3；`jcc-gh --help --help-format pdf` → `--help-format 取值必须是 text/markdown/man: pdf` exit 3；`jcc-gh --help --help-format markdown` → 输出 Markdown 概览 exit 0。
- **开关二值（关 → 开，原样输出留档 `.xxx/logs/`）**：
  - `p8-master-help-off.txt` / `p8-master-help-on.txt`：`JCC_UNIFIED_PROTOCOL=false` 时 `jcc-gh --help` 落回旧根帮助（`用法: jcc gh <group> <action>`），`true` 时为协议根帮助（`jcc-gh — JoinCode GitHub CLI 独立卫星工具`）。
  - `p8-master-complete-off.txt` / `p8-master-complete-on.txt`：`JCC_UNIFIED_PROTOCOL=false` 时 `jcc-update --jcc-complete --path '' --partial --w` exit 2（`未知参数 --jcc-complete`），`true` 时 exit 0 输出 `--wait-pid` / `--wait-seconds`。
  - `p8-complete-off.txt` / `p8-complete-on.txt`：`JCC_UNIFIED_PROTOCOL_COMPLETE=false` 时同一输入 exit 2，`true` 时 exit 0 输出两候选项。
  - `p8-helpformat-off.txt` / `p8-helpformat-on.txt`：`JCC_UNIFIED_PROTOCOL_HELP=false` 时 `jcc-update --help --help-format markdown` exit 3 报需启用帮助开关；`true` 时 exit 0 输出 Markdown 协议帮助。
- **单源变异（YAML 改一处三出口同步）**：临时将 `resources/protocol/jcc-update.yaml` 的 `exe.summary` 改为 `P8单源帮助摘要探针` 并重建 `JoinCode` → `jcc-update --help` 首行同步为 `jcc-update — P8单源帮助摘要探针`、`jcc-update --jcc-schema` 含探针、`jcc --jcc-exes` 中 `jcc-update.summary` 含探针；恢复 YAML 原文重建后三处全部恢复原摘要且文件哈希与备份一致。
- **单测**：`dotnet test modules/abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj -c Debug --no-restore -v:q` → 26 通过 0 失败（新增 1 例）。
- **静态门禁（均 exit 0）**：`Verify-TaskNumbering.py`（418 份任务文档）、`Verify-DocMetadata.py --check-index`（计数对账通过）、`Verify-ConstClassification.py`（405 项在册）、`Verify-FeatureFlagCatalog.py`（195 开关）、`Verify-LineEndings.py`（全部 LF）、`Verify-JccaRegulation.py`（条文/层模型/洋葱/零锁/状态机全部通过）。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ProtocolEntry` 扩展 `--help`/`--jcc-complete` + Text 根帮助渲染 | `ProtocolEntry` / `ProtocolHelpRenderer` / 6 个兄弟 Program | 已实现：兄弟入口开启 `includeHelpAndCompletion`；复用既有协议开关；Text 概览投影 | 已验收：6 个兄弟 `--help` exit 0 输出协议帮助；本地/跨 exe 补全逐字一致；错误路径 exit 3；`jcc --help`/`jcc-gh pr --help` 回归通过 |
| 6 份兄弟 YAML capabilities 补齐 `help`/`complete` | `resources/protocol/*.yaml` / `jcc.yaml` | 已实现：7 份 YAML 声明 capability | 已验收：`jcc-update.yaml` 单源变异同步 `--help`/`--jcc-schema`/`--jcc-exes` |
| 开关二值与单测/门禁 | `JccProtocol*` 开关 / `ProtocolHelpRendererTests` / 静态门禁 | 已实现：复用既有开关，无新增开关；新增 1 个 TextOverview 单测 | 已验收：4 组关→开日志留档；单测 26/26；6 项静态门禁 exit 0 |

## 4. 边界（后续期处理）

- `jcc-gh` 32 个分组下的 action/参数仍由原工具 schema 驱动，`jcc-gh pr --help` 未迁入协议 YAML；`jcc-rg` 仅覆盖 YAML 已登记参数。
- 兄弟 exe 的 `--jcc-config`/`--jcc-object` 未铺开；跨 exe 对象存储归属/共享未实现。
- 兄弟 exe 本地 `--jcc-complete` 只做静态协议补全（无动态源执行器）；动态源由 `jcc --jcc-complete` 走 `DynamicCompletionRunner`。
- 本地按用户要求未跑全量编译/Release AOT，待 PR CI 覆盖。

## 5. P9：jcc-gh 分组/动作树协议化（2027-01-03 续）

### 5.1 目标

把 P8 保留的 `jcc-gh <group> --help` 分组级帮助与分组/子分组补全迁入统一协议：`jcc-gh.yaml` 登记 32 个分组下的动作树，帮助/补全/schema 三出口继续从同一份协议投影。

### 5.2 实现

- **协议动作树**：`resources/protocol/jcc-gh.yaml` 为 32 个顶层分组补齐动作子节点：28 个分组直接挂动作，`repo` 下挂 `autolink`/`deploy-key`/`gitignore`/`license` 4 个子分组及动作，共 171 个动作节点；每个节点带 `name`/`id`/`summary`/`examples`。`gh_repo_gitignore` 别名归并到 `gh_repo_gitignore_list`；`gh_ci_alerts` 无 CLI 分组入口，未纳入。
- **路由帮助渲染**：`ProtocolHelpRenderer` 新增 `RenderCommand(protocol, route, format)`，按协议路由定位命令节点并渲染 Text/Markdown/Man 三种格式；根节点复用既有概览，非根且仍有子命令的节点输出摘要、用法、选项、子命令列表与示例，叶子节点返回 null 交回旧帮助。
- **入口拦截**：`ProtocolEntry.HandleHelp` 解析帮助前的路由 token：能命中协议中带子命令的分组/子分组时输出协议帮助；命中叶子（如 `jcc-gh pr view --help`）或未知路径时返回 false 落回旧路径；复用既有 `JccProtocol` / `JccProtocolSchema` / `JccProtocolComplete` / `JccProtocolHelp` 开关，不新增开关。
- **单测**：`ProtocolHelpRendererTests` 新增 `RenderCommand_GroupNodeRendersChildrenAndLeafReturnsNull`（覆盖分组/嵌套/叶子/未知路径）。

### 5.3 验收

- **构建**：`dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore` → 0 个警告 / 0 个错误。
- **单测**：`dotnet test modules/abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj -c Debug --no-restore` → 27 通过 0 失败。
- **分组/子分组帮助**：
  - `jcc-gh pr --help` exit 0，首行 `jcc-gh pr — GitHub pr 分组命令`，列出 19 个动作（`checkout`/`checks`/`close`/`comment`/`create`/`diff`/`edit`/`list`/`lock`/`merge`/`ready`/`reopen`/`revert`/`review`/`status`/`unlock`/`update-branch`/`view`/`wait`）及摘要。
  - `jcc-gh repo deploy-key --help` exit 0，列出 `add`/`delete`/`list` 及摘要；`jcc-gh repo --help` 同时列出 `autolink`/`deploy-key`/`gitignore`/`license` 子分组。
  - `jcc-gh pr view --help` exit 0，仍为旧工具帮助（首行 `工具: gh_pr_view`，保留必填/可选参数表）。
  - `jcc-gh pr --help --help-format markdown` 输出 `# jcc-gh pr — GitHub pr 分组命令`；`--help-format man` 输出 `.TH JCC\-GH PR 1` 和 `.SH COMMANDS`。
- **补全与协议投影**：`jcc-gh --jcc-complete --path pr --partial c` → `checkout`/`checks`/`close`/`comment`/`create`（exit 0）；`jcc --jcc-complete --exe jcc-gh --path "repo deploy-key" --partial ""` → `add`/`delete`/`list`（exit 0）；`jcc-gh --jcc-schema --path pr --depth 1` 的 `subCommands` 含动作节点与 `summary`/`id`/`examples`。
- **开关二值（原样输出留档 `.xxx/logs/`）**：
  - `p9-group-help-off.txt` / `p9-group-help-on.txt`：`JCC_UNIFIED_PROTOCOL=0` 时 `jcc-gh pr --help` 为旧分组帮助（`分组: pr` / `可用子命令 (19)`，exit 0）；`JCC_UNIFIED_PROTOCOL=1` 时为协议分组帮助（`jcc-gh pr — GitHub pr 分组命令` + 摘要，exit 0）。
  - `p9-complete-off.txt` / `p9-complete-on.txt`：`JCC_UNIFIED_PROTOCOL_COMPLETE=0` 时同一补全输入 exit 1（`error: 缺少 gh 分组`）；`=1` 时 exit 0 输出 `checkout`/`checks`/`close`/`comment`/`create`。
- **单源变异**：临时将 `jcc-gh.yaml` 中 `pr` 分组 `summary` 改为 `P9单源分组摘要探针` 并重建 `JoinCode` → `jcc-gh pr --help` 首行与 `jcc-gh --jcc-schema --path pr --depth 0` 的 `summary` 同步变化，补全候选不变；恢复原文后文件 SHA-256 与变异前一致并重建通过。
- **静态门禁（均 exit 0）**：`Verify-TaskNumbering.py`（418 份任务文档）、`Verify-DocMetadata.py --check-index`（245 个 ADR 索引对账）、`Verify-ConstClassification.py`（405 项在册）、`Verify-FeatureFlagCatalog.py`（195 开关）、`Verify-LineEndings.py`（全部 LF）、`Verify-JccaRegulation.py`（零锁/状态机等通过）。

### 5.4 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `jcc-gh.yaml` 分组/子分组/动作节点登记 | `resources/protocol/jcc-gh.yaml` / 协议生成器 | 已实现：32 分组下 171 个动作节点，含摘要/示例/Id | 已验收：协议投影、分组帮助、子分组帮助均从 YAML 输出；单源变异同步 help/schema |
| `ProtocolHelpRenderer.RenderCommand` + `ProtocolEntry.HandleHelp` 路由拦截 | `ProtocolEntry` / `ProtocolHelpRenderer` / `jcc-gh` | 已实现：分组/子分组三种格式帮助；叶子与未知路由落回旧路径；不新增开关 | 已验收：`pr --help`、`repo deploy-key --help`、`pr view --help`、`pr --help-format markdown/man` 均 exit 0；二值日志留档 |
| 分组/子分组补全与协议 schema 动作树 | `ProtocolCompletion` / `jcc --jcc-complete --exe jcc-gh` / `--jcc-schema` | 已实现：动作节点进入递归子命令树 | 已验收：本地与跨 exe 补全输出符合；`--path pr --depth 1` 含动作节点 |
| 单测 | `ProtocolHelpRendererTests` | 已实现：新增 1 例 | 已验收：协议测试 27/27 |

### 5.5 边界（后续期处理）

- `jcc-gh` 动作节点的参数、别名与执行映射仍由工具 handler 上的 `[McpTool]`/`[McpToolParameter]` 与 `resources/tools/gh_cli.yml` 驱动；`jcc-gh pr view --help` 等叶子帮助仍是旧工具帮助，动作参数尚未迁入 `jcc-gh.yaml`。
- 分组/子分组的协议帮助使用的是动作名与摘要；动作参数的补全仍依赖旧链路或后续把参数迁入协议后由 `ProtocolCompletion` 统一提供。
- `gh_ci_alerts` 未发现 CLI 分组入口，暂未纳入协议动作树。

## 6. P9 续：jcc-rg 全参数清理（2027-01-03）

### 6.1 实现

- `resources/protocol/jcc-rg.yaml` 根参数从 30 项补齐到 65 项，覆盖 `RgSubCommand` 已解析的全部长选项（含 `--multiline`/`--stream`/`--content`/`--invert-match`/`--line-regexp`/`--unrestricted`/`--file`/`--regex-file`/`--regexp`/`--max-filesize`/`--sortr`/`--color`/`--type-add`/`--ignore-file`/`--max-depth`/`--max-columns`/`--path-separator`/`--encoding` 等），并为已有长选项补充 `shortName`（`-i`/`-S`/`-w`/`-o`/`-n`/`-F`/`-c`/`-l`/`-g`/`-t`/`-T`/`-m`/`-j`/`-B`/`-A`/`-C`/`-r`）。
- 帮助、补全、schema 三个出口继续只读同一份 YAML；`jcc-rg --help` 选项表与补全候选同步扩展。

### 6.2 验收

- 构建：`dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore` → 0 警告 / 0 错误。
- `jcc-rg --help` exit 0，输出 65 个选项（含 `-U, --multiline`、`-e, --regexp <string> [可重复]`、`-E, --encoding <string>` 等）。
- `jcc-rg --jcc-complete --path '' --partial --ma` → `--max-count`/`--max-filesize`/`--max-depth`/`--max-columns`；`--partial --reg` → `--regex-file`/`--regexp`（exit 0）。
- `jcc-rg --jcc-schema` 的 `root.parameters` 为 65 项。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `jcc-rg.yaml` 全参数与短名登记 | `resources/protocol/jcc-rg.yaml` / 协议生成器 | 已实现：65 项参数 | 已验收：help 选项表、补全候选、schema 参数数一致 |

### 6.3 边界

- `RgSubCommand` 中未在长选项 switch 出现的内部短开关（如 `-0`/`-a`/`-L`/`-z`/`-P`）保持兼容行为，暂不进入协议参数表；`--help` 等早期入口仍由 ProtocolEntry 处理。
