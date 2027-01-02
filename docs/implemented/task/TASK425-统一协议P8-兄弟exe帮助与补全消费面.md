# TASK425 — 统一协议 P8–P16：跨 exe 补全、TUI 投影、协议演化与文档回写

- 状态：完成（P8–P12 见 §5 历史验收表；P13–P16 已由主代理集成、全量构建、门禁与真机二值验收并清理，见 §10）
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

## 7. P10：jcc-gh 动作参数与别名入协议（2027-01-03）

### 7.1 实现

- **动作参数入 YAML**：`resources/protocol/jcc-gh.yaml` 171 个动作节点写入 `parameters`（1533 个参数条目、44 个别名条目、17 个枚举参数）；由 Python 提取脚本从 gh handlers 的 `[McpTool]`/`[McpToolParameter]`/`[McpToolOptions]`（按 `GhDispatcher.GetParams` 规则跳过 `CancellationToken`/`ToolProgressCallback?`、展开公共选项）与 `resources/tools/gh_cli.yml`（long/short 别名与 shortOptions）生成，原分组/摘要/示例/codingMap/registry 保留。
- **别名建模**：FixedValue 别名 → 独立参数条目 + `aliasOf` + `aliasValue`（Bool）；RenameOnly/TakeNextToken → 独立条目 + `aliasOf`（目标为 Enum 时类型用 String，避免缺 enumValues 触发 JCCP005）；短选项挂目标参数 `shortName`。长名统一 kebab（解析器兼容 snake/kebab）。
- **叶子帮助协议化**：`ProtocolHelpRenderer.RenderCommand` 的叶子门控由「叶子一律返回 null 落回旧帮助」改为「叶子声明了 parameters 才走 Text/Markdown/Man 协议渲染，无参数叶子仍返回 null」；`jcc-gh pr view --help` 等输出首行 `jcc-gh pr view — <summary>` 与 kebab 参数表。
- **补全**：复用既有 `ProtocolCompletion`，叶子动作 `jcc-gh --jcc-complete --path "pr view" --partial --` 与跨 exe `jcc --jcc-complete --exe jcc-gh` 均从 YAML 返回参数与枚举候选（如 `pr list --state` → open/closed/merged/all）。
- **开关**：复用既有 `JccProtocol` / `JccProtocolHelp` / `JccProtocolComplete` / `JccProtocolSchema` / `JccProtocolPeer`，未新增开关。
- **单测**：新增叶子带参数三格式渲染与叶子参数/枚举补全 2 例。

### 7.2 验收

- **构建**：合并后主仓 `dotnet build modules/tools/gh/gh.csproj -c Debug --no-restore --no-incremental` 与 `dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore --no-incremental` 均 0 警告 / 0 错误。
- **单测**：`Abstractions.Protocol.Tests` 合并 P10/P11 后 36 通过 / 0 失败 / 0 跳过（P10 29/29、P11 34/34 分别通过）。
- **叶子帮助与补全**：合并主仓构建下 `jcc-gh pr view --help` exit 0 首行 `jcc-gh pr view — 查看 PR 详情(...)`，参数表含 `--pr-number [必填]`、`-c, --comments`、`--web`、`--refresh`、`--repo` 等；`jcc-gh --jcc-complete --path "pr view" --partial --` exit 0 列出 `--pr-number`/`--comments`/…；`jcc --jcc-complete --exe jcc-gh --path "pr view" --partial --` 同；`jcc-gh pr --help` 首行仍为 `jcc-gh pr — GitHub pr 分组命令`。
- **开关二值（原样日志 `.xxx/logs/p10-*.txt`）**：
  - `p10-a-root-help-switch.txt`：`JCC_UNIFIED_PROTOCOL=0` 时 `jcc-gh pr view --help` 落回旧叶子帮助（`工具: gh_pr_view`、snake 参数），`=1` 时为协议叶子帮助（`jcc-gh pr view — 查看 PR 详情...`）。
  - `p10-b-help-format-markdown.txt`：`JCC_UNIFIED_PROTOCOL_HELP=0` 时 `--help-format markdown` exit 3 拒绝，`=1` 时渲染 Markdown 选项表。
  - `p10-c-complete-switch.txt`：`JCC_UNIFIED_PROTOCOL_COMPLETE=0` 时补全 exit 1「缺少 gh 分组」，`=1` 时 exit 0 输出协议参数。
