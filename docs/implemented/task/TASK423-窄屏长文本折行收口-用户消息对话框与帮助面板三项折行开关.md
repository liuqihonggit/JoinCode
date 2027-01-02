# TASK423 — 窄屏长文本折行收口（用户消息 + 阻塞式对话框/选择器 + 帮助面板）

- 状态：已完成
- 日期：2027-01-02
- 对应条例：ADR 0241 第十三条（UI 变更须真机截图验收）/ 第二十五条（行为变更须说明）；ADR 0080（真机验收与关键快捷键必测清单）；ADR 0194（测试只守关键点）
- 关联：TASK422（PR #1246，TUI 留白/呼吸感专项，已合入 main）、TASK420（TUI 美学 20 开关）、TASK418（补全列表/输入框会话区体验）

## 1. 背景与目标

只读审计（响应式/内容呈现/键盘发现性）确认：主对话与阻塞式对话框在 60–80 列窄屏存在多处关键信息被右缘硬裁，测高与宽度无关导致后续内容压叠或越界：

- `UserMessageItem.MeasureHeight(int width) => 2`，`RenderUser` 把显式换行折叠为空格后单行写出，长 prompt / 多行 prompt 在窄屏被右缘硬裁；
- 权限确认、AskQuestion、模型选择器、会话选择器、全局搜索五类阻塞对话框的描述句、题干、选项标签与底部提示单行截断，且 `MeasureHeight` 与实际占用行数不随宽度变化；
- `HelpPanel` 固定静态 12 行（`Lines.Length + 1`），长键位行在窄屏被右缘裁掉（鼠标行约 75 列、宽度不足时整段不可见）；
- 真机发现 `HelpPanel` 既往文案「ctrl+c 复制最后回复」与现行分派不符：闲时 Ctrl+C 为双击退出确认（忙时为打断），顺带校正文案并缩短行宽避免折行孤字。

目标：三项窄文本收口全部走 `TuiParam` 开关（默认开、可单独置 0 逐字节回退旧行为），复用既有折行算法、不碰引擎/桥协议/历史回放，所有 `MeasureHeight` 与实际渲染同源。

## 2. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 用户消息折行 | `Message.UserWrapLines`（int，默认 1）：1 = 保留 `\n`/`\r\n` 拆行并按主列宽度软折，首行 `❯ ` 前缀占 2 列、续行正文对齐第 2 列；0 = 旧单行折叠换行 + 右缘裁剪、高度恒 2 | 复用 `TranscriptLines.Wrap`（CJK 逐字/ASCII 词边界/超长 token 硬断）；可用列宽 = 帧宽 − 3（前缀 2 + 右侧留白 1），与 `RenderUser` 的 `textRight = frame.Right - 1` 严格一致，避免折行比绘制宽 1 列丢字 |
| 对话框折行 | `Dialog.WrapLongText`（int，默认 1）：1 = 五类阻塞对话框关键文本按各自可用宽度折行并同步测高；0 = 旧单行裁剪与旧高度公式 | 统一复用 `PermissionTextWrap.Wrap`（显式换行拆段 + 宽字符按 2 列 + 词边界）；每类 item 的 `MeasureHeight(width)` 与 `Render` 共用同一宽度扣除与同一 helper，避免压叠/越右界 |
| 帮助面板折行 | `HelpPanel.WrapLongLines`（int，默认 1）：1 = 键位行按面板可用宽度折行并派生 `HeightFor(width)`，`ReplView` 布局链按主列 `column.Width` 消费；0 = 旧 `Lines.Length + 1` 静态高度与单行裁剪 | 保留 TASK422 的 `DialogPaddingX` 内缩、TASK418 顶边框与标题样式；可用列宽 = 帧宽 − 2 − 2×pad |
| 开关读取 | 三个属性非缓存，每次读 `TuiParams.GetInt(...)`（yml 末尾追加，fail-closed 登记机制） | 与 TASK420/422 开关一致；运行期环境变量 `JCC_TUI_PARAM_*` 覆盖即时生效；`tui_params.yml` 仅在末尾追加不重排既有参数 |
| 真机证据 | 复用 `.xxx/wt_rec418.py` 链，新建 scratch `.xxx/wt_rec423.py`：WT 60 列物理窄窗 + ffmpeg 录制，抽帧核对 | 真实 Windows Terminal + SendInput + `mock_418_demo.py 34567 rich`；60×42 主场景 / 60×30 权限与快捷键场景，验收 scratch 不入库 |

