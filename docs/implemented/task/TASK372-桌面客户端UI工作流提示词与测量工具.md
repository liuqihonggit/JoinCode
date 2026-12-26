# TASK372 — 桌面客户端 UI 工作流提示词与布局测量工具

<!-- TASK-STATUS
status: completed
evidence: .xxx/ui-acceptance/（4 张合成 PNG 夹具）；全仓构建 240 项目通过；Vision.Tests 142 / Tools.Tests 233 / ToolSearch 10 / Brain.Prompts 33 通过；8 项门禁通过；jcc prompt --section desktop_ui_workflow、jcc mcp_call、jcc tool call media 真机原样输出见 §5
updated: 2026-12-26
-->

- 状态：已完成（2026-12-26）
- 关联：ADR 0241（JCC-A 条例）· ADR 0168（工具参数权限策略）· DSG068（工具三级暴露）· ADR 0080（真机验收）

## 1. 范围

让 Agent 具备完整的桌面客户端 UI 工作流：布局概念（网格/弹性）→ 对齐 → 圆角 → 截图 → 微调 → 循环验证。

1. 联网 + GitHub 调研多种工作流与工具设计（§2.1）。
2. 新增提示词段落 `desktop_ui_workflow` + 关键词拦截注入；按界面技术栈分三类给不同方案（§2.2）。
3. 按缺口制造 4 个确定性工具（零 LLM、纯像素/几何）并接入提示词与工具目录（§2.3）。

不改面：不引入外部依赖与外部服务；不新增功能开关（提示词按关键词注入，工具只读无副作用）；不改既有桌面自动化工具语义。

## 2. 调研与方案

### 2.1 调研结论（网上 + GitHub）

| 来源 | 做法要点 | 落到本项目 |
|---|---|---|
| OpenAI CUA / Anthropic computer use | 截图 → 推理 → 动作 → 再截图的循环；每步以新截图为准 | 7 步闭环强调「缺证据不得报完成」，每轮微调后重截 |
| Surfer 2（Orchestrator + Navigator + Validator）、UFO² | 规划/执行/验证分角；UIA 控件树与视觉混合定位 | 「判类型」先取真值（DevTools / Live Visual Tree / UIA），视觉测量兜底 |
| pixelmatch / ODiff / reg-suit / BackstopJS / Playwright `toHaveScreenshot` | 基线-当前像素对比 + 阈值 + 变化区域聚类 + 红标差异图 | `screenshot_diff`：单通道阈值（默认 12）、16px 格 BFS 连通变化区域、按差异降序 regions、可选红标差异图 |
| oneshot-ui MCP、winvision-mcp | compare / converge / assert_visual + 标注截图 | `ui_grid_overlay`（8px 格叠线）、`measure_radius`、`layout_audit` |
| Avalonia DevTools MCP、FlaUI / Inspect.exe / Accessibility Insights | 控件树 / 盒模型 / 属性真值 | 提示词要求 XAML 看 DevTools / Live Visual Tree，Web 壳看 `getBoundingClientRect` / `getComputedStyle` |
| frontend-design 思路 | 8pt 间距基数、圆角/字号 token、先出 v0 骨架 | `layout_audit` 默认 `gridUnit=8`；提示词要求 token 档位与 v0 草图 |

### 2.2 提示词与关键词拦截

- 提示词：`resources/prompts/sections/rules/desktop_ui_workflow.yml`（唯一来源）+ `DesktopUiWorkflowSection.cs`（`InjectOn=Keyword`）+ `sections.yaml` 注册（放在 `binary_switch_acceptance` 之后、`intent_goal_wish` 之前，按段序取首个命中，压过结构化任务段落）。
- 29 个关键词：桌面客户端 / 桌面端 / 桌面应用 / 客户端界面 / 桌面界面 / 界面布局 / 界面微调 / 界面走查 / UI走查 / UI验收 / 界面还原 / 设计稿 / 布局 / 网格布局 / 弹性布局 / 对齐 / 圆角 / 微调 / 间距 / 视觉回归 / 截图对比 / 像素对比 / flexbox / css grid / border-radius / corner radius / visual regression / screenshot diff / pixelmatch。
- 三类方案：Web 壳（WebView2 / Electron / Tauri → CSS Grid/Flexbox + getBoundingClientRect）· XAML（Avalonia / WPF / WinUI → Grid/StackPanel/WrapPanel + 样式 token + DevTools）· Win32 / Qt / 自绘（UIA 树 + `detect_ui_elements` → `layout_audit` / `measure_radius`）；只改文案或单处样式走直通分支（5→6→7）。
- 闭环：判类型 → 布局概念 → 对齐 → 圆角 → 截图（先留基线）→ 微调（一次只改一类）→ 循环验证（收敛判据：目标区 diffPixels=0 或 mismatchPercent ≤ 阈值且非目标区无新增差异；连续 3 轮无改善即停并汇报）。