- **抽样与回归**：`p10-d-samples.txt`（`repo deploy-key list`、单级 `api` 含 `--raw-field/--field` 别名与补全、`pr list --state` 枚举）；`p10-f-regression.txt`（`jcc-gh pr --help`、`jcc --help`、`jcc-gh --jcc-schema`、跨 exe 补全）。
- **单源变异**：`p10-e-mutation.txt`：给 `GhPrView` 注入 `--mutation-probe` 并改摘要，重建后 `--help`/`--jcc-complete`/`--jcc-schema` 三处同步出现，恢复原文并 `--no-incremental` 重建后三处探针消失。
- **合并后复验**：主仓构建下 `JCC_UNIFIED_PROTOCOL=0` 时 `jcc-gh pr view --help` 首行回退 `工具: gh_pr_view`，`=1` 时为协议首行（`.xxx/logs/p10-main-*.txt`）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `jcc-gh.yaml` 171 动作参数/别名登记 | `resources/protocol/jcc-gh.yaml` / 协议生成器 | 已实现：1533 参数 + 44 别名 + 17 枚举，校验通过 | 已验收：help/complete/schema 同源；单源变异三处同步 |
| `ProtocolHelpRenderer` 叶子渲染 + `ProtocolCompletion` 复用 | `ProtocolHelpRenderer` / `ProtocolEntry` / `jcc-gh` | 已实现：有参数叶子走 Text/Markdown/Man 协议渲染；无参数叶子落回旧路径 | 已验收：`pr view --help`、三格式、二值日志留档；合并主仓复验通过 |
| 单测 | `ProtocolHelpRendererTests` / `ProtocolCompletionTests` | 已实现：新增 2 例 | 已验收：协议测试合并后 36/36 |

### 7.3 边界

- 80 条短 flag/别名目标未在 handler 声明（如 `body_file`/`author_email`/`yes`/`app`/`env`/`header`/`include`/`preview`/`editor`/`hostname`/`show_token` 等），提取器保守跳过未登记，明细在`.xxx/worktrees/swarm-a/.xxx/logs/p10_build_audit.json`。
- 3 个无参叶子（`GhAuthStatus`/`GhAliasList`/`GhExtensionList`）按设计落回旧帮助；`GhCiAlerts` 仍为 P9 既有边界。
- 协议 YAML 变更后需对 gh 与 JoinCode 工程 `--no-incremental` 重建，避免增量缓存残留旧嵌入协议。

## 8. P11：兄弟 exe 的 `--jcc-config` / `--jcc-object` 消费面（2027-01-03）

### 8.1 实现

