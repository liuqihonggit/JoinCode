# TASK373 — 桌面客户端 UI 工作流提示词与布局测量工具

<!-- TASK-STATUS
status: completed
evidence: .xxx/ui-acceptance/（4 张合成 PNG 夹具）；B4 复验：全仓构建 240 项目通过；Brain.Prompts 全量 259 / 关键词 4 例通过；Vision.Tests 142 / Tools.Tests 233 / ToolSearch 10；PromptYamlConsistency 104 yml / Sync-CatalogDocs / DocMetadata / TaskNumbering / LineEndings / JccaRegulation 门禁通过；jcc prompt --section desktop_ui_workflow 输出 8 步全文（原样输出见 §5）
updated: 2026-12-26
-->

- 状态：已完成（2026-12-26）
- 关联：ADR 0241（JCC-A 条例）· ADR 0168（工具参数权限策略）· DSG068（工具三级暴露）· ADR 0080（真机验收）

## 1. 范围

让 Agent 具备完整的桌面客户端 UI 工作流：布局概念（网格/弹性）→ 对齐 → 圆角 → 截图 → 微调 → 循环验证。

1. 联网 + GitHub 调研多种工作流与工具设计（§2.1）。
2. 新增提示词段落 `desktop_ui_workflow` + 关键词拦截注入；按界面技术栈分三类给不同方案（§2.2）。
3. 按缺口制造 4 个确定性工具（零 LLM、纯像素/几何）并接入提示词与工具目录（§2.3）。
4. 第二轮 B4（用户决策：保留 4 个工具、不新增工具）：联网调研 12 组同类工程（§2.4），把颜色对比度（WCAG）、字排、触控目标、状态、缩放与验收证据纪律补进提示词（§2.2）。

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
- 38 个关键词（B4 新增 9 个标 ★）：桌面客户端 / 桌面端 / 桌面应用 / 客户端界面 / 桌面界面 / 界面布局 / 界面微调 / 界面走查 / UI走查 / UI验收 / 界面还原 / 设计稿 / 布局 / 网格布局 / 弹性布局 / 对齐 / 圆角 / 微调 / 间距 / 视觉回归 / 截图对比 / 像素对比 / flexbox / css grid / border-radius / corner radius / visual regression / screenshot diff / pixelmatch / ★颜色对比度 / ★对比度 / ★wcag / ★无障碍 / ★配色 / ★字号 / ★focus-visible / ★color contrast / ★触控目标。英文关键词统一小写，匹配大小写不敏感（HashSet OrdinalIgnoreCase）。
- 三类方案：Web 壳（WebView2 / Electron / Tauri → CSS Grid/Flexbox + getBoundingClientRect）· XAML（Avalonia / WPF / WinUI → Grid/StackPanel/WrapPanel + 样式 token + DevTools）· Win32 / Qt / 自绘（UIA 树 + `detect_ui_elements` → `layout_audit` / `measure_radius`）；只改文案或单处样式走直通分支（6→7→8）；纯只读走查不改代码只出报告。
- 闭环（8 步）：判类型 → 布局概念 → 对齐 → 圆角 → 颜色与可读性（B4 新增）→ 截图（先留基线）→ 微调（先审后修，一次只改一类）→ 循环验证（目标区 diffPixels=0 或整屏 mismatchPercent ≤ 2% 且只剩亚像素/抗锯齿差异，非目标区无新增差异；连续 3 轮无改善即停并汇报；结论只写 通过/未通过/未测+证据）。
- B4 新增规则（§5 颜色与可读性 + 各处补强）：WCAG 2.x 相对亮度公式（sRGB 线性化 c/255 ≤ 0.03928 取 /12.92，否则 ((c/255+0.055)/1.055)^2.4，L=0.2126R+0.7152G+0.0722B，ratio=(L1+0.05)/(L2+0.05)）+ AA 阈值（正文 4.5:1；大字号 ≥24px 或 ≥18.66px 粗体 3:1；非文本组件 3:1；AAA 7:1/4.5:1 仅要求时）+ 必须脚本算不许心算 + 取源码/token 真值不目测 + 浅色/深色/高对比主题分别查 + 半透明/渐变/图片按最差合成色 + 状态不能只靠颜色 + focus-visible 焦点环 ≥3:1；字排底线（正文 ≤2 族、同屏 ≤6 档、字号 ≥12px、行高 1.4~1.6、行长 45~75 字符）；触控目标 ≥44×44px；缩放 100/150/200% 与窄/初始/宽窗口；同心圆角（子圆角 = 父圆角 − 内边距）；颜色最后定 + 语义 token + 禁止组件内硬编码色值；走查先诊断后修（阻断>有害>打磨，位置/证据/违反规则/修复建议）；优先改 token/共享组件；验收结论只允许 通过/未通过/未测。