### 2.3 新增工具（4 个，宿主 MCP + media CLI 节点双实现同语义）

| 工具 | 作用 | 关键参数 / 返回 |
|---|---|---|
| `screenshot_diff` | 基线 vs 当前截图对比 | threshold=12、maxRegions=8、includeDiffImage；返回 verdict(identical/different/sizeMismatch)、diffPixels、mismatchPercent、regions（x/y/w/h/diffPixels/mismatchPercent 降序）、可选 diffImageBase64 |
| `layout_audit` | 元素盒列表对齐/间距/网格审计 | boxesJson、gridUnit=8、tolerance=1、gapTolerance=1、maxGaps=30；返回 offGridCount/gridIssues（delta/nearest）、alignmentClusters（left/right/centerX/top/bottom/centerY）、gapCount/gapIssueCount/gapIssues、ok、summary |
| `measure_radius` | 外接框圆角测量 | imageBase64、x/y/width/height、corner=tl|tr|bl|br、tolerance=24；角部背景连通面积法（面积≈r²(1−π/4)），返回 shape(square/rounded/pill)、radiusPx、horizontalInset/verticalInset、confidence、note |
| `ui_grid_overlay` | 截图叠加对齐网格 | cell=8、originX/Y、majorEvery=8、alpha=110；次线红(255,64,64)、主线蓝(0,110,255)，返回 text + image/png |

## 3. 批次与退出判据

| 批 | 内容 | 退出判据 | 结果 |
|---|---|---|---|
| B0 调研 | 工作流与工具设计调研；盘点现有 media/vision 能力缺口 | 结论表落盘、缺口清单 | 通过 |
| B1 提示词 | 新段 yml + Section 类 + sections.yaml + 关键词单测 + 快照 | 关键词单测通过、快照一致、`Verify-PromptYamlConsistency.py` 通过 | 通过（3 例单测；104 个 yml 通过） |
| B2 工具 | 宿主 4 工具 + DTO + JsonContext；media 节点本地实现 + 权限/策略/目录/锁定数字 | 全仓构建 0 警告；新增 14 例关键点单测通过 | 通过 |
| B3 验收 | 真机（prompt 段落、mcp_list、mcp_call、jcc tool call media）+ 门禁 + 文档 | 真机原样输出留存；门禁通过；索引同步 | 通过 |

## 4. 四列验收表

| 编号 | 批 | 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|---|---|
| U01 | B1 | `desktop_ui_workflow.yml` + `DesktopUiWorkflowSection.cs` + `sections.yaml` 注册 | `resources/prompts/sections.yaml` / `PromptSection.Generator` | 是 | 是（真机 `jcc prompt --section desktop_ui_workflow` 输出 7 步全文） |
| U02 | B1 | 关键词拦截：`UserPromptKeywordAnalyzer` 新增 3 例（中文、英文、优先级压过结构化任务） | `UserPromptKeywordAnalyzerTests` / 快照 `system_prompt_sections.txt` | 是 | 是（`Brain.Prompts.Tests` 33/33 通过） |
| U03 | B2 | 宿主 `LayoutAuditToolHandlers` 4 个 `[McpTool]`（vision）+ `LayoutAuditModels` DTO + `VisionJsonContext` | `LayoutAuditToolHandlers.cs` / `VisionJsonContext.cs` | 是 | 是（`jcc mcp_list` 4 条；`jcc mcp_call` 4 个工具原样输出见 §5） |
| U04 | B2 | media 节点本地实现 `LayoutCommands` + `MediaCommands.Handlers` +4 | `modules/tools/cli_nodes/groups/media/private/LayoutCommands.cs` | 是 | 是（`jcc tool call media <4 工具>` 原样输出见 §5） |
| U05 | B2 | 权限与目录：`tool_permissions.yaml` allow +4（193→197，总 491→495）、`policies/media.yaml` +4 工具参数白名单、`policy_trust.yaml` 哈希、`cli_groups.yaml`/`tool_catalog.yaml`（672） | `resources/tools/*` / 锁定测试数字 | 是 | 是（`Tools.Tests` 233/233；`Verify-ToolNodes.ps1 -DeclarationsOnly` 668 工具 / 隔离 387） |
| U06 | B2 | 生成器误报修复：`migrate_mcp_tools_to_cli_nodes.py` 的 `REGISTRY_DECL_RE` 只匹配 `Dictionary<string, CliNodeHandler>` 注册表 | `scripts/migrate_mcp_tools_to_cli_nodes.py` | 是 | 是（`--index-only` 生成 672 工具通过） |
| U07 | B2 | 关键点单测 14 例（diff 相同/变化/红标图/尺寸不一致/非法参数；layout ok/偏差/间距/非法输入；radius 圆角/方角/胶囊/非法；overlay 尺寸保持/非法） | `LayoutAuditToolHandlersTests.cs` | 是 | 是（14/14 通过；`Vision.Tests` 全量 142/142） |
| U08 | B3 | 真机夹具与输出留档 | `.xxx/ui-acceptance/` | 是 | 是（原样输出见 §5） |
| U09 | B3 | 文档与索引同步 | 本 TASK 文档 + `docs/README.md` 计数 | 是 | 是（`Verify-DocMetadata.py` 通过） |