- **共享入口扩展**：`ProtocolEntry.TryHandle` 新增 `includeConfigAndObject`（默认 false）；6 个兄弟 exe Program 首行统一改为 `includeHelpAndCompletion: true, includeConfigAndObject: true`。
- **L0 下沉**：新增 `ProtocolConfigAdapters.cs`（`IProtocolConfigStore` + 层/命中 DTO）、`ProtocolConfigRuntime.cs`（入口编排：参数解析、capability、未知 key/层级、敏感拒绝、类型枚举校验、diff）、`ProtocolObjectAdapters.cs`、`ProtocolObjectRuntime.cs`（list/detail/create、object-create 判定、字段/ref/摘要校验）、`ProtocolFileConfigStore.cs`（无 YamlDotNet/无反射的轻量 YAML/JSON 文件适配，AOT 安全）、`ProtocolFileObjectStore.cs`（`~/.jcc/protocol-objects.json` 轻量适配）。
- **宿主不双实现**：jcc `ProtocolConfigCommand` 改为委托 L0 runtime + 私有 `HostConfigStore` 适配器包装既有 `ProtocolConfigStore`（YamlDotNet 读写保留宿主侧）；`ProtocolConfigStore` 仅 DTO 改名 `HostConfigLayerFile`/`HostConfigHit`；`ProtocolObjectCommand/ObjectStore` 保持宿主 EntityResolver glue 不变。
- **YAML 真实条目**：`jcchub.yaml` 增 `config-read` + user 层 + `current.profile`（与宿主 settings.yml 同源）；`jcc-gh.yaml` 增 `config-read`/`config-write` + `gh-config`（config.yml）与 `gh-hosts`（hosts.yml）两层 + `git_protocol`、`github.com.oauth_token`（secret）；其余 4 个无持久配置/对象的兄弟 exe 的 codingMap/registry 保持空，`--jcc-config`/`--jcc-object` 返回空 items。
- **开关**：复用既有 `JccProtocol` / `JccProtocolConfig` / `JccProtocolObject`；关闭或未命中时兄弟 exe 落回改造前未知参数路径。
- **单测**：新增 `ProtocolRuntimeTests.cs` 7 例（共享逻辑）。

### 8.2 验收

- **构建**：合并后主仓 JoinCode 全量重建 0 警告 / 0 错误；单测 36/36 通过。
- **宿主回归**：`jcc --jcc-config --key current.profile` 的 value=`deepseek`、user 层、`settings.yml` 第 45 行与基线一致；`jcc --jcc-object --list` 与基线逐字一致；`jcc -h config` exit 0（见 §9 修复）。
- **兄弟 exe**（`.xxx/logs/p11-*.txt`）：
  - `jcchub --jcc-config --key current.profile` exit 0 输出 `current.profile=deepseek` 来源 user 层第 45 行；`--set` 无 config-write 能力 exit 3 拒绝。
  - `jcc-gh --jcc-config` exit 0 列出 `git_protocol`（hosts.yml 覆盖值）与 `github.com.oauth_token`（`value="***"`、`isSecret=true`、来源 gh-hosts 第 3 行）；`--layer gh-config --set git_protocol=https` 输出 diff；真实 token 未进日志/提交（grep 无 `gho_`）。
  - 错误路径 exit 3：未知 key、未知层级、未知对象类型、无 object-create 能力拒绝、缺子命令、未找到对象。
  - 开关二值：`JCC_UNIFIED_PROTOCOL=0` / `_CONFIG=0` / `_OBJECT=0` 时 jcc-rg 落回「未知选项 exit 2」；=1 时拦截并输出空 JSON exit 0（`p11-rg-*`）。
  - 单源变异：改 `jcchub.yaml` codingMap 摘要重建后 `--jcc-config` 与 `--jcc-schema` 同步变化并已还原。
- **合并主仓复验**：`jcchub --jcc-config --key current.profile` exit 0、`jcc-gh --jcc-config` exit 0、`jcc-rg --jcc-object --list` exit 0（`.xxx/logs/p11-main-*.txt`）。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `ProtocolEntry` 扩展 config/object + L0 runtime/适配器 | `Abstractions.Protocol` / 6 个兄弟 Program | 已实现：共享编排 + 文件适配，宿主经适配器复用同一 runtime | 已验收：jcchub/jcc-gh 配置读写与脱敏；4 个空配置兄弟返回空 items；开关关→开日志 |
| 宿主 YamlDotNet 适配保留与对象 glue | `ProtocolConfigCommand` / `ProtocolConfigStore` | 已实现：宿主输出与基线逐字一致，无双实现 | 已验收：`jcc --jcc-config`/`--jcc-object` 回归通过 |
| 兄弟 YAML 真实 codingMap 条目 + 单测 | `jcchub.yaml` / `jcc-gh.yaml` / `ProtocolRuntimeTests` | 已实现：真实配置层/键、secret 标记、capability | 已验收：单测 36/36；单源变异同步 |

