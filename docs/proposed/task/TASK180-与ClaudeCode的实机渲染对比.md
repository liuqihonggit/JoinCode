# TASK180 与 Claude Code 的实机渲染对比（Windows Terminal 同屏口径）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 触发：用户指出「我怀疑你缺少和 claude code 的对比」。
> 之前 TASK175–179 的验收都是**只看 jcc**（或用 mock 断言像素），没有把参考实现拉到同一屏幕、
> 同一输入、同一窗口尺寸下并排看。本文补上这一层。

## 1. 结论摘要

| # | 结论 | 证据 |
|---|------|------|
| 1 | **详细模式（ctrl+o）下 jcc 的 diff 着色整块丢失**，补丁退化成灰阶文本；claude 在同样操作下红/绿保持不变 | `jcc-detailed.png` 饱和像素 0 个 vs `jcc-normal.png` 绿 18835 / 红 9456；`ref-detailed.png` 与 `ref-normal.png` 一致（绿 11263 / 红 5799） |
| 2 | **同一段助手正文被渲染两次**：正确位置一次，转录末尾又一次 | `jcc-normal.png` 底部重现 `● 我先读一下 notes.txt…`，而 `jcc-detailed-top.png` 顶部已有同一段 |
| 3 | 展开区**没有整块底色**（与 claude 相同的「缩进 + `⎿` 引导线」做法），用户「展开处要明显不同底色」的诉求仍未达成 | `jcc-detailed.png` 展开区任意采样 = 背景 `12,12,12` |
| 4 | jcc 顶部横幅、底部状态栏的信息密度低于 claude：claude 底栏常驻 `Showing detailed transcript · ctrl+o to toggle · ↑/↓ to scroll · v to open in notepad · ? for shortcuts`，jcc 只有 `? 查看快捷键` | `ref-detailed.png` / `jcc-detailed.png` |
| 5 | 滚动键位不一致：jcc 转录不认 `PgUp`，只认 `↑/↓`；claude 两者都有 | 连续 `PgUp` 后画面逐像素不变，`↑` 立即滚动 |

两个实现都**没有**给展开区加底色 —— 也就是说第 3 条不是「回归」，而是我们承诺过、但尚未交付的美学项。

## 2. 为什么现在才能对比

两个环境障碍，都不是产品问题：

1. `claude` 本机**未登录**：`claude -p "hi"` → `Not logged in · Please run /login`；`.claude/config.json` 只有 `primaryApiKey: "any"`（CC Switch 的占位），无可用凭据。
2. `jcc` 的真实供应商也缺 key：`jcc -p "say ok"` → `供应商: hub · 端点 http://localhost:3457` → `HTTP 401: Provider 'sensenova' API Key 未配置`；`~/.jcc/settings.json` 里 `deepseek-anthropic` 用的 `DEEPSEEK_API_KEY` 实测 401（`api key ****5856 is invalid`）。

但**渲染对比比较的是排版，不是模型能力**。两边接同一个确定性替身、喂逐字相同的响应，反而比真实模型更可复现：
真实模型每次措辞不同，色块/换行的差异就无从归因。

## 3. 方法

| 项 | claude 侧 | jcc 侧 |
|----|-----------|--------|
| 终端 | `wt.exe -w new --size 120,40`（Windows Terminal，ConPTY） | 同左 |
| 夹具 | `D:\tmp\tui-compare\claude\notes.txt`（三行） | `D:\tmp\tui-compare\jcc\notes.txt`（同上） |
| 后端 | `mock_anthropic.py 18310`（Anthropic Messages 协议，SSE） | `mock_llm.py 18320 parity`（OpenAI 兼容，SSE） |
| prompt | `Read notes.txt then change the TODO line` | `please read then edit notes`（不能含 `change`：jcc 会注入 StructuredTaskWorkflow 提示词，改变场景） |
| 覆盖 | Read → Edit（一行改、一行增）→ 正文 → 结束 | 同左，末尾追加 `round_gate`（jcc 的收尾闸门，产品机制） |
| 输入方式 | 启动参数直接带 prompt，无需键入 | `wt_driver.py type` + `keys enter`（SendInput → WT → ConPTY） |

