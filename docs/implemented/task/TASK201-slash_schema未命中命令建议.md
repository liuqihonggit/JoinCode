# TASK201 slash_schema 未命中命令建议

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S2+F2+C2 = 6/10。

## 问题

`jcc slash_schema compac` 只报“未找到斜杠命令: /compac”，而 `slash_call` 已能给最接近建议；同一命令名的两个查询入口不一致。

## 修复

`SlashSchemaExecutor` 未命中时用 `GeneratedSlashCommandCatalog` 的规范命令名做相近建议，与 `slash_call` 共享同一词表。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 未命中建议 | `slash_schema compac` | ✅ | `未找到斜杠命令: /compac。是否想用: /compact? ...` exit=1 |
| 无相近候选 | `slash_schema zzzzzz` | ✅ | 无建议，保留 `用 jcc slash_list 查看所有命令`，exit=1 |