## 5. 验收命令与真实输出

**全仓构建**（跨域契约变更 + 资源生成输入，自动升级全仓）：

```
[全仓] 改动命中契约面/资源生成输入 7 个文件 — 自动升级全仓编译。
[build] 模式=Fast 项目=240 配置=Debug
[build] 通过：240 个项目，用时 01:59.43
```

**media 节点 exe**：

```
已成功生成。
    0 个警告
    0 个错误
```

**测试**：

```
Vision.Tests        已通过! 失败: 0，通过: 142，已跳过: 0，总计: 142
  LayoutAuditToolHandlersTests  已通过! 失败: 0，通过: 14，已跳过: 0，总计: 14
Tools.Tests         已通过! 失败: 0，通过: 233，已跳过: 0，总计: 233
ToolSearchToolHandlersTests  已通过! 失败: 0，通过: 10，已跳过: 0，总计: 10
Brain.Prompts（UserPromptKeywordAnalyzerTests | SystemPromptSectionSnapshotTests）已通过! 失败: 0，通过: 33，已跳过: 0，总计: 33
```

**门禁**：

```
Verify-ToolNodes.ps1 -DeclarationsOnly  共 13 组 / 668 个工具，声明隔离 387（57%）；声明自洽 OK
Verify-ToolGroupNodes.py     结果: [OK] 三处清单一致（13 组）
Verify-ToolSurface.py        [OK] 工具与命令表面四表一致
Verify-ToolExecutionPolicy.py [OK] node.yaml 与执行语义注册表一致
Verify-PromptYamlConsistency.py [PROMPT-GATE] OK 104 个 yml 全部通过
Verify-ToolParamNames.py     参数名归一化一致：36 项抽查全部通过
Verify-TaskNumbering.py      [OK] 任务编号门禁通过
Verify-LineEndings.py        [OK] 索引中的文本文件全部为 LF
Verify-ConstClassification.py [OK] 数值常量分类台账通过：384 项在册（新增 6 项登记为 internal）
Verify-DocMetadata.py        文书三要素门禁通过（索引计数 implemented/task 230 对账通过）
Verify-JccaRegulation.py     JCC-A 条例门禁通过
Sync-CatalogDocs.py --check  [CATALOG] OK 清单与 yml 一致
```

**真机 · 提示词段落**（`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe prompt --section desktop_ui_workflow`，节选）：

```
# 桌面客户端 UI 工作流（短提示 · 按需注入）

完整闭环：判类型 → 布局概念（网格/弹性）→ 对齐 → 圆角 → 截图 → 微调 → 循环验证；缺证据不得报完成。

## 1 判类型（不同种类不同方案）
- Web 系桌面壳（WebView2 / Electron / Tauri，HTML+CSS）→ CSS Grid / Flexbox；取真值用 DevTools 或页面 getBoundingClientRect / getComputedStyle，别靠目测。
- Avalonia / WPF / WinUI（XAML）→ 二维对齐用 Grid（RowDefinitions/ColumnDefinitions），一维堆叠用 StackPanel，自适应换行用 WrapPanel；圆角/间距走样式 token；用 Avalonia DevTools / Live Visual Tree 看实际盒模型。
- Win32 / Qt / 自绘 → UIA 树 + 像素测量（detect_ui_elements → layout_audit / measure_radius）。
- 只改文案或单处样式 → 跳过布局概念，直接进 5→6→7。
```

**真机 · MCP 注册**（`jcc mcp_list`）：新增 `layout_audit` / `screenshot_diff` / `ui_grid_overlay` / `measure_radius` 4 条（category=vision，kind=Mcp）。

**真机 · 宿主工具**（`jcc mcp_call <tool>`，夹具 `.xxx/ui-acceptance/baseline.png` 与 `current.png`：64×64 白底，蓝矩形高度 32→24，差 256 像素）：

