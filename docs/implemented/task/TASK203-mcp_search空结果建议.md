# TASK203 mcp_search 空结果给相近工具

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S2+F2+C2 = 6/10。

## 问题

`jcc mcp_search read_fil --format text` 只输出“匹配 0 个”，不给最接近的 `read`；用户/AI 仍要换词重试。

## 修复

搜索结果为 0 时用现有 `SuggestToolNames` 生成相近工具：
- 文本模式追加一行建议；
- JSON 模式写入 `meta.note`（`total_count` 保持 0）。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 空结果建议 | `mcp_search <typo>` | ✅ | `搜索 'read_fil'：匹配 0 个…` + `是否想用: read?` |
| JSON note | `mcp_search <typo>` | ✅ | `meta.note` 含建议，`total_count:0` |
| 无相近候选 | `mcp_search zzzzzz` | ✅ | 仅报 0，不硬凑建议 |

## 限制

- 搜索结果非 0 时不追加建议，避免干扰正常结果。
