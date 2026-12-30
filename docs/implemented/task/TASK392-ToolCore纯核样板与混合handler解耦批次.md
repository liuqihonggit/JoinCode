# TASK392 — ToolCore 纯核样板与混合 handler 解耦批次

- 状态：进行中（P2-1 已完成）
- 日期：2026-12-30
- 对应条例：用户第一轮第 7/8/9/10 条；ADR 0266 / ADR 0267；JCC-A 条例第四十三条（分批验证）

## 1. 问题边界（生成目录实测）

宿主 `GeneratedToolHandlerRegistration_JoinCode_Composition` 共 387 条工具、92 个 handler 类；其中同时承载 `in_process` 与 `process` 工具的混合类恰好 **13 个**（`bash` 按 `base.yaml` 静态基础工具例外保留）：

| 混合 handler | in_process | process |
|---|---:|---:|
| `Core.Planning.ToolHandlers.PlanModeToolHandlers` | 3 | 7 |
| `McpToolDispatch.AuthToolHandlers` | 2 | 1 |
| `McpToolDispatch.BriefToolHandlers` | 1 | 2 |
| `McpToolDispatch.CodeIndexToolHandlers` | 17 | 6 |
| `McpToolDispatch.CronToolHandlers` | 3 | 1 |
| `McpToolDispatch.McpAuthToolHandlers` | 1 | 6 |
| `McpToolDispatch.PolicyToolHandlers` | 1 | 1 |
| `McpToolDispatch.SkillToolHandlers` | 2 | 1 |
| `McpToolDispatch.WorkflowToolHandlers` | 5 | 2 |
| `Tools.Handlers.FileToolHandlers` | 4 | 9 |
| `Tools.Handlers.ShellToolHandlers` | 6 | 1 (`bash`) |
| `Tools.Handlers.ToolCreationToolHandlers` | 1 | 2 |
| `Tools.Handlers.WebToolHandlers` | 1 | 2 |

`FilterHostRegistryHandlers` 已在生成期剔出 process 工具对 AI 的暴露；本批要解决的是**代码层重复实现**：宿主 `FileEditLogic` 与分组 exe `FileCommands` 各持一份行编辑/字符串变换算法（`SplitLines` / `ReplaceFirst` / `CountOccurrences` / 行插删）。编码与 BOM 往返已由 `BclFileIO` 统一，不重复抽。

## 2. 批次与退出判据

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 纯核样板（file 组） | 新建 `modules/tools/tool_core/file`（`JoinCode.ToolCore.File`，零 DI/IO/会话）；宿主 `FileEditLogic` 与 `jcc-tool-file` 的 `FileCommands` 共用 `FileTextCore`；新增 `Verify-ToolCoreBoundary.py` | 全量编译 0/0；`Hands.ToolHandlers.Tests` 859/859；门禁通过；真机 `jcc tool call file` allow 档输出正确、ask 档仍拒绝、`mcp_list` 197 | 已完成 |
| P2-1 file 组 patch 纯核 | `JoinCode.ToolCore.File.PatchCore` 统一 `ParsePatch` / `ExtractPatchTargetPaths` / `VerifyContext` / `ApplyHunk` / `BuildContextMismatchMessage` / `ResolvePath` / `SplitLinesForRoundTrip`；宿主 `ApplyPatchLogic`、`FileToolHandlers.Patch` 与 `jcc-tool-file` `FilePatchCommands` 三方消费；`PatchCoreTests` 7 用例 | 全量编译 0/0；`Hands.ToolHandlers.Tests` 866/866、`Hands.Tests` 421/421；边界门禁扩展通过；真机 `jcc tool call file apply_patch` 入口与 Ask 拒绝边界未回归、`file_snip_lines` allow 档输出 a/b/c | 已完成 |
| P2-2 其余分组按实测重复算法抽取 | 仅对「宿主与分组 exe 存在同一算法」的组抽纯核；刻意实现差异（如 web 组宿主用 ReverseMarkdown.Aot、分组 exe 用 BCL 正则轻量版）不强行统一 | 每个纯核有契约测试与双向消费点；`Verify-ToolCoreBoundary.py` 扩展覆盖 | 进行中 |
| P3 csproj 引用边界强制 | 宿主只引用 `HostRuntime` + `ToolCore.*`；`FilterHostRegistryHandlers` 降级为双保险 | 源码/编译期禁止新增宿主 → process 实现引用 | 未开始 |

## 3. 首轮提示词精简（第 7 条）

`resources/prompts/sections/tools/tools.yml` 各 block 总字数 3941 → 2148（−45%），实际首轮选定单个 `execution_legend` 后约 2800 → 1550。执行位细则与 `_retry` 协议移到 `<exe> <工具名> -h`；删除安全 8 条硬约束（解析后事实、delete_path 唯一、编译产物范围、删除主管、指纹、空格路径、硬阈、拒绝后路径）全量保留，仅压缩措辞。`ToolsSectionTests` 的 legend 断言同步更新。

