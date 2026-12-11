# TASK204 slash_list 未知分类的结构化错误

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S3+F2+C2 = 7/10。

## 问题

`slash_list` 默认 JSON 输出，但未知分类只往 stderr 写纯文本，stdout 为空；脚本拿不到 `ok:false`，与 `mcp_list` 的结构化错误不一致。

## 修复

未知分类按输出模式分流：
- JSON：stdout 输出 `CliOutputEnvelope.Fail`（`TOOL_ERROR` + 可用分类 + hint）
- text：stderr 保持原文案
- 两种模式 exit=1

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| JSON 结构化错误 | `slash_list --category <nope>` | ✅ | stdout `{"ok":false,"error":{"code":"TOOL_ERROR",...}}`，exit=1 |
| 文本错误不变 | 同上 `--format text` | ✅ | stderr `未知分类: nope。可用分类: ...`，exit=1 |
| 已知分类 | `slash_list --category Code` | ✅ | 原 JSON 列表，exit=0 |

## 限制

- 仅调整错误通道；成功路径未改。