一键复现（两边并行）：

```powershell
# 1) 两个替身
python non_deliverables_tools/scripts/acceptance/mock_anthropic.py 18310
$env:JCC_TUI_WORK="D:\tmp\tui-compare\jccwork"
python non_deliverables_tools/scripts/tui_acceptance/mock_llm.py 18320 parity

# 2) claude（cwd 必须在夹具目录内，claude 把 cwd 当 workspace）
$env:ANTHROPIC_BASE_URL="http://127.0.0.1:18310"; $env:ANTHROPIC_AUTH_TOKEN="mock-key"
$env:ANTHROPIC_MODEL="claude-sonnet-4-5-20250929"; $env:NODE_EXTRA_CA_CERTS=""
wt.exe -w new --size 120,40 --title CMP-CLAUDE node "$env:APPDATA\npm\node_modules\@anthropic-ai\claude-code\cli-wrapper.cjs" `
  --permission-mode acceptEdits "Read notes.txt then change the TODO line"

# 3) jcc
$env:JCC_ENDPOINT="http://127.0.0.1:18320"; $env:JCC_VENDOR="deepseek"; $env:TUI_MOCK_KEY="sk-mock-not-real"
$env:JCC_ALLOW_DIRECT_FALLBACK="1"; $env:JCC_APP_DATA_FOLDER="D:\tmp\tui-compare\jccwork\appdata"
wt.exe -w new --size 120,40 --title CMP-JCC "C:\Users\54076\bin\jcc.d\dev\jcc.exe" --trust