### 8.3 边界

- jcc-gh 的 gh-config/gh-hosts 层 location 目前只写 Windows `%APPDATA%/GitHub CLI/...`，未表达 Unix `~/.config/gh/` 回退。
- host 配置 `github.com` 含点号的嵌套节点回写未覆盖（读取已用最长前缀匹配；当前 `--set` 路径不涉及）。
- 其余 4 个兄弟 exe 暂无真实持久配置/对象条目；宿主对象命令仍在宿主侧（EntityResolver/ObjectId glue 刻意不下沉）。

## 9. P12：配置绑定校正与残留清理（2027-01-03）

### 9.1 实现

- **配置绑定校正**（`resources/protocol/jcc.yaml`）：移除 11 条占位 `relatedCommands: ["prompt"]`（仅 `current.session` 保留 prompt 真实关联）；纠正错绑——`--profile`（节点组合档案）移除 `current.profile` 关联，`--vendor`（供应商预设）新增 `relatedConfigKeys: ["current.profile"]`；`--effort`→`current.effortLevel`、`--debuglog`→`current.debuglog` 保留；相关摘要同步（`--vendor` 的 settings.yml 描述）。
- **残留清理**：`modules/apps/cli/core/services/RgArg.cs`（`[CliOption]` 枚举及其生成的 Parser/Constants/Schema 在全仓无运行时消费者）按归档规则移入 `.xxx/RgArg.cs.20270103.del`，并重新生成 `docs/reference/cli-flags.md`。
- **集成修复**：移除 `relatedCommands` 后反序列化的 `ConfigEntry.RelatedCommands` 为 null，`ProtocolHelpRenderer.RenderConfig` 的 `.Length` 触发 NRE（`jcc -h config` exit 1）；改为 `is { Length: > 0 }` 空安全判断后恢复 exit 0。

### 9.2 验收

- **构建**：合并后主仓 JoinCode 全量重建 0 警告 / 0 错误；单测 36/36 通过。
- **配置读出**：`jcc --jcc-config --key current.profile` exit 0，summary 为「当前模型供应商配置档案（由 --vendor 选择覆盖，无专属子命令）」、`relatedCommands: []`，value/layer/file/line 与真实 settings.yml 一致（`.xxx/logs/p12-main-config-profile-on.txt`）。
- **帮助同源**：`jcc -h config` exit 0（ON/OFF 均通过，`.xxx/logs/p12-main-help-config-on.txt`/`p12-main-help-config-off.txt`），列出同一 codingMap 条目。
- **Schema 同源**：`jcc --jcc-schema` 输出含 `--vendor.relatedConfigKeys=["current.profile"]`、`--profile` 无关联、`current.session.relatedCommands=["prompt"]`（`.xxx/logs/p12-jcc-schema-on.txt`）。
- **兄弟 exe 帮助回归**：`jcc-rg --help` exit 0（ON 协议 YAML 渲染 / OFF 节点清单回退）；`jcc-update --help` ON 协议 / OFF 手写一行；`jccperception --help` ON 协议 / OFF 旧 options exit 2（`p12-rg-help-*`、`p12-update-help-*`、`p12-perc-*`）。
- **开关二值**：`JCC_UNIFIED_PROTOCOL=0` 时 `jcc --jcc-config`/`--jcc-schema` exit 3「未知选项」，`=1` 时 exit 0（`p12-jcc-config-list-off/on.txt`、`p12-jcc-schema-off.txt`）；清理后 OFF 路径 `jcc -h config` 仍 exit 0。
- **静态门禁（均 exit 0）**：`Verify-FeatureFlagCatalog.py`、`Verify-JccaRegulation.py`、`Verify-TaskNumbering.py`、`Verify-LineEndings.py`、`Verify-ConstClassification.py`。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| codingMap/参数双向配置关联校正 | `resources/protocol/jcc.yaml` / 生成器 JCCP009 | 已实现：移除 11 条占位，纠正 `--profile`/`--vendor` 错绑 | 已验收：`--jcc-config`/`-h config`/`--jcc-schema` 同源一致 |
| 无消费者 `RgArg.cs` 归档与参考页再生成 | `modules/apps/cli/core/services` / `docs/reference/cli-flags.md` | 已实现：旧枚举移入 `.xxx/`，重建 0 警告 | 已验收：构建通过、pre-commit 参考页门禁通过 |
| 配置帮助空安全修复 | `ProtocolHelpRenderer.RenderConfig` | 已实现：null 安全判断 | 已验收：`jcc -h config` ON/OFF 均 exit 0 |