### 2.1 新增 `TuiParam`（3 个，均 int）

| 参数 | 默认 | 作用 |
|---|---|---|
| `Message.UserWrapLines` | 1 | 用户消息保留换行并按主列宽度软折、续行缩进对齐；0 = 旧单行折叠换行 + 右缘裁剪 |
| `Dialog.WrapLongText` | 1 | 权限/问答/模型/会话/全局搜索的描述句、题干、选项标签、底部提示折行并同步测高；0 = 旧单行裁剪 |
| `HelpPanel.WrapLongLines` | 1 | 帮助面板长键位说明折行并派生高度；0 = 旧静态单行裁剪 |

## 3. 改动明细

### 3.1 源码

- **用户消息**：`MessageItems.cs`（`UserMessageItem` 按帧宽缓存 `BodyLines`，`MeasureHeight = 1 + BodyLines(width).Length`，Render 消费同一行集）、`MessageRenderer.cs`（`WrapUserLines` 拆显式换行 + `TranscriptLines.Wrap`，逐行铺背景/ hover 底、续行对齐 col X+2、保留 ultrathink 彩虹高亮；开关 0 原旧单行逻辑提取为 `RenderUserSingleLine`）。
- **阻塞式对话框/选择器**：`PermissionRequestItem.cs`（描述/File 路径/三档选项标签/Esc 提示折行；选项与 Esc 续行保持 col5/col1 缩进，Esc 只把超出首行的部分计入高度避免双算）、`AskQuestionDialogItem.cs`（Header/题干/选项标签/底部提示折行，多选前缀仅首行、续行对齐 col5）、`ModelPickerDialog.cs`（副标题/模型描述按 `width − 2*pad − 1/5` 折行与测高）、`dialogs/SessionPickerDialog.cs`（会话标题/元数据续行分别对齐 col left+2 / left+4，`ListRows(width)` 同步）、`dialogs/GlobalSearchDialog.cs`（结果行文本续行对齐文本列，`VisibleResultRows(width)` 同步）、`MessageRenderer.Ui.cs`（`WrapLongTextEnabled` 门面）。
- **帮助面板**：`HelpPanel.cs`（`WrapLongLines`、`HeightFor(width)`、Render 与测高同源；修正正文首行覆盖标题的偏移缺陷；`ctrl+c` 文案校正为「打断或退出」并收紧到单行避免孤字 `）`）、`ReplView.cs`（`HelpHeightOf(width)` 链替换静态 `HelpPanel.Height`，ChromeHeight/RenderChrome/TailHeightOf 按主列宽度同步）。
- **参数与参考文档**：`native_tui/resources/tui_params.yml` 末尾追加 3 个开关；`docs/reference/params.md` 经 `Sync-OrgReferenceDocs.py` 再生。

### 3.2 测试

- **新增 3 个测试文件，共 41 个用例**：
  - `repl/UserWrapLines423Tests.cs`：40/60/80 列长 ASCII 测高随宽、右缘切分（40 列首行 37 列 = 前缀 2 + 右留白 1）、显式换行/CRLF 拆行、CJK 按显示宽度换行、超长无空格 token 硬切不丢字、`MeasureHeight == 实际正文行数`、开关 0 回退（高度 2 + 换行折叠空格）、hover 底色铺满、空文本、ultrathink 彩虹高亮。
  - `repl/DialogWrapLongText423Tests.cs`：权限/AskQuestion/ModelPicker/SessionPicker/GlobalSearch 五类各 40/60 列折行后尾部片段可见、`MeasureHeight == 实际占用行数`、末列无宽字符腰斩、CJK 宽字符折行宽度合法、开关 0 回退旧骨架高度与旧裁剪。
  - `repl/HelpPanelWrap423Tests.cs`：40/60/80 列 `HeightFor == 实际渲染正文行数`、长键位行全文可见且不越界、标题/边框/内缩保留、开关 0 回退静态 12 行与旧裁剪、`ReplView.TailHeightOf` 与 `HeightFor(解析后主列宽)` 同步。
