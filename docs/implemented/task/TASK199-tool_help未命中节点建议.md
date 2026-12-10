# TASK199 tool help 未命中节点建议

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S2+F2+C2 = 6/10。

## 问题

`jcc tool help gti` 只报“未找到节点”，不提示最接近的 `git`；同类名称建议能力已在工具名/斜杠命令上使用。

## 修复

`RunHelpAsync` 未命中节点时，用 `LlmJsonHelper.SuggestToolNames` 对启用节点的 ID 求最接近建议；无相近候选时保持原文案。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 未命中节点建议 | `jcc tool help gti` | ✅ | `未找到节点 'gti'。是否想用: git, mcp, web? ...` exit=1 |
| 无相近候选 | `jcc tool help zzzzzz` | ✅ | 保持原文案，无建议，exit=1 |
