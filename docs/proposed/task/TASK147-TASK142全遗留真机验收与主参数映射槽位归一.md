# TASK147 — TASK142 全遗留真机验收（QuickOpen/GlobalSearch / 消息操作条 / unread divider / 429-500 错误卡）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 目的：收口 TASK142 遗留清单剩余四项，全部以真实 ConPTY 会话验收（非 mock 断言）；
> 验收中发现「消息操作条 p 段永不出现」缺陷，按 TDD（红→绿）修复。

## 一、验收链路

| 环节 | 工具 | 说明 |
|------|------|------|
| 确定性内容源 | `DeepSeek.MockServer` 脚本回合 | 回合 1 = `read README.md`（工具执行真实）+ 长文本；回合 2 = 长文本（用于后台查询场景）；500 会话全部 `http_status_code: 500` |
| 真机驱动 | ConPTY（`winpty.PtyProcess`） | 键位直喂绕过 Windows Terminal 快捷键抢占：kitty CSI u（`\x1b[112;6u` / `\x1b[102;6u`）、`\x02` ctrl+B、`\x1b[1;2A` Shift+↑、SGR 滚轮 |
| 屏幕取证 | `pyte` 重放 | 文本 + 属性；宽字符行尾空单元渲染缺陷由脚本兜底自行拼接 |
| 脚本 | `.xxx/task147_capture.py` | 产物 `.xxx/task147-tui/` |

## 二、验收结果（全部 PASS）

| 遗留项 | 结论 | 证据 |
|--------|------|------|
| QuickOpen（ctrl+shift+p） | ✅ | `quickopen.txt`：标题「快速打开」+ 输入 `agents` 过滤命中 `AGENTS.md`；Esc 关闭 |
| GlobalSearch（ctrl+shift+f） | ✅ | `globalsearch.txt`：标题「全局搜索」+ 查询「鼠标交互面真机验收」命中 `docs\proposed\task\TASK146-…` 结果行；Esc 关闭 |
| 消息操作条（Shift+↑） | ✅ | `actions_enter.txt`：`c 复制 · ↑↓ 导航 · esc 返回`；`actions_p.txt`：↓ 选中工具调用后 `p 复制 path`；`c` 复制主参数剪贴板读回 `D:/project/w3/README.md`（`actions_clipboard.txt`）；Esc 卸载 |
| unread divider | ✅ | `unread_divider.txt`：`──────── 1 条新消息 ────────`（后台查询完成通知 `后台查询 q-… 已结束 — ctrl+b 切回查看（508 条事件待显示）` 到达时挂载）；`unread_cleared.txt`：滚回底部后清除 |
| 429/500 错误卡 | ✅ | `error500.txt`：连续 500 回合耗尽重试后 `● 查询执行失败: [LLM.StreamingChatCompletion] HTTP 500: {…}`（配 `JCC_DISABLE_RETRY=1` 跳过 QueryEngine 层叠加重试；HTTP 层重试由脚本回合逐个消耗） |

## 三、验收中发现的缺陷（已修复）

### 缺陷：消息操作条 p 段（复制主参数）在真实链路永不出现

- **现象（真机）**：选中工具调用项后操作条只有 `c 复制 · ↑↓ 导航 · esc 返回`，无 `p 复制 path`；
  一键复制的 `p` 功能等于失效。
- **根因**：`PrimaryInputMap` 的 12 工具表用基线运行时名（`Read`/`NotebookEdit`/`WebFetch`…）作
  `StringComparer.Ordinal` 键；engine bridge 下发的是槽位 id（`read`/`notebook_edit`/`web_fetch` 等
  snake_case 小写）。两者永不相等 → `Supports/LabelOf/ExtractPrimaryInput` 全部 miss；
  单元测试只用大写名，掩盖了真实链路。
- **修复**：查表前统一 `Normalize`（小写 + 去下划线/连字符），Map 以归一键建 FrozenDictionary —
  `read` 与 `Read`、`notebook_edit` 与 `NotebookEdit` 同表命中；未知工具（`todo_write`）仍不命中。
- **红测试**：`SlotIds_ResolveLikeDisplayNames`（12 槽位 id 全量标签 + read 提取）、
  `Of_MappedToolCall_HasPrimaryLabel` 增补小写 `read` 断言。
