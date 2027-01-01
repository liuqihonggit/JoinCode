# TASK409 — TUI 启动字标与首屏布局优化

- 状态：已完成
- 日期：2027-01-01
- 对应条例：ADR 0241 第十三条 / 第二十五条（带开关的行为变更须关→开二值真机验收）；TASK372（TUI 功能覆盖盘点与缺口补齐，本任务延续其首屏与目视验收）

## 1. 问题边界

TASK372 收口后，真机首屏暴露两类显示问题：

1. 启动 banner 的 clawd 图形（`▐▛███▜▌` 等象限块）在 conhost 默认字体下拼不严，渲染成几个错位的色块而非标志（见 `banner-before.png`）。
2. banner 是消息列表首项、自身无外边距，字标紧贴上方启动摘要行、工作目录行紧贴下方输入框横线。

本任务只动启动 banner 的字形/配色/留白与启动摘要的展示档位，不改引擎、协议与配置中心的数据来源。

## 2. 对标结论

| 产品 | 字标形态 | 配色 | 首屏信息 | 降级 |
|---|---|---|---|---|
| Gemini CLI | `█░` 大字 8 行，另有 4 行紧凑版 | 按全局字符序号斜向渐变（主题可配） | 版本号在 logo 下方右对齐 | 按列数三档 long/short/tiny |
| OpenCode | 半块字标 4 行，左半灰右半亮 | 阴影底 + 双色 | 无 | 高<12 不画；宽<22 退 `go` 小字标 |
| Kimi Code | 半块字标 2×7 | 单色 | 右列欢迎语 + 逐行状态 | — |
| Crush | 半块字形 3 行，两侧斜线场 | 每行横向渐变 | meta 行在 logo 上方 | 窄版退单行文本 |
| OpenAI Codex | 常规会话无 logo；首启 Braille 动画 | 灰阶 | composer 下一行「模型 · 目录」 | 宽<64 或高<41 整段不画 |
| Qwen Code | 框线字 6 行 | Ink 渐变 | logo 左 + 信息右 | 宽不足时只留 logo |

规律：主流是**半块字标 + 行渐变**，行数 2–4；全部有「窄即退化/不画」规则；Braille 在 Consolas 缺字不可用。

## 3. 决策

| 项 | 选择 | 依据 |
|---|---|---|
| 字标字形 | 半块像素字「JCC」，3 行 17 列，只用 `█ ▀ ▄` 与空格 | 四种字形在 Cascadia/Consolas 下均为 1 列宽且无缝；不用象限块（基线碎块根因）与 Braille（Consolas 缺字） |
| 字标生成 | 像素位图经 `EncodeHalfBlocks` 推导，不手敲字符串 | 手算半块编码两次出错（见 §6），位图行宽允许参差并右侧补空 |
| 配色 | 主题新增 `LogoGradient` 色标，行间线性插值；Dark/Light 各自配色 | 对齐「主题只给色标」的惯例，改主题即换字标配色 |
| 样式开关 | `JCC_TUI_BANNER=wordmark\|classic\|off`，默认 wordmark | classic 保留旧 clawd 回退——截图比对工具仍以旧 9×3 区域为校准对象 |
| 渐变开关 | `JCC_NO_LOGO_GRADIENT`，默认开 | 关后全行单色 `ClawdBody` |
| 窄屏 | 放不下「logo + 间距 + 最小信息列 28」时 logo 让位，信息列顶格 | banner 高度恒定，信息列无法折到 logo 下方；版本/模型/目录比图形更有用 |
| 上留白 | 默认 1 行，`JCC_NO_BANNER_MARGIN` 可关；高度不足时留白让位保内容 | 纯视觉间距，不改信息 |
| 启动摘要 | 新增 `JCC_TUI_COMPACT_STARTUP` 紧凑档，**默认关闭** | 四行摘要是配置中心（DSG070 第十节）有意的导航；默认值变更属产品决策，交由用户选择 |