### 9.3 边界

- `McpListArg` / `McpServeArg` / `ToolCallArg` 的 `[CliOption]` 仍被 McpListCommand/McpServeCommand/McpCallCommand/SlashCommandExecutors/FlatSubCommandRouter 消费，迁入 `jcc.yaml` 子命令参数属后续大改。
- 兄弟 exe 回退/错误路径手写文案（updater PrintUsage、perception 错误用法行、rg PrintUsage 长文案）仅在开关关闭/参数解析错误时出现，按 ADR 0271 作为最小兼容路径保留。
- host 旧 `jcc schema` 子命令仍可达，但其 schema 由 `CliOptionGenerator.ProtocolYaml` 从 `jcc.yaml` root.parameters 投影，非独立第二真相；host 其它子命令手写帮助（14 个文件）留后续。
- 真实 settings.yml 其余常用键（fileCheckpointingEnabled/showTurnDuration/memoryAutoRecallEnabled/autoDreamEnabled 等）需先核对消费点再补登记 codingMap。

## 10. P13–P16：宿主残留收敛、配置/对象空间、协议演化与验收（2027-01-03 完成）

> 实现由蜂群并行产出（隔离 worktree，未编译），主代理负责集成、全量构建、门禁、真机二值验收、修正与清理。验收证据保存在主仓 `.xxx/logs/p13-p16/`（gitignored，不作为 PR 交付物）。

### 10.1 P13a jcc-gh 协议单源闭合

- **协议树**：`resources/protocol/jcc-gh.yaml` 新增 `ci alerts`（`GhCiAlerts`）节点；移除 `ProtocolHelpRenderer.RenderCommand` 中「无参叶子返回 null」门控，命中协议的叶子（`auth status`/`alias list`/`extension list` 等）统一走协议 Text/Markdown/Man 渲染，未知路由回退旧帮助。
- **80 条审计项处置**：逐条核对运行期 handler，确认对应目标均不被接受（5 个 dormant codespace 工具、DUP 直绑、handler 未声明参数），不为凑数伪造登记。
- **单源门禁**：新增 `non_deliverables_tools/scripts/Verify-GhProtocolConsistency.py`（C1–C6：YAML 动作节点 ↔ handler `[McpTool]`、参数/别名/枚举与 `gh_cli.yml` 一致）；已接入 `.github/workflows/ci-architecture.yml`。根级单动作分组简称（`api`/`browse`/`status`/`licenses`）按 `Gh` 前缀归一映射到 handler 成员。
- **决策**：`jcc-gh.yaml` 是帮助/补全/schema/config 对外出口的唯一真相；执行期仍由 handler 特性 + `gh_cli.yml` 驱动，通过静态一致门禁锁定两侧不漂移。

### 10.2 P13b jcc-rg 运行时单源闭合

- **短选项补齐**：`jcc-rg.yaml` 补 6 个 `shortName`（`-0`/`-a`/`-L`/`-z`/`-P`/`-D`）与退出码，共 65 长选项 / 30 短选项；`-0` 在 YAML 中加引号，避免生成器把整数 `-0` 序列化为 JSON Number 导致反序列化失败。
- **帮助与解析**：`RgSubCommand.PrintUsage()` 改由内嵌协议模型渲染，错误路径仅保留最小提示；新增 `Verify-RgProtocolSync.py` 双向核对解析器长/短选项 ↔ YAML，并接入 `ci-architecture.yml`。
- **真机**：`jcc-rg --help` 展示 `-0, --null`、`-D, --max-depth`；`jcc-rg -D 1 "JccProtocol" <file>` 实测命中并 exit 0。

