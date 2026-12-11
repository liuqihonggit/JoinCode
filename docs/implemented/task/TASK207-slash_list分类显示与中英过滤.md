# TASK207 slash_list 分类显示与中英过滤

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S2+F2+C2 = 6/10。

## 问题

`/help` 的分类是中文（会话/模型/代码…），但 `slash_list --format text` 的分类头是英文（Session/Model/Code…）；`--category` 也只认英文键，与展示不一致。

## 修复

- 文本分类头通过 `ChatCommandCategory.ToValue()` 显示中文；
- `--category` 同时接受英文键（`Code`）与中文显示名（`代码`）；
- JSON 的 `category` 字段保持英文机器值不变；
- 未知分类错误列出中文可用分类。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| 分类显示中文化 | `slash_list --format text` | ✅ | `代码 (10 个):` |
| 中英过滤 | `--category 代码` / `--category Code` | ✅ | 两种写法均列出同一 10 个命令，exit=0 |
| JSON 稳定 | `slash_list --category 代码` | ✅ | `category:"Code"` 保持英文机器值 |
| 未知分类 | `--category nope` | ✅ | 错误列出 `代码, 任务, 会话, …`，exit=1 |

## 限制

- 只本地化文本展示；JSON 契约保持英文键，避免破坏脚本。
