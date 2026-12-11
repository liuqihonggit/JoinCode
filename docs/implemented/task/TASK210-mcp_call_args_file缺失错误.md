# TASK210 mcp_call args-file 缺失的可行动错误

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S2+F2+C2 = 6/10。

## 问题

`jcc mcp_call read --args-file <不存在>` 抛英文“致命错误 + Could not find file”，既不可行动又破坏 JSON 输出契约。

## 修复

进入参数解析前检查文件存在性：
- 缺失时返回 `参数文件不存在: <path>。正确写法: jcc mcp_call <工具> --args-file <存在的 JSON 文件>`；
- JSON/文本模式共用同一错误消息，exit=1；
- 文件存在时行为不变。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 缺失文件错误 | `mcp_call --args-file <missing>` | ✅ | JSON `ok:false` 含中文原因与正确写法，exit=1；文本模式同消息 |
| 有效文件 | `mcp_call --args-file <valid>` | ✅ | 正常读取 README，exit=0 |

## 限制

- 仅前置文件存在性检查；JSON 内容非法仍走既有解析/修复路径。
