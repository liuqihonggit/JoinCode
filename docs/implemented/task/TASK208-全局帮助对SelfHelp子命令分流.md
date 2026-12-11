# TASK208 全局 -h 对 SelfHelp 子命令的分流修复

- 状态：已实施（2026-12-11，本地提交，不 push / 不 PR）
- 依据：ADR 0201、TASK194 评分量表；本项 S3+F2+C2 = 7/10。

## 问题

`jcc -h gh`、`jcc -h rg`、`jcc -h tool` 会丢掉 `-h`：
- `-h gh` → 报“缺少 gh 分组”，exit=1；
- `-h rg` → 报“缺少 pattern”，exit=1；
- `-h tool` → 执行默认 tree 而非帮助。
而 `jcc gh --help` 正常。根因：SelfHelp 子命令分流时 `ReorderSubCommandToFront` 只保留 `--json/--format`，未把 `-h` 归一为 `--help`。

## 修复

`ReorderSubCommandToFront` 检测前缀中的 `-h/--help`：
- `tool` → `tool --help`；
- `rg/gh` → 在透传参数中补 `--help`；
- 其它命令路径不变。

## 四列验收

| 基建实现 | 消费点 | 已实现 | 已验收（真机输出） |
|----------|--------|--------|--------------------|
| `-h` 归一 | `jcc -h gh` / `-h rg` / `-h tool` | ✅ | 三者均输出各自 usage，exit=0 |
| 回归测试 | `CliEntryRoutingTests` | ✅ | 27/27 通过（含 3 条新用例） |

## 限制

- 只影响全局帮助分流；子命令自身 `--help` 路径未改。