- **既有测试同步（意图不变）**：
  - 权限 4 个测试文件的 `MeasureHeight` 数值按默认折行后的 Esc 提示超额 +1 更新（PermissionDialog / Form / Reason / Explanation）；
  - `HelpPanel` 集成测试改用解析后的主列宽度调用 `HeightFor`（80 列主列宽 76 → 12 行不变，`TailHeightOf`/`front.Rows` 与布局同源）；
  - `UserMessageNewlineRenderTests` 更新为 TASK423 默认折行语义（`a\nb` / `a\r\nb` 拆成独立正文行、续行对齐 col2）；旧单行折叠分支由 `UserWrapLines423Tests` 的开关 0 用例守护。

## 4. 验证

- `dotnet build native_tui\tests\NativeTui.Tests\NativeTui.Tests.csproj -c Debug --no-restore -v:q` → 0 警告 0 错误。
- `NativeTui.Tests` 全量 → **3965/3965 通过**（原 main 基线 3924 + 新增 41）。
- `NativeTui.Markdown.Tests` → **50/50**；`NativeTui.Host.Tests` → **211/211**；`Composition.Tests`（`StatuslineCommandTest` 过滤）→ **27/27**；`test/unit/host.tests/Host.Tests.csproj` → **1663/1663**。
- `dotnet build modules\apps\cli\JoinCode.csproj -c Debug`（无 `--no-restore`）→ 0 警告 0 错误，刷新真机用 `jcc.exe`。
- `python .xxx\gates_parallel.py` → **54/54 通过 / 红 0 / 超时 0**（含行尾/编码、NullForgiving、StyleGate、ConstClassification、DocMetadata、TaskNumbering、TuiParam 校验等）。
- `Sync-OrgReferenceDocs.py` 已再生 `docs/reference/params.md`；`docs/README.md` task 计数 278 → 279；`Verify-DocMetadata.py --check-index` / `Verify-TaskNumbering.py` 通过。

## 5. 真机验收（Windows Terminal 窄窗 + 抽帧）

环境：Windows Terminal Preview（Campbell 深色），60 列物理窄窗（WT 默认实例复用下 `--size` 不生效，scratch 通过 `SetWindowPos` 按像素比例强制收窄：60×42 主场景窗口 543×725、60×30 权限/快捷键窗口 543×516），mock 端点 `mock_418_demo.py 34567 rich`，脚本 `.xxx/wt_rec423.py`。

| 场景 | 动图 / 录像 | 观察（抽帧逐张核对） |
|---|---|---|
| 窄屏主流程 60×42 | `.xxx/shots/task423-narrow.gif`（MP4 `task423-narrow.mp4`，34s / GIF 8fps） | ① 长用户消息发送后保留完整文本折成两行（首行 `❯ Please share...desk,`，续行对齐正文列 `keeping each tip clear and easy to read.`），无右缘裁字；② rich 回合正常收尾，输入框/页脚/费用行不被压叠；③ `/model` 全标题+5 条模型描述（含尾部「完整显示」字样）逐条折行且不越右界；④ `?` 帮助面板标题/鼠标行（3 行）/ctrl+o/shift+tab/ctrl+c 行完整显示，输入框与页脚保持完整；⑤ `/` 补全列表正常；⑥ 窄屏下 Shift+Tab 从 bypass 切到 unattended（footer 文案与输入框右上角标签同步）。 |
| 窄屏权限对话框 60×30 | `.xxx/shots/task423-permission.gif`（MP4 `task423-permission.mp4`，16s） | 询问模式下 `read` 工具触发阻塞式权限确认：标题/三档选项未被压叠；Esc 提示行折成两行且续行统一 1 列缩进（「数字键 / 快速选择 · ↑↓ 选择 · Enter 确认」）；输入框、footer 仍完整。 |
| 快捷键真机清单 60×30 → 800px 宽 | `.xxx/shots/task423-shortcuts.gif`（MP4 `task423-shortcuts.mp4`，19s）+ 抽帧 `.xxx/shots/t423-*.png` | 按 ADR 0080 清单逐项验证：`/` 打开斜杠补全、Esc 关闭并退格清理；`?` 打开帮助、Esc 关闭；Enter 发送消息并正常完成 rich 回合；Shift+Tab 切到 unattended；Resize（543→800px）后主列与内容回流重排、页脚/输入框不越界；Ctrl+C 首次显示「再按一次 ctrl+c 退出」、Ctrl+D 首次显示「再按一次 ctrl+d 退出」（800ms 确认窗内截帧）。 |

