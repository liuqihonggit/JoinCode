# TASK392 — ToolCore 纯核样板与混合 handler 解耦批次

- 状态：已完成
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
| P2-2 其余分组实测盘点 | 按方法级比对宿主与 13 个分组 exe：仅 file 组存在同 DTO 模型下的成段重复算法；其余为结构性隔离导致的必要差异或 2–3 行枚举映射，不强行抽纯核 | 盘点结论落档；`Verify-ToolCoreBoundary.py` 覆盖全部已抽纯核 | 已完成 |
| P3 csproj 引用边界强制 | 新增 `Verify-HostProcessIsolation.py`（30s 上限），锁定 52 个宿主生产项目与 13 个分组 exe 双向零跨界引用；`FilterHostRegistryHandlers` 明确定位为暴露层双保险 | 门禁通过；源码/编译期禁止新增宿主 ↔ process 实现引用 | 已完成 |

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
| 其余分组实测盘点（不强行抽纯核） | web / search / media / agent | 是（盘点结论） | 是（方法级比对 + 依赖约束核对） |
| `Verify-HostProcessIsolation.py` 30s 门禁 | 本地/CI | 是 | 是（52 宿主 / 13 分组 exe 双向 0 违规） |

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
### P2-2 实测盘点与 P3 隔离门禁（2026-12-30）

- 方法级比对宿主 1982 个 `.cs` 与 13 个分组 exe 的私有实现：成段重复算法仅 file 组两处（`FileTextCore`、`PatchCore`），均已抽纯核。
- 不抽纯核的结构性原因：
  - `web` 组：宿主用 `ReverseMarkdown.Aot`，分组 exe 受 81 DLL / 16MB 体积基线约束用 BCL 正则轻量版，属刻意实现差异。
  - `search` 组：宿主 `Infrastructure.Utils.Text.GlobMatcher` 仅支持 `*?`，分组 `GlobMatcher` 实现 ripgrep 语义（`**` / `[]` / `{}` / basename-only），语义不同。
  - `media` 组：`QuadtreeCodec` 与宿主 `QuadtreeEncoder` 同算法，但抽象层 DTO 带 `[EnumValue]` 元数据特性且 `Vision.csproj` 依赖 SkiaSharp；抽纯核会引入双层同构 DTO 与宿主映射，增加理解成本，故保持注释标明来源的隔离副本。
  - `media` 键位 `ExtraClickCount` / `IsExtendedVirtualKey` 为 2–3 行枚举映射，依赖各自枚举与 Win32 常量，不值得抽。
- P3 门禁：`Verify-HostProcessIsolation.py` 通过（52 宿主生产项目 / 13 分组 exe 双向零跨界引用，`FilterHostRegistryHandlers` 与两份放置配置在位）。

<!-- 🤖 Auto Decision: P2 只抽 file 组 FileTextCore / PatchCore，其余分组按实测差异保留隔离副本 / 原因: 其余所谓重复或为体积基线/语义/抽象层元数据特性导致的结构性差异，或为 2-3 行枚举映射；强抽会引入双层同构 DTO 与映射层，反而不利于理解 / 替代方案: 12 组各建一个 ToolCore 项目（空壳或映射层）/ 验证: 1982 宿主文件方法级比对 + Verify-ToolCoreBoundary.py + Verify-HostProcessIsolation.py -->

<!-- 🤖 Auto Decision: PatchCore.SplitLinesForRoundTrip 与 FileTextCore.SplitLines 并存而不合并 / 原因: 补丁写回必须保留原文件末尾换行，FileTextCore 按 File.ReadAllLines 口径会吞掉尾换行导致每次 apply_patch 产生无意义 diff / 替代方案: 给 FileTextCore 增加 keepTrailingEmptyLine 参数（污染简单纯核 API）/ 验证: PatchCoreTests.SplitLinesForRoundTrip_PreservesTrailingNewline + ApplyPatchLogicTests 12 例 -->