### 10.3 P14 宿主残留 `[CliOption]` 协议化

- `mcp_list`（`--category`）、`mcp_serve`（`--transport/--port/--host/--token`）、`mcp_call`/`slash_call`（`--args-file/--args-stdin`）参数登记进 `resources/protocol/jcc.yaml` root 子命令。
- 归档 `modules/apps/cli/core/services/McpListArg.cs`、`McpServeArg.cs`、`ToolCallArg.cs`（`.del` 存档于主仓 `.xxx/`，ADR 0008）；`CliOptionGenerator.ProtocolYaml` 仅补发消费点仍引用的 `*CliOptionConstants`，不再生成旧 Parser/Result/Schema。
- 旧 `jcc schema` 子命令保留为根参数协议投影；slash 位置参数动态候选未强行塞入无位置参数槽的协议，继续走引擎/动态执行器路径。
- **真机**：`jcc --jcc-schema --path mcp_list|mcp_serve|mcp_call` 均 exit 0，参数分别与上述登记一致；`jcc -h mcp_list` exit 0。

### 10.4 P15a 配置空间绑定、真实配置与 ApiKeyRedLine 修正

- **FR-6 编译期绑定**：`ConfigEntry.Binding`、`ConfigLayer.FallbackOrigin`；`JccProtocol.Generator` 接入 Roslyn 校验 binding 存在性与类型兼容（`JCCP010`/`JCCP011` 带 YAML 行号），生成零反射常量 `JccProtocolBindingMap`。
- **真实配置项**：`jcc.yaml` codingMap 新增并绑定 `current.fileCheckpointingEnabled`、`current.showTurnDuration`、`current.memoryAutoRecallEnabled`、`current.autoDreamEnabled`（绑定 `WorkflowConfig`）；`jcc-gh` 两配置层补 Unix `~/.config/gh/` 回退，含点号嵌套键写路径改最长前缀匹配。
- **主代理修正**：修复 netstandard2.0 生成器 `pair.Left.Left/pair.Right` 元组访问、`Substring` 替代 Range 语法、XML 注释尖括号；修复 `ApiKeyRedLine` 将 `--jcc-config --key current.fileCheckpointingEnabled` 明文配置键误判为不透明密钥的假阳性（`--set` 密钥值仍完整检查）；根参数补登 `--update`/`--delete`。
- **真机**：`jcc --jcc-schema` 中 4 个新键带 `binding=JoinCode.Abstractions.Configuration.WorkflowConfig.*`；`jcc --jcc-config --key current.<新键>` 开关开 exit 0 并返回来源层级/文件/行号，开关关 exit 3 报未知选项；`jcc-gh --jcc-schema` 两层含 `fallbackLocation: "~/.config/gh/..."`；`jcc -h config` 列出 16 个配置项。

### 10.5 P15b 对象空间真实实体、更新/删除与归属

- L0 `ProtocolObjectRuntime` 新增 `--update`/`--delete` 与 `object-update`/`object-delete` capability 门控；ObjectRef 配置写入校验 objectId 格式与存在性（失败 exit 3 不落盘）。
- 宿主新增 `HostObjectStore` 桥接真实 `Session`/`PlanEntity` 实体与持久化记录合并（真实实体优先），创建/更新/删除覆盖实体与文件记录；共享文件存储带 `ownerExe`（宿主固定 `jcc`，兄弟 exe 取当前进程名）、临时文件替换原子写、无显式锁。
- **主代理修正**：`HostObjectStore` 创建实体改用 `DisposeAsync().AsTask().GetAwaiter().GetResult()` 释放、更新逻辑拍平满足嵌套深度/资源释放分析器；`ProtocolFileObjectStore.CreateRecord` 补 `OwnerExe` 归属。
- **真机（临时 USERPROFILE）**：`--jcc-object --create` → `--id` 详情 → `--update` → 详情字段更新 → `--delete` → `--list` 为空，全部 exit 0；非法 ObjectRef `current.session=session:1:does-not-exist` exit 3 且不落盘；存储文件 `ownerExe: "jcc"`。

