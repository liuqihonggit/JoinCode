# TASK195 自省命令建议与工具表过滤修复

- 状态：已实施（2026-12-11）
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)、TASK194 评分量表。

## 评分（处理前 → 定位后）

| 候选 | S | F | C | 分数 | 结论 |
|------|---|---|---|------|------|
| `mcp_schema` 未命中无相近建议（前缀 `rea` 也无） | 3 | 3 | 2 | **8**（定位前 5） | 先修 |

根因：`ExecuteSchemaAsync` 建宿主时 `toolFilter` 只加载目标工具；目标不存在时注册表为空，建议必然为空。

## 修复

`mcp_schema` 属自省命令，宿主改为 `skipToolFilter: true` 加载全量工具表；`toolFilter`/`requiredTool` 仍保留用于既有工具快速路径。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 全量工具表用于建议 | `jcc mcp_schema <typo>` | ✅ | `mcp_schema rea` → `未找到工具: rea。是否想用: read, read_mcp_resource, ...`，exit=1 |
| 既有工具不受影响 | `jcc mcp_schema read` | ✅ | 返回 `file_path/offset/limit/pages` schema，exit=0 |

## 限制

- 自省命令现在构建全量工具表，启动成本高于过滤模式；本批只验证功能正确，未做启动耗时压测。
- 建议列表仍按既有相似度打分，可能包含 `create_*` 等噪声候选；后续可单独优化排序。