### 2.3 新增工具（4 个，宿主 MCP + media CLI 节点双实现同语义）

| 工具 | 作用 | 关键参数 / 返回 |
|---|---|---|
| `screenshot_diff` | 基线 vs 当前截图对比 | threshold=12、maxRegions=8、includeDiffImage；返回 verdict(identical/different/sizeMismatch)、diffPixels、mismatchPercent、regions（x/y/w/h/diffPixels/mismatchPercent 降序）、可选 diffImageBase64 |
| `layout_audit` | 元素盒列表对齐/间距/网格审计 | boxesJson、gridUnit=8、tolerance=1、gapTolerance=1、maxGaps=30；返回 offGridCount/gridIssues（delta/nearest）、alignmentClusters（left/right/centerX/top/bottom/centerY）、gapCount/gapIssueCount/gapIssues、ok、summary |
| `measure_radius` | 外接框圆角测量 | imageBase64、x/y/width/height、corner=tl|tr|bl|br、tolerance=24；角部背景连通面积法（面积≈r²(1−π/4)），返回 shape(square/rounded/pill)、radiusPx、horizontalInset/verticalInset、confidence、note |
| `ui_grid_overlay` | 截图叠加对齐网格 | cell=8、originX/Y、majorEvery=8、alpha=110；次线红(255,64,64)、主线蓝(0,110,255)，返回 text + image/png |

### 2.4 同类工程对照（B4 调研，2026-12-26）

