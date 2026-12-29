# 0265. 工具目录统一入口：基础工具可发现可调用与报错先浮顶

> 根因：基础工具（`resources/tools/base.yaml`：read/write/edit/bash）此前只出现在首轮 tools 字段与 `jcc tool base`，CLI 发现通道（`jcc tool find`/`tree`）与执行通道（`jcc tool call`）都不认它们：`jcc tool call read --file_path ...` 报「未找到工具 'read'」，`jcc tool call file read` 报「分组 'file' 内没有工具 'read'」，`jcc tool find read` 命中不到任何基础工具；连 base.yaml 自带示例 `jcc tool call file read ...` / `jcc tool call shell bash ...` 也必然失败。未知工具与错分组只有泛泛引导、没有相近名建议；`base.yaml` 的 offset 默认值/描述写成 0 起，而运行时校验是 1 起。工具目录两条通道漂移，违背工具友好与报错先浮顶。
> 触发条件：涉及 jcc 工具目录发现/帮助/调用入口（`jcc tool tree|find|help|call|base`、`CliToolCommand`、`CliToolHelp`、`BaseToolSurface`）、`resources/tools/base.yaml` 的示例与参数默认值/描述、未知工具/错分组/缺参错误输出的任何变更时适用；基础工具数量、CLI 节点目录或调用入口变化时重新评估。
> 有效期：2027-12-29（到期复审；基础工具集合或调用入口变更即重估）

- 状态：accepted（2026-12-29）
- 关联：[ADR 0157](0157-tool-exposure-data-driven-node-cli.md)（工具暴露数据驱动 + 节点 CLI） · [ADR 0201](../architecture/0201-real-user-experience-priority-and-evidence.md)（真实用户体验 / 统一结构） · [ADR 0241](../architecture/0241-jcca-project-style-regulation.md)（多级开关与二值验收） · [TASK386](../../task/TASK386-助手工具盘点与工具目录统一入口落地.md)

## 1. 决策

### D1 基础工具是工具目录的一等成员：同一个入口可发现、可读参、可调用

| 入口 | 行为 |
|---|---|
| `jcc tool call <基础工具名> [--参数 值]` | 直接进程内执行宿主的同名工具（read/write/edit/bash），无需分组；`--exe` 显式指定时仍走显式 exe |
| `jcc tool call <基础工具名> --help` / `-h` | 直接输出与 `jcc tool help <基础工具名>` 相同的帮助（入口说明 + 用法 + 参数 + 默认值 + 示例），不把 `--help` 当未知参数交给参数校验 |
| `jcc tool call <分组> <基础工具名>` | 首行说明「分组 X 内没有工具 Y：Y 是基础工具（首轮 tools 字段直接暴露，不属于任何分组）」，次行给出可照抄的正确写法 |
| `jcc tool find <关键词>` | 基础工具命中块置顶输出（id、摘要、可照抄调用示例、`jcc tool help <名>`），随后才是 CLI 节点结果；只有基础工具命中时明确说明「CLI 节点无匹配」而非报「未找到」 |
| `jcc tool help <基础工具名>` | 直接渲染与节点帮助同形的帮助（入口说明 + 用法 + 参数 + 示例），不再只回一句「它不是 CLI 节点，去看 mcp_schema」 |
| `jcc tool tree` / `jcc tool base` | 首行/尾行标出基础工具清单与 `jcc tool call <工具名>` 调用方式，与 CLI 节点共用同一个目录心智模型 |

规则落在 `BaseToolSurface` 纯逻辑（搜索命中、调用示例、命中块渲染、相近名建议、缺参/错参提示语 `UsageHint`/`HelpCommand`）与 `CliToolHelp`（基础工具分支），CLI 入口只做编排，禁止在 `CliToolCommand` 内另写一套匹配/建议/提示规则。

### D2 报错先浮顶：首行错误 → 次行相近建议 → 第三行正确写法

