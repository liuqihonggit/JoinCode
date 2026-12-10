# TASK196 工具名建议排序：压掉子串噪声

- 状态：已实施（2026-12-11，本地提交，不 push）
- 依据：ADR 0201、TASK194 评分量表；本项 S2+F2+C2 = 6/10。

## 问题

`mcp_schema rea` 的建议混入 `create_index`/`cron_create` 等仅因子串命中 `rea` 的弱相关工具，真正的 `read` 与 `read_mcp_resource` 被稀释。

## 修复

`ToolNameResolver.SuggestToolNames` 在排序前按最高分做相对过滤：低于最高分 15 分的“子串噪声”不再进入候选；编辑距离类弱匹配（无前缀/精确命中时）仍保留。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机/测试） |
|----------|--------|--------|----------------------|
| 相对分过滤 | `SuggestToolNames` | ✅ | 新增回归测试：`rea` 保留 `read`，不再出现 `create_index`；既有 agent/typo/limit 测试保持 |
| 自省建议 | `jcc mcp_schema rea` | ✅ | `未找到工具: rea。是否想用: read, read_mcp_resource?`（修复前还混入 create_index/cron_create） |

## 限制

- 15 分阈值为启发式；若未来出现“弱匹配才是目标”的场景，需要重新评估。