## 4. 落地清单（四列验收）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `Theme.LogoGradient`（Dark/Light 三色标） | `BannerItem.LogoRowColors` | ✅ | ✅ `LogoRowColors_InterpolatesAcrossRows_AndSingleColorWhenDisabled`、`…NoGradientStops_FallsBackToSingleColor` |
| `BannerItem.EncodeHalfBlocks` + 字标位图 | `BannerItem.RenderLogo` | ✅ | ✅ `EncodeHalfBlocks_ProducesExpectedGlyphs`、`…RaggedRows_ArePaddedNotCrash`、`Wordmark_IsThreeRows_OnlyBlockGlyphs_NoQuadrantBlocks` |
| `TuiDisplayFlags.BannerStyle`（三档） | `BannerItem.Render` | ✅ | ✅ 真机三档截图（§5） |
| `TuiDisplayFlags.LogoGradientEnabled` | `LogoRowColors` | ✅ | ✅ 真机渐变关→开二值截图（§5） |
| 窄屏 logo 让位 | `BannerItem.Render` | ✅ | ✅ `Render_LogoThreshold_IsLogoPlusGapPlusMinInfo`（46/47 列边界）、`Render_TooNarrowForLogoWithInfo_KeepsInfoOnly_NoOverlap` |
| `TuiDisplayFlags.BannerMarginEnabled` + `MeasureHeight = 留白 + 3` | `BannerItem.Render` | ✅ | ✅ `Render_TopMargin_DefaultAddsBlankRow_YieldsWhenHeightIsTight`；真机关→开二值截图（§5） |
| `TuiDisplayFlags.StartupSummaryCompact` | `NativeTui.Host.BuildStartupLines` | ✅ | ✅ 真机关→开二值截图（§5）；`ConfigSurfaceCatalog.BuildStartupSummary` 契约与其测试未动 |
| 参考快照重新审核 | `ReferenceSceneTests`（采集时关留白） | ✅ | ✅ 仅 banner 3 行变化，三行各取渐变一色 |
| classic 回退路径 | `BannerItem` classic 档 | ✅ | ✅ `Render_ClassicStyle_KeepsClawdArtAndInfoOffset` + 真机截图 |
| 截图比对工具说明 | `native_tui/tool/screenshot/compare/README.md` | ✅ | ✅ 注明比对旧 clawd 需以 classic 档采集 |
| 验收用 mock LLM 补流式 usage 收尾块 | `tui_acceptance/mock_llm.py` | ✅ | ✅ 真机回合后页脚出现 `费用 $0.1000` |

## 5. 真机验收记录

环境：`tui_driver.py launch` 独立控制台窗口（120×36）启动真实 `jcc.exe`，工作目录在仓库外；已登录态用 `JCC_ENDPOINT` 直连 mock LLM（`OPENAI_API_KEY` 非空即登录）。截图在 `.xxx/shots/`。

| 对比 | 关闭侧 | 开启侧 |
|---|---|---|
| 字标 vs 旧图 | `banner-before.png`：象限块碎成错位色块，第三行小脚几乎不可见 | `wordmark-after-wordmark.png`：三行「JCC」轮廓完整 |
| 渐变 | `nograd-gradient-off.png`（`JCC_NO_LOGO_GRADIENT=1`）：整块单色橙红 | `wordmark-after-wordmark.png`：青 → 蓝 → 蓝紫 |
| 样式三档 | `classic-classic.png`（旧 clawd）；`off-banner-off.png`（无 logo，信息列顶格） | `wordmark-after-wordmark.png` |
| 上留白 | `mar-off-…png`（`JCC_NO_BANNER_MARGIN=1`）：字标顶格，紧贴摘要行 | `mar-on-on.png`：第 2 行留白，字标下移一行 |
| 启动摘要 | `sum-off-off.png`（默认）：四行摘要完整，与改造前逐行一致 | `sum-on-on.png`（`JCC_TUI_COMPACT_STARTUP=1`）：折成两行，首屏省 2 行 |

屏幕缓冲原样输出（留白开，默认档）：

