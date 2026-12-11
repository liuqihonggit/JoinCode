# TASK206 短名称建议的距离上限

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S2+F2+C2 = 6/10。

## 问题

`jcc tool help gti` 建议 `git, mcp, web`：三字符名称与 `mcp/web` 的编辑距离 3 几乎等于全替换，属噪声。

## 修复

`ComputeNameSimilarity` 对短名称加距离上限：输入或候选长度 ≤3 且距离 ≥3 时不计分；距离 2 的 `gti → git` 仍保留。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机/测试） |
|----------|--------|--------|----------------------|
| 短名称距离上限 | `SuggestToolNames` | ✅ | `tool help gti` 只建议 `git`，不再出现 `mcp/web` |
| 回归测试 | `ToolCallRepairServiceTests` | ✅ | SuggestToolNames 相关 8/8 通过 |

## 限制

- 规则只作用于短名称；长名称仍沿用原有距离 ≤3 策略。
