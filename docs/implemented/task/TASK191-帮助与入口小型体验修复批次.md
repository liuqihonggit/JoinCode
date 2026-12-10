# TASK191 帮助与入口小型体验修复批次

- 状态：已实施（2026-12-11）
- 起点：PR #947、#948 合并后的 main（`a4be7d51c` 之后）
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（可用性 → 结构 → 易用性），本条各修复均以真实 exe 输出为准。

## 问题与修复

| # | 真实用户输入/预期 | 实际 | 等级 | 修复 |
|---|-------------------|------|------|------|
| 1 | `jcc tool base` 应说明该动作是什么 | 实际列出 10 个基础工具，但用法文字写死“列出 4 个基础工具” | P2 结构不一致 | 用法改为不写死数量，以 `base.yaml` 为来源 |
| 2 | `jcc -h options` 应与其他中文帮助一致 | 表头 `Usage: jcc [options]`、占位符 `<value>` 为英文 | P3 观感 | 生成器统一为 `用法: jcc [选项]` / `<值>` |
| 3 | `jcc -h env` 应能查到环境变量 | 只打印分类数量，页脚误导为 `jcc -h <分类>`（那是子命令分类）；无任何展开入口 | P2 断头路 | 支持 `jcc -h env <分类>`，页脚明确指向 `jcc -h env <分类>` |

## 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| tool 用法动态化 | `jcc tool help` | ✅ | `jcc tool base  列出基础工具（来源 base.yaml，数量随配置变化）` |
| 参数帮助中文化 | `jcc -h options` | ✅ | 表头 `用法: jcc [选项]`；示例行 `-r, --resume <值>` |
| 环境变量分类展开 | `jcc -h env` / `jcc -h env <分类>` | ✅ | 概览页脚 `用 jcc -h env <分类> 查看该分类的环境变量`；`jcc -h env 供应商配置` 列出 `JCC_VENDOR/JCC_MODEL_ID/JCC_ENDPOINT`；未知分类回退可用分类 |

## 构建与回归

- `dotnet build modules/apps/cli/JoinCode.csproj -c Debug --no-incremental --no-restore -v:q`：0 警告、0 错误（生成器变更按纪律全量重建）。
- `jcc --version`、`jcc mcp_search ... --format text`、`jcc -h sub` / `jcc -h GitHub` 零回归。
- 未验证：交互 TUI 中帮助页面（本批只改 CLI 帮助输出）；`jcc -h env` 各分类文案后续随枚举新增自动更新。

## 记录更正

TASK190 第 9 行“PR 编辑后读到旧值”撤回为**非缺陷**：本地 LSM 缓存是预期行为，`gh pr edit` 首次即成功，验证应使用 `--no-cache`。