```
 0| 配置: …/state/settings.yml · auth.yml — /config list 看生效值，/config check 自检
 …
 4|                                            ← 留白行
 5| ▀▀▀▀█ █▀▀▀█ █▀▀▀█  jcc v1.0.0
 6|     █ █     █      openai/gpt-4o · API 按量计费
 7| ▀▄▄ ▀ █▄▄ ▀ █▄▄ ▀  C:\Users\…\jcc-tui-accept
```

留白开关关（同一位置）：

```
 4| ▀▀▀▀█ █▀▀▀█ █▀▀▀█  jcc v1.0.0
```

真实回合（`rich` 场景，走完 `Read` → `round_gate` ×2 闸门状态机）：

- `final-main-top.png`：字标 + 留白 + 完整回合；回复内「项目文档 链接」带下划线（主视图可点击）。
- 鼠标命中（留白后内容整体下移 1 行）：点击第 10 行「第 1 轮注入 · 点击展开」→ 进入转录第二屏并展开注入的提示词全文（`rich-click-expanded.png`，暖紫底色）。屏幕缓冲前后对比原样：

```
点击前  10| ⎿ 第 1 轮注入 · 提示词 21273 字符 · 工具 9 个 · 点击展开
点击后   4|   您可以使用用户消息或本地文件中提供的URL。
         6| # 网络安全
         8| # 系统
```

- `cost-footer.png`：页脚右侧 `费用 $0.1000`（此前 TASK372 标注「未目视」，原因是 mock 不返回 usage）。

## 6. 验证记录

- `NativeTui.Tests` 全量 → `已通过! - 失败: 0，通过: 3520`（新增 `BannerWordmarkTests` 10 条、`BannerItemTests` 留白 1 条；改造前基线 3510）。
- 门禁：`Verify-FeatureFlagCatalog.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py`、`Verify-EnvCatalog.py`（`环境变量词典通过：244 项`）全部通过。
- 被测试拦下的实现缺陷：字标位图末行少一个尾随空格 → `EncodeHalfBlocks` 按首行宽度取列数 → `IndexOutOfRange`，静态构造抛异常（运行时会让 TUI 启动失败）。改为按最宽行补齐并加 `RaggedRows` 用例。
- 被严格对照拦下的回归：`SwarmGroupItemTests` 写死 `bannerOffset = 3`，加留白后单跑也失败。`git stash -u` 对照确认已提交版本通过、工作区版本失败，定位到本次改动。生产代码无任何写死 banner 行高处（脚本全量扫描），仅此测试改为用 `BannerItem.MeasureHeight` 推导。
- 未验证路径：`JCC_TUI_BANNER=off` 与窄屏让位只在单测与屏幕缓冲层面验证，未截窄终端图；Light 主题字标未截图；链接点击会拉起系统浏览器，未取证浏览器侧。

## 7. 存量测试问题（非本任务引入）

`NativeTui.Tests` 全量并发运行时存在时序型不稳定用例，单独运行全部通过，多轮全量结果在 0–2 条失败间波动（最好一次 3519/3519 全绿）：`Dispose_QueuedCommand_CompletesWaiter`、`ReadPasswordCommand_BackgroundThreadBridge_ReturnsPlainText`、`ConsumedPrefix_TailCapacityPressure_CompactsWithoutLosingPendingInput`。均不涉及 banner 代码路径，待单独拆分确定性与时序两部分。

<!-- 🤖 Auto Decision: 启动摘要折叠做成默认关闭的开关而不改默认值；原因: 四行摘要是配置中心设计（DSG070 第十节）有意的导航，折不折是产品取舍而非缺陷，改默认值等于替用户做决定；替代方案: 直接默认紧凑（否决，越权）；验证: 真机关→开二值截图，关侧与改造前逐行一致。 -->

<!-- 🤖 Auto Decision: 字标用像素位图经代码推导半块而不是手写字符串；原因: 手算半块编码在本任务中两次出错且位图行宽参差会越界，代码推导可被单测约束；替代方案: 手写字符串常量（否决，易错且难审）；验证: EncodeHalfBlocks 三条用例 + 参考快照重新审核。 -->