- 抽帧证据：`.xxx/shots/frames423/n-10.png`（用户长消息两行折行）、`n-18.png`（模型选择器长描述折行）、`n-22.png`（帮助面板折行）、`n-28.png`（Shift+Tab → unattended）、`p-final.png`（权限对话框 Esc 提示两行折行）；快捷键 `t423-slash.png` / `t423-help.png` / `t423-enter.png` / `t423-shifttab.png` / `t423-resize.png` / `t423-ctrlc.png` / `t423-ctrld.png`。
- 真机与测试联调中的微调修复：
  1. `HelpPanel.Render` 正文起始行原与标题同行（会覆盖「快捷键与交互」标题），修正为 `frame.Y + 2`；
  2. 用户折行宽度原按 `width − 2`，绘制区右界为 `frame.Right − 1`，修正为 `width − 3` 防止每行尾字被裁；
  3. 模型选择器副标题/描述可用宽度未扣左右两侧 `DialogPaddingX`，修正为 `width − 2*pad − 1/5`；
  4. 权限 Esc 提示与 AskQuestion 底部提示折行后丢失 1 列前导缩进、续行未对齐，改为每行统一补 1 列缩进；
  5. 权限高度公式重复计入首行 Esc，改为只加超额行数 `max(0, lines − 1)`，回退开关 0 与原骨架高度逐项一致；
  6. 帮助面板 ctrl+c 文案按真机行为校正，并缩短避免窄屏折出孤字 `）`。

## 6. 风险与回退

- 三个开关默认 1；缺省或 `=0` 时分别回退到旧单行裁剪/旧高度公式（`UserWrapLines423Tests`、`DialogWrapLongText423Tests`、`HelpPanelWrap423Tests` 的开关 0 用例守护），环境变量 `JCC_TUI_PARAM_MESSAGE_USERWRAPLINES=0`、`JCC_TUI_PARAM_DIALOG_WRAPLONGTEXT=0`、`JCC_TUI_PARAM_HELPPANEL_WRAPLONGLINES=0` 可单独回退。
- 续行样式保留首行焦点/命中/多选前缀（GlobalSearch 命中 Bold、SessionPicker 命中 Bold、AskQuestion 多选 `[x]/[ ] ` 仅首行）；长文本折行不改变复制面（`CopyTextExtractor`/`MessageCursor` 仍取原文）。
- SessionPicker 可见窗口仍按旧 2 行/项推导，极窄屏超长折行项可能填不满窗口，但不会压叠/越右界。
- 测试进程内环境变量为进程级全局；新用例沿用 418/422 scope 还原模式，全量当前稳定 3965 全绿。

## 7. 未覆盖 / 后续方向

- 键盘可发现性闭环（6 个默认绑定 action 未接线、补全下拉点击、附件导航）与 HelpPanel 其余文案审计未纳入本任务，留待后续专项；
- Markdown 代码围栏外观/折行/折叠、宽表单元格折行、主屏就地查找与消息时间戳元信息仍为审计 backlog，不在本轮混入。
