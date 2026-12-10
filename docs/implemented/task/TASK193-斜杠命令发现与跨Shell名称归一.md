# TASK193 斜杠命令发现与跨 Shell 名称归一

- 状态：已实施（2026-12-11，本地提交，未推送）
- 起点：`2d7af7c39`（PR #957 合并后主干）
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)

## 问题

| # | 真实输入/预期 | 实际 | 等级 | 根因 |
|---|---------------|------|------|------|
| 1 | `jcc slash_call compac` 应提示最接近命令 | 只报“未找到斜杠命令” | P2 可用性 | 查找失败分支没有使用已有的名称建议器 |
| 2 | Git Bash 下 `jcc slash_schema /compact` 应等价 `compact` | 被展开为 `PortableGit/compact`，报 `未找到斜杠命令: /C:/Users/.../PortableGit/compact` | P1 跨 Shell 不可用 | `slash_call`/`slash_schema` 只 `TrimStart('/')`，没有复用 `CliArgNormalizer.NormalizeNodeName`（`jcc tool` 已复用） |

## 修复

- `SlashCallExecutor` 未命中时用 `LlmJsonHelper.SuggestToolNames` 对 `registry.GetAllCommands()` 求最接近建议。
- `SlashCallExecutor` / `SlashSchemaExecutor` 的命令名统一走 `CliArgNormalizer.NormalizeNodeName`，还原 PortableGit 等展开路径的末段。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 未命中建议 | `jcc slash_call <typo>` | ✅ | `slash_call compac` → `未找到斜杠命令: /compac。是否想用: /compact, /commit, /copy? ...`，exit=1；`zzzzzz` 无建议 |
| 名称归一 | `jcc slash_schema` / `slash_call` | ✅ | Git Bash 展开后的 `slash_schema /compact` 与 `slash_schema compact` 均返回同一 schema、exit=0 |

## 构建与回归

- Debug 增量构建 0 警告 0 错误。
- 未验证：`slash_call /compact` 的真实执行（需宿主与压缩流程），本批只验证到 schema 查找；交互 TUI 内命令输入未操作。
