# TASK425 — 统一协议 P8：兄弟 exe 的 `--help` / `--jcc-complete` 消费面

- 状态：完成（本机真机验收通过；待 PR/CI）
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