# 4) 取证
python non_deliverables_tools/scripts/acceptance/wt_driver.py list
python non_deliverables_tools/scripts/acceptance/wt_driver.py shot <hwnd> .xxx/tui/parity/x.png
python non_deliverables_tools/scripts/acceptance/wt_driver.py keys <hwnd> ctrl+o up up
```

## 4. 逐项对比

| 观察项 | claude 2.1.332 | jcc | 判定 |
|--------|----------------|-----|------|
| 顶部横幅 | logo 方块 + `Claude Code v2.1.332` + 模型 + cwd + 黄色退役提示 | 像素 logo + `jcc v1.0.0` + 供应商 + cwd，两行密排 | 可接受，密度略高 |
| 用户消息 | `❯` 前缀，单行，无底色 | `❯` 前缀，单行，无底色 | 一致 |
| 助手正文 | `●` 前缀 + 段落间空行 | 同 | 一致 |
| 工具调用 | `● Read(notes.txt)` / `⎿ Read 3 lines` | `● Read(notes.txt)` / `⎿ 1TODO: …`（**行号与内容之间无空格**） | 可读性缺陷（D6） |
| diff 块 | `⎿ Added 2 lines, removed 1 line` + 行号 + **整行深红 `95,0,0` / 深绿 `0,95,0` 底** | 同结构，`@@ -1 +1,5 @@` hunk 头（claude 无），红 `122,41,54` / 绿 `34,92,43` | 结构对齐，饱和度略低 |
| diff 在详细模式 | 颜色保持 | **退化为灰阶** | **缺陷 D1（P1）** |
| 展开区底色 | 无（靠缩进 + `⎿`） | 无 | 未交付用户需求 D3（P2） |
| 折叠提示 | `… +N lines` 无热键，ctrl+o 才显示明细 | `… +8 lines (ctrl+o)`，热键直接写在行内 | jcc 更显式，保留 |
| 底部状态栏 | 常驻：模式 + 全部热键 + 滚动提示 | 仅 `? 查看快捷键`，占一整行 | 信息缺失 D7（P3） |
| 详细模式标识 | 状态栏 `Showing detailed transcript · verbose` | `详细模式 - ctrl+o 切换 · ↑↓ 滚动 · / 搜索 · q 退出` | 一致 |
| 滚动 | `↑/↓`、`PgUp` 均可 | 仅 `↑/↓` | D8（P3） |
| 正文顺序 | 一次 | 顶部一次 + 末尾一次 | **缺陷 D2（P1）** |
| system-reminder | 不显示 | 原样渲染进正文（`<system-reminder>…malware…`） | D5（P2，待产品决策） |
| 注入项 | 无此概念 | `● 第 1 轮注入：提示词 20101 字符 · 工具 9 个` 折叠 1 行 | D4（P2，待拍板） |

## 5. 缺陷明细

**D1 详细模式丢 diff 着色（P1）**
`ctrl+o` 后 diff 的 `+`/`-` 行失去底色，只剩行号前缀 `+1`/`-1`。像素统计：详细模式下全屏饱和色像素为 0。
参考实现同操作下着色不变。猜测是详细模式走了另一套 diff 渲染分支（无 patch 结构、只剩纯文本行）。

**D2 正文重复渲染（P1）**
同一 `MarkdownMessageItem` 既在回合内的正确位置出现，又在转录末尾出现一次。
与 TASK177 修的 `InsertAtTurnStart`（bridge 路径）是同一类问题，但这里走的是 TUI 直连渲染路径。

**D3 展开区无底色（P2）**
用户要求「所有 ctrl+o 展开的地方做成一个背景色不同的块」。当前展开区与正文同底色 `12,12,12`，
仅靠 `⎿` 与缩进区分。参考实现也没有底色块，所以这一条是**超出 claude 的额外要求**，需按用户口径实现。

**D4 注入项折叠 1 行（P2，待拍板）** — 折叠态只保留标题行，展开后才见 20101 字符提示词全文。

**D5 system-reminder 泄漏（P2，待决策）** — 显示层是否剥离属产品语义，未改。

**D6 行内工具结果行号无分隔（P3）** — `1TODO: wire retry budget`，应为 `1 TODO: …`。

**D7 底部状态栏缺位（P3）** — claude 底栏常驻全部热键；jcc 只有 `? 查看快捷键`，且独占一行。

**D8 PgUp 无效（P3）** — 转录只响应 `↑/↓`。

## 6. 证据与脚本

| 资产 | 路径 |
|------|------|
| claude 普通/详细 | `.xxx/tui/parity/ref-normal.png`、`ref-detailed.png` |
| jcc 普通/详细/详细顶部 | `.xxx/tui/parity/jcc-normal.png`、`jcc-detailed.png`、`jcc-detailed-top.png` |
| WT 窗口驱动（枚举/抢焦点/抓帧/按键/滚轮/输入） | `non_deliverables_tools/scripts/acceptance/wt_driver.py` |
| Anthropic 协议替身 | `non_deliverables_tools/scripts/acceptance/mock_anthropic.py` |
| jcc 侧同内容场景 | `non_deliverables_tools/scripts/tui_acceptance/mock_llm.py`（`scenario=parity`） |

## 7. 下一步

按用户要求：**对比完成即停**，等 PR #877 合并后再动代码。
合并后的修复顺序建议 D1 → D2 → D3 →（D4/D5 待拍板）→ D6/D7/D8。

## 8. 复核与撤回（TASK181，2026-12-06）

本文的对比窗口用的是 `C:\Users\54076\bin\jcc.d\dev\jcc.exe`（写时间 **12-04 21:30**），
而详情页分区着色是 **12-05 22:21** 的 #876 才合的 —— 那次对比看到的是**还没有分区着色**的详情页。
用当前构建复跑同一 mock/同一窗口后：

- **D1「详细模式丢 diff 着色」撤回**：`+`/`-` 行仍是整行深绿/深红。
- **D3「展开区无底色」撤回**：工具结果 / 每轮注入各是整行铺底卡片（`46,82,76` / `92,66,100`）。
- **D7「底栏信息缺失」撤回**：claude 主屏底栏同样只有 `? for shortcuts`，详情页脚两边信息量等价。
- **D2 / D6 / D8 成立**，已在 TASK181 修复并锁进单测 + 新真机套件 `Test-TuiStreamingParity.ps1`。

教训：旧二进制上的验收结论整体不可信 —— 已加 `Assert-ExeFresh` 守卫（exe 比源码旧直接抛错）。
详见 `TASK181-对齐ClaudeCode复核与修复.md`。
