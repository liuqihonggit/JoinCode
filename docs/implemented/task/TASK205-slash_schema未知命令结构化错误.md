# TASK205 slash_schema 未知命令的结构化错误

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S3+F2+C2 = 7/10。

## 问题

`slash_schema` 默认 JSON 输出，但未知命令只往 stderr 写纯文本，stdout 为空；与 `slash_list` / `mcp_list` 的结构化错误不一致。

## 修复

未知命令按输出模式分流：
- JSON：stdout 输出 `CliOutputEnvelope.Fail`（`TOOL_ERROR` + 建议 + hint）
- text：stderr 保留建议与 `slash_list` 指引
- 两种模式 exit=1

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| JSON 结构化错误 | `slash_schema <typo>` | ✅ | `{"ok":false,"error":{"code":"TOOL_ERROR",...}}`，exit=1 |
| 文本建议不变 | 同上 `--format text` | ✅ | `未找到斜杠命令: /compac。是否想用: /compact?`，exit=1 |
| 有效命令 | `slash_schema compact` | ✅ | 原 schema JSON，exit=0 |

## 限制

- 仅调整错误通道；有效命令路径未改。