- **绿验证**：定向 22/22；真机复验 `actions_p.txt` 出现 `p 复制 path`，剪贴板读回 file_path。

## 四、unread divider 可达性分析（重要结论）

真机取证确认 TASK109 P19 的两条退出浏览约束使分隔线的**常规路径不可达**：

1. **任意按键即退出浏览态**（`HandleKeyPress` 顶部 `ExitInlineBrowse`）— 输入/提交必然按键；
2. **回合忙即退出浏览态**（渲染帧 `_inlineBrowse && _driver.IsBusy`）— 流式输出期间无法停留浏览。

因此「浏览中到达的新消息」只能来自**无需按键的异步条目**。真实可达路径：
`ctrl+B` 把前台查询转入后台（EndTurn → 闲态）→ 滚轮上滚进入浏览 → 该后台查询完成时
`BufferIfBackgroundQuery` 追加 `SystemNoticeItem`（异步、无按键）→ divider 挂载。
本验收即走此路径（`unread_divider.txt`），滚回底部（ScrollTop ≥ MaxScroll）退出浏览并清除分隔线。

补充：内容不足一屏（`maxScroll == 0`）时，第二次滚轮上滚即触发
`ScrollTop >= MaxScroll` 退出浏览 — 验收脚本因此用单次滚轮进入并以长回复撑高内容。

## 五、回归

| 套件 | 结果 |
|------|------|
| `NativeTui.Tests` | 3381/3381 通过 |
| `NativeTui.Host.Tests` | 184/184 通过 |
| `Host.Tests` | 1481/1481 通过 |
| `jcc` Debug 构建 | 0 警告 0 错误 |

## 六、四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---------|--------|--------|--------|
| `PrimaryInputMap.Normalize` 槽位 id 归一（支持 12 工具槽位/运行时名同表） | `MessageActionsState.Of`（操作条 p 段）+ `MessageCursor.ExtractPrimaryInput`（p 复制） | ✅ | ✅ 真机：`actions_p.txt` 出现 `p 复制 path`；剪贴板读回 `README.md` |
| QuickOpen（既有，`BeginQuickOpen` + AtFileSuggester） | `IsQuickOpenTrigger` ctrl+shift+p | ✅ | ✅ `quickopen.txt` |
| GlobalSearch（既有，ripgrep 后端） | `IsGlobalSearchTrigger` ctrl+shift+f | ✅ | ✅ `globalsearch.txt` |
| 消息操作条（既有 `MessageActionsFooter`） | `HandleCursorNavKey` Shift+↑ / ↓ / c / Esc | ✅ | ✅ `actions_enter.txt` / `actions_p.txt` / `actions_clipboard.txt` |
| unread divider（既有 `UnreadDividerItem`） | `SyncUnreadBoundary/Divider` + 后台查询完成通知 | ✅ | ✅ `unread_divider.txt` / `unread_cleared.txt` |
| 429/500 错误卡（既有错误渲染） | 连续 500 回合 — HTTP 续重试耗尽 | ✅ | ✅ `error500.txt` |

<!-- 🤖 Auto Decision: 2026-11-28 -->
<!-- 决策: PrimaryInputMap 以「归一键（小写+去 _/-）」建表，而非给 Map 加双份槽位键或改消费方 -->
<!-- 原因: 槽位 id 与运行时名是同一工具的两种方言；归一是唯一数据源的单点修复，消费方零改动 -->
<!-- 替代方案: 在 MessageActionsState.Of / MessageCursor 两处分别 CanonicalName 映射（双源漂移，且 CanonicalName 只覆盖 6 工具） -->
<!-- 验证: 12 槽位红→绿测试 + 真机 p 段与剪贴板取证 ✅ -->

<!-- 🤖 Auto Decision: 2026-11-28 -->
<!-- 决策: unread divider 验收走 ctrl+B 后台查询完成通知路径，不改 TASK109 P19 浏览退出语义 -->
<!-- 原因: P19 的「按键/忙即退出浏览」是防流式增长顶走浏览窗口的设计约束；为 divider 放宽会引入浏览窗口错位 -->
<!-- 替代方案: 保留浏览态跨回合（违反 P19 设计），或不验收仅记「不可达」（丢失真实链路证据） -->
<!-- 验证: 真机 ── 1 条新消息 ── 挂载/回底清除取证 ✅ -->