| 同类工程 | 做法要点 | 落到本项目 |
|---|---|---|
| [verified-ui](https://www.npmjs.com/package/verified-ui) | 「渲染→按 17 项检查量化→看截图→修到全过才算完成」；检查项含正文对比度 ≥4.5:1 / 大字号 ≥3:1、触控 ≥44×44、正文字体 ≤2 族、同屏字号 ≤6、行高 1.4~1.6、行长 45~75 字符、间距贴 4px 网格、组件内硬编码色值=0 | 提示词 §5 字排/触控/对比度底线 + §2 语义 token 禁硬编码 |
| [overhaul-ui](https://www.npmjs.com/package/overhaul-ui) | 「硬底线 12 条」：正文两套主题都 ≥4.5:1、focus-visible ≥3:1、触控 ≥44×44、无 hover/focus/load 布局抖动；「脚本量你不该用眼估的东西」 | 浅色/深色/高对比主题分别查 + 焦点环 ≥3:1 + 保留测量工具；动效与布局抖动未纳入 |
| [craftwork design-review](https://craftwork.design/skills/design-review) | 10 类走查（层级/间距/字排/颜色对比/组件状态/动效/响应触控/无障碍语义/流程导航/交互连续性）；只读审查：报「错误默认值 + 精确修复 + 为什么」 | §7 改为「先审后修」：先只诊断不改码，每条写位置/证据/违反规则/修复建议；纯只读走查只出报告 |
| [jakubkrehel/skills（better-interface）](https://ir.adyog.com/repos/jakubkrehel/skills/) | 按领域分 skill；HIGH/MEDIUM/LOW 严重度 + 一票 HIGH 升级触发（对比度不达标、键盘无可见焦点、状态只靠颜色、320px/200% 缩放被裁切…）；按用户影响排序 | §7 分级 阻断>有害>打磨；§5 状态不能只靠颜色；§5 缩放与截断检查 |
| [ui-ux-pro-max](https://www.skills.ws/skills/ui-ux-pro-max) | 心智顺序：目的/层级 → 布局节奏 → 字排 → 颜色最后 → 状态与动效；无障碍是每一步的约束而非事后阶段 | §2「颜色最后定」+ §5 无障碍底线放在截图之前 |
| [TasteCheck](https://www.npmjs.com/package/@kyanitelabs/tastecheck) | 设计方向访谈定调；ship gate 给 SHIP/HOLD + 证据；把「非同心圆角」列为工艺缺陷 | §4 同心圆角：子圆角 = 父圆角 − 内边距；§8 结论与证据纪律 |
| [Callstack Figma-to-Code 循环](https://www.callstack.com/blog/building-reliable-ai-design-to-code-loops) | 整屏截图比对；验收阈值：差异像素 < 2%（单像素容差 0.1），或差异图只剩亚像素/抗锯齿；上限 3 轮，到期汇报残余差异 | §8 收敛判据具体化为整屏 ≤2% + 亚像素/抗锯齿判读 + 3 轮熔断（原已有） |
| [techarion UI QA 闭环](https://techarion.com/blog/visual-feedback-loop-claude-screenshots-playwright-ui-qa) | 先按 rubric 评审不改码；按 Blocker/High/Medium/Nit 分级只修高优先项；改 token/共享组件不加一次性像素值；重截对比防回归 | §7「先审后修 / 只修阻断与有害 / 优先改 token 或共享组件」+ §8「非目标区域无新增差异（防回归）」 |
| [Microsoft Windows LOB XAML skill](https://learn.microsoft.com/el-gr/windows/apps/get-started/line-of-business/windows-lob-xaml-skill) | 显示缩放与文字大小分开测（100/150/200/250%）；初始/窄/竖屏窗口；浅色/深色/高对比；验收证据表只写 passed/failed/not tested/blocked，构建成功不等于状态生效 | §5 缩放 100/150/200% 与窄/初始/宽窗口；§8 结论只允许 通过/未通过/未测（写原因）+ 附证据 |
| [a11y-toolkit](https://pypi.org/project/a11y-toolkit/5.67.0/) / [a11y-trace-mcp](https://www.npmjs.com/package/a11y-trace-mcp) / [layout-scan](https://www.npmjs.com/package/layout-scan) | WCAG 对比度数学（色值对、hsl/rgba、图片上取样）、目标尺寸 2.5.8、焦点、快照回归、几何 X-ray，均以 MCP/CLI 供 agent 调用 | 佐证「对比度 = 色值 + 公式」，本轮不新增工具：规则写提示词，算数让 AI 跑脚本/计算器；缺口（截图取色采样）记 §7 |
| [windows-mcp](https://pypi.org/project/windows-mcp/) / [screenmcp](https://www.npmjs.com/package/screenmcp) / [mcp-test-utils](https://lobehub.com/mcp/jeenyjai-mcp-test-utils) | 截图优先；DisplayInventory 先给工作区/DPI/缩放；按窗口或区域截更省 token；UIA 树 + OCR 混合定位 | §6 截图前先确认窗口尺寸/DPI/显示缩放/滚动位置一致；多屏先看显示与 DPI 元数据，优先按窗口或区域截 |
| [agentvision](https://pypi.org/project/agentvision/) / [ui-fix-loop](https://www.npmjs.com/package/@nandoblanco/ui-fix-loop) | render→perceive→report→fix→re-render→diff，给 pass/warn/fail 结论；自动查横向溢出/文本截断/泄漏值；防无限循环止损规则 | §5 不截断/不横向溢出/不嵌套滚动死区；§8 最多 3 轮止损 |
| [ACM: LLM 生成 UI 的无障碍评估](https://dl.acm.org/doi/pdf/10.1145/3744257.3744266) | 无障碍导向提示词能提升若干 WCAG 项的成功数，但总体违规率未必下降（17.32% vs 15.93%） | 提示词给规则，量化仍交给脚本/工具；不因「写了提示词」就免验收 |

## 3. 批次与退出判据

| 批 | 内容 | 退出判据 | 结果 |
|---|---|---|---|
| B0 调研 | 工作流与工具设计调研；盘点现有 media/vision 能力缺口 | 结论表落盘、缺口清单 | 通过 |
| B1 提示词 | 新段 yml + Section 类 + sections.yaml + 关键词单测 + 快照 | 关键词单测通过、快照一致、`Verify-PromptYamlConsistency.py` 通过 | 通过（3 例单测；104 个 yml 通过） |
| B2 工具 | 宿主 4 工具 + DTO + JsonContext；media 节点本地实现 + 权限/策略/目录/锁定数字 | 全仓构建 0 警告；新增 14 例关键点单测通过 | 通过 |
| B3 验收 | 真机（prompt 段落、mcp_list、mcp_call、jcc tool call media）+ 门禁 + 文档 | 真机原样输出留存；门禁通过；索引同步 | 通过 |
| B4 提示词 v2 | 同类工程调研 12 组；提示词补颜色对比度（WCAG）/字排/触控/状态/缩放/证据纪律；关键词 29→38；保留 4 工具不改 | 关键词单测 4 例通过、快照一致、全仓 240 构建过、门禁通过、真机段落输出 8 步全文 | 通过 |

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
| U10 | B4 | `desktop_ui_workflow.yml` 扩为 8 步（新增 §5 颜色与可读性；题头/§1/§2/§4/§6/§7/§8 补强；关键词 +9）；`DesktopUiWorkflowSection.cs` 注释、快照、`resources/prompts/README.md` 同步 | `resources/prompts/sections/rules/desktop_ui_workflow.yml` / `PromptSection.Generator` / 快照 | 是 | 是（真机 `jcc prompt --section desktop_ui_workflow` 输出 8 步全文，见 §5） |
| U11 | B4 | `UserPromptKeywordAnalyzerTests` 新增「颜色对比度/WCAG」例（3→4 例） | `UserPromptKeywordAnalyzerTests` | 是 | 是（关键词 4/4 通过；`Brain.Prompts.Tests` 全量 259/259） |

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

**B4 复验 · 2026-12-26（提示词 v2：保留 4 个工具不改，只改提示词 / 关键词 / 快照 / 文档）**

全仓构建（改动命中 `resources/prompts` 资源生成输入，自动升级全仓）：

```
[全仓] 改动命中契约面/资源生成输入 1 个文件 — 自动升级全仓编译。
    resources/prompts/sections/rules/desktop_ui_workflow.yml
[build] 模式=Fast 项目=240 配置=Debug
[build] 通过：240 个项目，用时 01:43.76
```

测试（`Brain.Prompts.Tests`；快照先以 `JCC_SNAPSHOT_UPDATE=1` 重建并回拷 `snapshots/system_prompt_sections.txt`）：

```
Brain.Prompts.Tests 全量  已通过! 失败: 0，通过: 259，已跳过: 0，总计: 259
AnalyzeInput_DesktopUiWorkflow 4 例（新增「检查这个界面的颜色对比度是否达到 WCAG AA」）  已通过! 失败: 0，通过: 4，已跳过: 0，总计: 4
```

门禁：

```
Verify-PromptYamlConsistency.py  [PROMPT-GATE] OK 104 个 yml 全部通过（yml 为唯一来源）
Sync-CatalogDocs.py --check      [CATALOG] OK 清单与 yml 一致（resources/prompts/README.md：29 kw → 38 kw）
Verify-DocMetadata.py            文书三要素门禁通过（232 份登记文书 / 索引计数对账通过）
Verify-TaskNumbering.py          [OK] 任务编号门禁通过：366 份任务文档，TASK152+ 编号唯一且标题一致
Verify-LineEndings.py            [OK] 索引中的文本文件全部为 LF
Verify-JccaRegulation.py         JCC-A 条例门禁通过
```

真机 · 提示词段落（`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe prompt --section desktop_ui_workflow`，B4 新增与改写的关键段）：

```
完整闭环：判类型 → 布局概念（网格/弹性）→ 对齐 → 圆角 → 颜色与可读性 → 截图 → 微调 → 循环验证；缺证据不得报完成。

## 5 颜色与可读性（按数不按眼）
- 取色只认源码/token 的实际色值（CSS 变量、XAML 画刷、主题文件），禁止凭截图目测；按 WCAG 2.x 公式算对比度：ratio = (L1+0.05)/(L2+0.05)，其中 L = 0.2126R + 0.7152G + 0.0722B；sRGB 通道 c/255 ≤ 0.03928 取 c/255/12.92，否则取 ((c/255+0.055)/1.055)^2.4。必须用脚本/计算器算，禁止心算，把比值与通过/失败写进报告。
- AA 底线：正文 ≥ 4.5:1；大字号（≥ 24px，或 ≥ 18.66px 加粗）≥ 3:1；图标/边框/焦点环/选中态等非文本组件 ≥ 3:1；AAA（7:1 / 4.5:1）仅在明确要求时。浅色、深色、高对比主题分别查，禁止只查一个主题。
- 半透明、渐变、图片背景按最差合成色算；状态和含义不能只靠颜色区分（要配图标或文案）；focus-visible 焦点环必须可见且 ≥ 3:1。
- 字排与触控底线：正文字体 ≤ 2 族、同屏字号 ≤ 6 档、字号 ≥ 12px、正文行高 1.4~1.6、行长 45~75 字符、触控目标 ≥ 44×44px（桌面密排版可按项目 token 定档，但必须统一）。
- 缩放与尺寸：100% / 150% / 200% 显示缩放，以及窄 / 初始 / 宽窗口分别看；长文案和本地化不截断、不横向溢出、不出现嵌套滚动死区。
...
## 8 循环验证（截图对比闭环）
- 收敛判据：目标区域 diffPixels = 0，或整屏 mismatchPercent ≤ 2%（像素容差可调）且差异图只剩亚像素/抗锯齿差异；同时非目标区域无新增差异（防回归），再跑 UI 相关测试/门禁。
- 连续 3 轮无改善就停止并汇报（附基线/当前/差异图三份证据），不得声称已还原。
- 结论只允许写「通过 / 未通过 / 未测（写原因）」；报完成必须附证据（对比数字、截图路径、命令输出），「看起来差不多」不算证据。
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
| 循环验证 | ~25% | ~85% | `screenshot_diff` 量化（diffPixels/mismatchPercent/regions/红标图）+ 收敛判据（B4 具体化：整屏 ≤2% / 亚像素抗锯齿判读 / 防回归）+ 3 轮熔断 + 结论只写 通过/未通过/未测；无自动循环执行器，依赖多轮调用 |
| 颜色对比度 / 可读性（B4） | 0% | ~80% | 提示词 §5：WCAG 2.x 相对亮度公式 + AA/AAA 阈值 + 必须脚本算 + 取源码 token 真值 + 浅/深/高对比主题 + 最差合成色 + 焦点环 ≥3:1 + 状态不只靠颜色；按用户决策不加专用工具，截图取色采样未覆盖 |
| 字排 / 触控 / 缩放 / 状态（B4） | ~10% | ~75% | 提示词 §5：字体 ≤2 族、同屏字号 ≤6 档、字号 ≥12px、行高 1.4~1.6、行长 45~75 字符、触控 ≥44×44、100/150/200% 缩放与窄/初始/宽窗口、不截断不溢出不嵌套滚动；动效与布局抖动未纳入 |
| 关键词拦截/提示词路由 | 0% | ~100% | 38 关键词（B4 +9）+ 4 单测 + 真机段落输出 |
| **整体** | **~35-40%** | **~88%** | 缺口集中在真实 LLM 端到端与真实窗口取景验收 |

## 7. 遗留与注意

- 本次 `help.txt` / `node.yaml` 只手工合入 4 个新工具，未吞并先前已存在的漂移（`clipboard_read`/`clipboard_write`/`select_text`/`cursor_probe` 4 个 host 工具与若干描述差异）；将来全量跑 `migrate_mcp_tools_to_cli_nodes.py --scan modules --category media` 会把它们带出，届时要同步 `cli_groups.yaml`、`tool_permissions.yaml` 与锁定数字。
- media 节点 JSON 默认 encoder 输出中文为 `\uXXXX`（语义等价，宿主侧为真实中文）。
- B4 同类工程调研的共同模式是「提示词给规则与判据，脚本/工具做量化」：a11y-toolkit 等的对比度检查本质是色值对公式，与「提示词要求 AI 用脚本按公式算」等价，因此本轮不新增颜色对比度工具；仅从截图取色估算（无源码的 Win32 / Qt / 自绘界面）与图片背景像素采样仍是缺口，若后续需要再加纯像素取色工具。