### 10.6 P16 动态候选执行器、协议 2.0 协商、根帮助配置章节与 TUI

- **动态执行器下沉**：新增 L0 `ProtocolDynamicRunner`（白名单、无 shell、`ArgumentList`、超时杀进程树、非 0/解析失败降级为空候选 exit 0，支持 `lines/json/csv/objectIds`）；宿主 `DynamicCompletionRunner` 改为委托 L0，兄弟 exe 本地 `ProtocolEntry` 同步接入。
- **协议演化**：`JccProtocol.Capabilities` 可选字段与 `ProtocolNegotiationResult.MajorDowngrade`（主版本高于支持版本时标降级并输出忽略说明）；协议值仍为 `1.1`，2.0 为加法可选字段预案。
- **帮助配置章节**：协议渲染的 Text/Markdown/Man 概览在有 codingMap 条目时追加同源配置章节（`jcc-gh --help` 有、`jcc-rg` 无）；宿主 `jcc --help` 仍保留主题式入口帮助（`jcc -h config` 输出协议配置表），属既有富帮助边界。
- **TUI `/config`**：`ArgumentCompletionAssembly` 将 `jcc.yaml` codingMap 中 Enum 条目的 `enumValues` 并入 `/config set <key>` 第三 token 候选（大小写不敏感去重，不覆盖既有候选）；本机未做 TUI 交互截图验收，仅编译与静态核对。
- **真机**：`jcc --jcc-complete --path "prompt --session" --partial ""` 开关开返回真实会话 `Session:1:session-69f97095`、exit 0；开关关 exit 3 未知选项；`jcc --jcc-schema --jcc-protocol-version 2.0` exit 0、stdout 为 1.1、stderr 输出降级警告；根补全 `--partial --` 开关开返回 40 个候选、关 exit 3。
- **重建固化**：协议 YAML/模型/生成器改动后必须对 `gh`/`JoinCode` 等执行 `dotnet build --no-incremental`；历史一次性提取脚本留 `.xxx/` 不入库。

### 10.7 验收与门禁记录