| 场景 | 输出顺序（stderr，逐行） |
|---|---|
| 未知工具 `jcc tool call reed` | ① `未找到工具 'reed'。` ② `你是不是想用: read（基础工具，直接 jcc tool call read）` ③ 可用分组与正确写法 |
| 组内未知工具 `jcc tool call file snip` | ① `分组 'file' 内没有工具 'snip'。` ② `你是不是想用: ...（本组内；jcc tool call file <工具名>）` ③ 该组工具数与 `jcc tool help file` |
| 未知节点 `jcc tool help docxx` | ① `未找到节点 'docxx'。你是不是想用: ...` ② 正确写法（`jcc tool find` → `jcc tool help`） |
| `jcc tool find` 0 命中 | 结果区后追加 `你是不是想用: ...`（候选同时覆盖基础工具与 CLI 节点/组内工具） |
| 缺参/参数非法（工具侧既有契约） | 单行 JSON `message` 先写「工具 X 缺少必填参数: Y」，紧跟 `正确写法: jcc tool call X --必填 <必填>；参数详情: jcc tool help X`；未知参数先列可用参数与最相近参数，再以 `用 jcc tool help X 查看完整参数表` 结尾（非统一入口路径如 `mcp_call` 保持 `jcc mcp_schema` 原提示） |

相近名评分复用 `CliNodeRunner.Suggest`（包含关系优先、编辑距离 ≤2），与分组 exe 内「未知工具」提示同一套规则；基础工具命中时标注其调用方式，避免建议了名字却仍不会调。

### D3 base.yaml 是基础工具示例与默认值的单一来源，必须与运行时校验一致

- 示例一律使用统一入口：`jcc tool call read --file_path ...`、`jcc tool call bash --command ...`（不再出现不存在的 `file read` / `shell bash` 分组写法）。
- `read.offset` 描述与默认值均为 1 起（与 `FileToolHandlers.Read` 的 `ValidateRange(offset, 1, ...)` 及 `offset - 1` 换算一致）；默认值不得指向必然校验失败的值。
- `jcc tool call` 无参用法示例使用真实存在的工具名（`file_snip_preview` 而非不存在的 `file_read`）。

### D4 开关与回退

| key | env | 父开关 | 默认 | fail_safe | 行为 |
|---|---|---|---|---|---|
| `ToolCatalogUnified` | `JCC_TOOL_CATALOG_UNIFIED` | — | `true` | `true` | 开：D1 统一入口 + D2 统一报错结构生效；关：回退旧行为（基础工具不可经 tool call/find/help 发现调用，示例外的引导文案保持旧版） |
| `ToolCatalogSuggestions` | `JCC_TOOL_CATALOG_SUGGESTIONS` | `ToolCatalogUnified` | `true` | `true` | 开：未知工具/错分组/未知节点/find 0 命中给出「你是不是想用」相近建议；关：只报错与正确写法，不给建议（统一入口仍生效） |

带开关的行为变更按 ADR 0243 D2 做「关 → 开」同输入真机二值验收并把原样输出写入 TASK386；子开关单独做二值对照。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 把 read/write/edit/bash 也登记进 file/shell 分组 node.yaml，走分组 exe | 与「首轮 tools 字段直接暴露、宿主内核实现」的设计冲突：分组 exe 里没有这些实现，复制一份必然两套行为漂移；且 `jcc tool call` 会多起进程 |
| 只在报错里加一句「基础工具请用首轮 tools 字段」 | 模型/用户照 base.yaml 示例执行仍失败；find 搜不到基础工具，问题没有解决 |
| 各入口各自用字符串包含做相近建议 | 与分组 exe 内 `CliNodeRunner.Suggest` 规则不一致，且两字查询会命中大量无关项；统一到 `BaseToolSurface` 一处 |
| 不给开关直接改行为 | 违反 JCC-A 条例第十三条（行为变更必须可开关并做二值验证） |

## 3. 后果

- 正面：工具目录只有一个心智模型——基础工具与 CLI 节点同入口可发现、可读参、可调用；报错首行即问题、次行即出路；base.yaml 示例照抄即可用；`offset` 默认值不再诱导必然报错。
- 负面：`jcc tool find <基础工具名>` 的输出多了一个置顶块；`jcc tool call <分组> <基础工具名>` 的旧报错文案变为带正确写法的定向提示（依赖旧文案的脚本需改按退出码 2 判定）。
- 中性：`ToolCatalogUnified=false` 时输出与改动前一致；未授权分组/工具域裁剪提示保持不变。
