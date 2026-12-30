# TASK394 — 独立工具接入样板更新到 ADR 0267 现行架构

- 状态：已完成
- 日期：2026-12-30
- 对应条例：ADR 0267 §4；ADR 0157；TASK390 / TASK393

## 1. 问题边界

`modules/tools/cli_nodes/sample` 是「新增独立工具照此复制」的样板，却仍停留在 ADR 0157 v2 的单节点模式（`ICliToolNode` + `NodeManifestLoader` + `node.yaml` 位置参数），与现行 13 个分组 exe 的 `CliNodeRunner` + `help.txt` + 集中授权 + `policy` 链路完全不同；`file/Program.cs`、`CliNodeRunner.cs`、`cli_node.props` 的注释也残留已删除的「转发宿主 jcc mcp_call」「禁止引用源码生成器」等旧描述。照旧样板接入会写出与单一真相源冲突的工具。

## 2. 批次与退出判据

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 样板重写 | `sample` 改用 `CliNodeRunner.RunAsync(new CliNodeDefinition { ... })`；新增 `SampleCommands.cs`（`sample_echo` local 工具）与 `help.txt`（`-h` 自描述）；`node.yaml` 切到 schema v4 的 `placements/state_scopes/tools`；`csproj` 嵌入 `help.txt`；旧 `SampleNode.cs` 按 ADR 0008 归档到 `.xxx/` | 编译 0/0；真机 `-h` 与 `sample_echo --text` 正常 | 已完成 |
| P2 过时注释校正 | 修 `file/Program.cs`、`CliNodeRunner.cs`、`cli_node.props` 中「转发宿主 / 540 节点 / 禁止源码生成器」等旧描述 | 注释与 ADR 0267 现行链路一致；全量编译 0/0 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `jcc_tool_sample` 现行最小样板（Program / SampleCommands / help.txt / node.yaml / csproj） | 新增独立工具组复制起点 | 是 | 是（编译 0/0；真机 `-h` 输出 1 工具、`sample_echo --text "hello sample"` 输出 `hello sample`、退出码 0） |
| 过时入口注释校正 | `CliNodeRunner` / `file/Program.cs` / `cli_node.props` | 是 | 是（全量编译 0 警告 0 错误；九项门禁全绿；`Abstractions.Primitives.Tools.Tests` 270/270） |

## 4. 已执行验证（2026-12-30）

- `dotnet build modules/tools/cli_nodes/sample/jcc_tool_sample.csproj -c Debug -v:q`：0 警告 0 错误。
- `dotnet build build/sln/JoinCode.slnx -c Debug -v:q`：0 警告 0 错误。
- 真机：`jcc-tool-sample.exe -h` 输出 1 个工具与参数表；`jcc-tool-sample.exe sample_echo --text "hello sample"` 输出 `hello sample`，`exit=0`。
- 门禁：`Verify-ToolCoreBoundary.py`、`Verify-HostProcessIsolation.py`、`Verify-ToolSingleSource.py`、`Verify-ImmutablePrefix.py`、`Verify-ToolSurface.py`、`Verify-ToolGroupNodes.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`、`Verify-LineEndings.py` 全 `[OK]`。
- 测试：`Abstractions.Primitives.Tools.Tests` 270/270 通过（增量编译曾出现 2 条假失败 `CliGroupsIndex_MatchesNodeYaml` / `PolicyFiles_ToolLevelAskMatchesAskBandExactly`；`dotnet build --no-incremental` 全量重建嵌入资源后消失，根因是 git rebase 回写文件时间戳不新导致 MSBuild 跳过 `EmbeddedResource` 重嵌）。

<!-- 🤖 Auto Decision: 把 sample 从单节点 ICliToolNode 迁到 CliNodeRunner 而不是新增第二套样板 / 原因: 现行 13 组共用 CliNodeRunner 的 -h / 参数归一化 / 集中授权 / 退出码，保留旧样板会让新增工具组照抄出另一条链路 / 替代方案: 在 groups/ 下新增 sample 组（会破坏 13 组/679 工具契约）/ 验证: sample 编译与真机 -h / sample_echo 全通过，13 组契约门禁无变化 -->
