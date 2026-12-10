# TASK192 输出零着色与脚本友好

- 状态：已实施（2026-12-11，本地提交，未推送）
- 起点：PR #954 所在 `w1`（`da91f6e9b`）
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)

## 问题

| # | 预期 | 实际 | 等级 | 根因 |
|---|------|------|------|------|
| 1 | 设置 `NO_COLOR` 后应零着色 | `TerminalHelper.NoColor` 只被赋值、全仓无消费点；`--format text` 仍输出 ANSI | P1 脚本可读性 | 文档承诺了零着色，但写出口没有使用该开关 |
| 2 | 管道/重定向时文本应可被脚本解析 | `jcc mcp_list --format text` 捕获结果含 `\x1b[38;2;...` | P1 输出污染 | 颜色在无 TTY 时仍原样写出；stderr 同理 |

## 修复

`TerminalHelper` 统一写出口（`WriteLine` / `WriteRaw` 各重载 / `WriteError` / `WriteErrorRaw`）在 `NO_COLOR` 或输出重定向时用 `AnsiStripper.Strip` 归一为纯文本；TUI 闸门路径（`TryWriteThroughGate`）保持原样，不影响画布渲染。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 输出零着色归一 | CLI 文本命令 / 错误流 | ✅ | `mcp_list --format text` 管道捕获 `ansi=False`，首行 `agent (15): ...`；`NO_COLOR=1 slash_list --format text` 输出 `Agent (8 个):` 无 ESC；`mcp_search --bad-flag` stderr `ansi=False` |
| TUI 闸门不受影响 | ConsoleSuppressionGate 路径 | ✅（未改） | 闸门分支仍直接写原始文本，TUI 渲染逻辑未改 |

## 未验证 / 限制

- 交互 TTY 下颜色是否仍正常只做了代码路径判断（`NoColor=false && IsOutputRedirected=false` 原样返回），未在真实终端目视。
- 全量 CI 未因本批本地提交触发（按要求不 push）；真实工程以后续 PR CI 为准。