```
=== jcc mcp_call screenshot_diff ===
{"ok":true,"data":{"sameSize":true,"width":64,"height":64,..."totalPixels":4096,"diffPixels":256,"mismatchPercent":6.25,"verdict":"different","regions":[{"x":16,"y":32,"width":32,"height":16,"diffPixels":256,"mismatchPercent":50}],"diffImageBase64":"iVBORw0KGgo..."}}

=== jcc mcp_call layout_audit ===
ok=False offGrid=2 gapIssue=1 gapCount=1 summary=未通过：2 个盒子，off-grid 2 处，间距异常 1 处 → 先修偏差最大的项
[{"name":"标题","edge":"left","value":50,"nearest":48,"delta":2},{"name":"标题","edge":"right","value":114,"nearest":112,"delta":2}]
{"a":"卡片","b":"标题","axis":"x","gap":2,"nearest":0,"delta":2}

=== jcc mcp_call measure_radius (rounded.png，半径 8) ===
{"shape":"rounded","radiusPx":7,"horizontalInset":5,"verticalInset":5,"confidence":"high","corner":"tl","x":8,"y":8,"width":64,"height":32,"backgroundColor":"#FFFFFF","foregroundColor":"#1E5AC8",...}

=== jcc mcp_call ui_grid_overlay ===
{"ok":true,"data":{"content":[{"type":"text","text":"网格叠加完成：64x64 cell=8 origin=(0,0) majorEvery=4 alpha=110"},{"type":"image","data":"iVBORw0KGgo..."}]}}
```

**真机 · media CLI 节点**（直接运行 exe 被策略拒绝 `[CLI-AUTH] denied … 正确写法: jcc tool call <分组> <工具> --参数 值`；走宿主 broker 路径）：

```
=== jcc tool call media screenshot_diff ===
{"sameSize":true,"width":64,"height":64,...,"diffPixels":256,"mismatchPercent":6.25,"verdict":"different","regions":[{"x":16,"y":32,"width":32,"height":16,"diffPixels":256,"mismatchPercent":50}]}

=== jcc tool call media layout_audit ===
{"gridUnit":8,"tolerance":1,"boxCount":2,"offGridCount":2,...,"ok":false,...}

=== jcc tool call media measure_radius ===
{"shape":"rounded","radiusPx":7,"horizontalInset":5,"verticalInset":5,"confidence":"high",...}

=== jcc tool call media ui_grid_overlay ===
len=614 prefix=iVBORw0KGgoAAAANSUhEUgAA
```

**未验证路径及原因**：

- 真实 LLM 端到端走查（模型经关键词命中后按提示词连续多轮调用工具改代码）：未接真实模型，仅验证段落注入、工具注册与工具个体行为。
- 真实桌面应用截图 + `screenshot(scope=window)` → `screenshot_diff` 全链路：用合成 PNG 夹具代替，未对真实 GUI 窗口取景。
- 高 DPI 缩放实机：`measure_radius` 的 DPI 换算仅在提示词/NOTE 中说明，未做 125%/150% 缩放实测。

## 6. 满足度评估（改前 → 改后）

| 环节 | 改前 | 改后 | 依据 |
|---|---|---|---|
| 布局概念（网格/弹性） | ~20% | ~75% | 三类技术栈方案 + 8pt 基数/token/v0 规则 + `layout_audit` 贴格校验；不含自动生成布局代码 |
| 对齐 | ~35% | ~90% | `layout_audit`（off-grid/对齐簇/间距）+ `ui_grid_overlay`；合成盒真机通过 |
| 圆角 | 0% | ~85% | `measure_radius` 面积法（r=8→7、置信 high、方角/胶囊分类）；仅图像估算，要求 box 贴外缘 |
| 截图 | ~90-95% | ~95% | 原有 `screenshot(scope=screen/window/region)` + `wait_for_idle` + 新增 `ui_grid_overlay` |
| 微调 | ~60% | ~75% | 原有输入/点击/拖拽/窗口工具 + 提示词「一次只改一类 + 按类自检」；改代码后重建仍靠既有构建工具 |
| 循环验证 | ~25% | ~85% | `screenshot_diff` 量化（diffPixels/mismatchPercent/regions/红标图）+ 收敛判据与 3 轮熔断；无自动循环执行器，依赖多轮调用 |
| 关键词拦截/提示词路由 | 0% | ~100% | 29 关键词 + 3 单测 + 真机段落输出 |
| **整体** | **~35-40%** | **~85%** | 缺口集中在真实 LLM 端到端与真实窗口取景验收 |

## 7. 遗留与注意

- 本次 `help.txt` / `node.yaml` 只手工合入 4 个新工具，未吞并先前已存在的漂移（`clipboard_read`/`clipboard_write`/`select_text`/`cursor_probe` 4 个 host 工具与若干描述差异）；将来全量跑 `migrate_mcp_tools_to_cli_nodes.py --scan modules --category media` 会把它们带出，届时要同步 `cli_groups.yaml`、`tool_permissions.yaml` 与锁定数字。
- media 节点 JSON 默认 encoder 输出中文为 `\uXXXX`（语义等价，宿主侧为真实中文）。