- **构建**：`dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-restore --no-incremental` → **0 警告 / 0 错误**；`modules/tools/gh/gh.csproj`、`modules/tools/rg/rg.csproj` 同参数重建均 0 警告 / 0 错误。
- **单测**：`dotnet test modules/abstractions/abstractions_protocol_tests/Abstractions.Protocol.Tests.csproj -c Debug --no-restore` → **51/51 通过**。
- **静态门禁**：`Verify-GhProtocolConsistency.py`（172 动作对齐）、`Verify-RgProtocolSync.py`（65 长 / 30 短）、`Verify-FeatureFlagCatalog.py`、`Verify-JccaRegulation.py`、`Verify-TaskNumbering.py`、`Verify-DocMetadata.py --check-index`、`Verify-LineEndings.py`、`Verify-ConstClassification.py`（407 项在册，含 `ProtocolDynamicRunner` 两项按内部实现常量登记）全部 exit 0；`ci-architecture.yml` 已接入 gh/rg 两项协议门禁。
- **真机二值证据**（`.xxx/logs/p13-p16/`）：
  - `p13a-gh-auth-status-help-on.txt` / `p13a-gh-auth-status-help-off.txt`：无参叶子协议帮助 vs 旧帮助；
  - `p13a-gh-ci-alerts-help.txt`：`ci alerts --help` exit 0；
  - `p13b-rg-help-on.txt` / `p13b-rg-help-off.txt`：协议根帮助含 `-0`/`-D` vs 旧帮助；
  - `p14-schema-mcp-*.json`、`p14-help-mcp-list.txt`：三命令参数协议投影；
  - `p15a-jcc-schema.json`、`p15a-config-*-on.txt` / `-off.txt`、`p15a-gh-schema.json`；
  - `p15b-object-*.txt`（list/create/detail/update/delete、ObjectRef 非法校验）；
  - `p16-dynamic-complete-on.txt` / `p16-dynamic-complete-off.txt`、`p16-schema-v2.json` / `.err`、`p16-complete-root-on.txt` / `p16-complete-root-off.txt`、`p16-gh-help-on.txt` / `p16-gh-help-root-off.txt`。

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| jcc-gh 协议树补 `ci alerts`、无参叶子协议渲染、gh 一致门禁 | `jcc-gh` help/schema；CI architecture | 已实现 | 已验收（真机 on/off + 门禁 + CI 接入） |
| jcc-rg 6 短名补齐、PrintUsage 协议渲染、双向门禁 | `jcc-rg` help/解析；CI architecture | 已实现 | 已验收（真机 `-D`/help on/off + 门禁） |
| 宿主 mcp_list/mcp_serve/mcp_call/slash_call 参数入协议 | `jcc` schema/help；旧 Arg 源码归档 | 已实现 | 已验收（schema/help 真机） |
| FR-6 binding 生成器与 4 真实配置键、Unix 回退、点号写、ApiKeyRedLine | `jcc --jcc-schema/--jcc-config/--jcc-schema gh` | 已实现 | 已验收（构建 + 单测 + 真机 on/off；Unix 回退仅 schema 验证） |
| 对象真实实体桥接、update/delete、ObjectRef 校验、ownerExe | `jcc --jcc-object` / `--jcc-config` | 已实现 | 已验收（临时 HOME CRUD + 非法引用 exit 3） |
| 动态候选执行器 L0 共享 | 宿主跨 exe 补全、兄弟 `--jcc-complete` | 已实现 | 已验收（真实 `prompt --session` 动态候选 on/off） |
| 协议 2.0 大版本降级与 capabilities | `--jcc-schema --jcc-protocol-version 2.0` | 已实现 | 已验收（exit 0、1.1 stdout、stderr 降级警告） |
| 协议概览追加配置章节 | `jcc-gh --help`（有配置）/ `jcc-rg`（无配置） | 已实现 | 已验收（gh on/off、rg 无配置章节；宿主主题式根帮助保留） |
| TUI `/config set` 协议 Enum 候选并集 | `ArgumentCompletionAssembly` | 已实现 | 已编译；未做 TUI 交互截图验收 |

### 10.8 保留边界（明确不在本轮清理范围）

- 宿主根参数解析仍走既有 `CliArg` / `CliOptionGenerator` 生成解析器，`--help` 文本主题（`options`/`examples`/`scenario`）仍为富帮助手写层；本轮只收敛 mcp 子命令参数并归档其 `[CliOption]` 源码。
- 兄弟 exe 中无真实持久配置/对象的后端（`jcc-rg`/`jcc-update`/`jcc-sandbox`/`jcc-perception` 的部分空间）保持 `codingMap/registry` 空表，不伪造登记。
- `jcc-gh` 执行期仍以 handler 特性 + `gh_cli.yml` 为输入，由静态门禁保证与 YAML 不漂移（未改为运行期直接消费 YAML）。
- TUI `/model`、`/advisor`、`/mcp`、`/plugin` 等实时服务候选仍由引擎服务投影；TUI `/config` 变更新增仅在编译/静态层核对，交互截图待后续 UI 验收。
- `jcc-gh` Unix 回退路径与含点号嵌套节点写路径已落协议与代码，本机 Windows 真机仅验证 schema 声明与 Windows 读路径，Unix 写路径未在 Unix 主机实测。