## 4. task_* 放置语义澄清（第 10 条）

`task_create`/`task_update`/`task_get`/`task_output`/`complete_step` 等是**持久化任务定义**，实现在 `jcc-tool-agent` 的 `AgentStateCommands.cs`，读写 workspace 磁盘状态，宿主 `TaskToolHandlers` 已归档至 `JoinCode.LegacyProcessToolHandlers`；`round_gate`/`task_stop`/`task_list_running`/`tool_task_wait` 是**宿主运行态/回合闸门**，操作宿主内存。两者是「定义 vs 运行态」的分层，不是同一流程被误劈，故不改动 placement。

## 5. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `JoinCode.ToolCore.File` / `FileTextCore` | 宿主 `FileEditLogic`、分组 exe `FileCommands` | 是 | 是（866/866；真机 allow 档） |
| `JoinCode.ToolCore.File` / `PatchCore` | 宿主 `ApplyPatchLogic` / `FileToolHandlers.Patch`、分组 exe `FilePatchCommands` | 是 | 是（866/866 + `Hands.Tests` 421/421；真机入口/Ask 边界） |
| `Verify-ToolCoreBoundary.py` 30s 门禁（含 patch 算法） | 本地/CI | 是 | 是 |
| 首轮提示词精简（−45%） | `resources/prompts/sections/tools/tools.yml` → `ToolsSection` | 是 | 是（273/273；探针 tools 恒 9） |
| `task_*` 定义/运行态语义边界 | `tool_exposure.yaml` / `AgentStateCommands` / `system` 组 | 是（澄清） | 是（宿主与分组实现核对） |
| 其余分组纯核与 csproj 隔离 | 各混合 handler | 否 | 否 |

## 6. 已执行验证（2026-12-30）

- `dotnet build build/sln/JoinCode.slnx -c Debug`：0 警告 0 错误。
- 测试：`Hands.ToolHandlers.Tests` 859/859、`Brain.Prompts.Tests` 273/273、`Brain.Context.Tests` 1103/1103、`Llm.Tests` 626/626、`McpToolDispatch.Tests` 572/572（合计 3433 通过、0 失败）。
- 门禁：`Verify-ToolCoreBoundary.py`、`Verify-ImmutablePrefix.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`、`Verify-ToolSurface.py`、`Verify-PromptYamlConsistency.py`、`Verify-ExecutionToolRegistry.py`、`Verify-AiSlashMapWiring.py`、`Verify-ComponentReferences.py`、`Verify-ToolGroupNodes.py` 全部 `[OK]`。
- 真机：`jcc tool call file file_snip_lines` 输出 `a/b/c`；`file_snip_preview` 输出 6 字节 / 3 行；`file_insert_lines` 按 `Policy.Ask` 拒绝（安全边界未回归）；`jcc mcp_list` 的 `total_count` 为 197。
- 真机探针：`Probe-ToolExposureGate.py` gate-off / gate-on 均 `passed: true`，三次请求 `tools` 恒为 9 个静态基础工具。

### P2-1 PatchCore 验证（2026-12-30）

- 全量编译：`dotnet build build/sln/JoinCode.slnx -c Debug -v:q` → 0 警告 0 错误。
- 测试：`Hands.ToolHandlers.Tests` 866/866（含新增 `PatchCoreTests` 7 用例）、`Hands.Tests` 421/421（诊断断言已改消费 `PatchCore`），0 失败。
- 门禁：十项静态门禁全 `[OK]`，其中 `Verify-ToolCoreBoundary.py` 新增 7 条 patch 私有算法禁令与三方 `PatchCore.` 消费校验。
- 真机：`jcc tool call file apply_patch -h` 正常；`apply_patch` 被 `Policy.Ask` 拒绝（无交互 UI 时安全边界未回归）；`file_snip_lines --file_path x.txt --start_line 0 --line_count 3` 输出 `a/b/c`；`Probe-ToolExposureGate.py` gate-off / gate-on 仍 `passed: true`；`jcc mcp_list` 正常。
- 盘点结论：`web` 组宿主用 `ReverseMarkdown.Aot`、分组 exe 用 BCL 正则轻量版（体积基线约束），属刻意实现差异，不强行抽纯核。`media/QuadtreeCodec` 与宿主 `DesktopSceneQuadtreeAnnotator` 为真实重复，留待 P2-2。

<!-- 🤖 Auto Decision: PatchCore.SplitLinesForRoundTrip 与 FileTextCore.SplitLines 并存而不合并 / 原因: 补丁写回必须保留原文件末尾换行，FileTextCore 按 File.ReadAllLines 口径会吞掉尾换行导致每次 apply_patch 产生无意义 diff / 替代方案: 给 FileTextCore 增加 keepTrailingEmptyLine 参数（污染简单纯核 API）/ 验证: PatchCoreTests.SplitLinesForRoundTrip_PreservesTrailingNewline + ApplyPatchLogicTests 12 例 -->
