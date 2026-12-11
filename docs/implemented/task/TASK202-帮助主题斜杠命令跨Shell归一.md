# TASK202 帮助主题的斜杠命令跨 Shell 归一

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S2+F2+C2 = 6/10。

## 问题

Git Bash/MSYS 会把 `jcc -h /compact` 的 `/compact` 展开成 `C:/.../PortableGit/compact`；`TryShowSlashCommandHelp` 只做 `TrimStart('/')`，于是报“未知主题”而不是 `/compact` 的帮助。

## 修复

帮助主题的斜杠命令名改用 `CliArgNormalizer.NormalizeNodeName`，与 `tool` / `slash_schema` 共用同一份路径展开还原。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 主题名归一 | `jcc -h /<command>` | ✅ | `jcc -h /compact`（MSYS 展开后）→ `/compact 是斜杠命令…`；`jcc -h /doctor` 同样命中 |
| 子命令帮助回归 | `jcc -h schema` | ✅ | 仍显示 schema 用法与示例 |

## 限制

- 只影响帮助主题解析；`-h` 的其它主题行为未改。
