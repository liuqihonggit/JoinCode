# TASK393 — 工具单一真相源派生门禁与 CI 接线

- 状态：已完成
- 日期：2026-12-30
- 对应条例：ADR 0267 §2 / §6；JCC-A 条例第十三条、第四十三条

## 1. 问题边界

`tool_exposure.yaml` 自称唯一真相源（schema v4，679 工具 + 2 动态工具 + 15 组声明），但两处缺口会削弱「改一处全部适配」：

1. 注释滞后：仍写「674 个工具（4 一级 + 670 CLI）」「base.yaml，4 个」「与模型同集合（4 + overrides）」，ADR 0267 §2 把宿主内部 `dynamic` 组误记为 `diagnostics`。
2. 派生关系只靠 `ToolExposureContractTests` 与 `Verify-ToolSurface.py` 局部覆盖，`cli_groups.yaml` 的 `host_tool_ids`、各组 `placements` / `state_scopes` 与逐工具声明的精确派生没有静态门禁。
3. TASK391 / TASK392 新增的四条门禁仅本地运行，未进 CI 早期契约闸门，无法防回退。

## 2. 批次与退出判据

| 批 | 内容 | 退出判据 | 状态 |
|---|---|---|---|
| P1 真相源注释对账 | 修正 `tool_exposure.yaml` 与 ADR 0267 的滞后计数与组名 | 注释与 schema v4 实际值一致；文书门禁通过 | 已完成 |
| P2 派生一致性门禁 | 新增 `Verify-ToolSingleSource.py`（30s 上限）：锁 `tools` = 9 基础 ∪ 670 组工具、`channel=mcp` = 9 基础、`host_tool_ids` = `in_process − 基础 − 门控`、13 组 / 15 组声明的 placements 与 state_scopes 精确相等、13 份策略文件齐备 | 门禁通过；`Verify-ToolSurface.py` / `Verify-ToolGroupNodes.py` 无回归 | 已完成 |
| P3 CI 接线 | 将 `Verify-ImmutablePrefix.py`、`Verify-ToolCoreBoundary.py`、`Verify-HostProcessIsolation.py`、`Verify-ToolSingleSource.py` 接入 `ci-architecture.yml` 的 `Verify static contract gates` step | 10 条静态契约闸门全部 30s 上限、共用已装 PyYAML；不改 job 名，分支保护 context 不受影响 | 已完成 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `tool_exposure.yaml` / ADR 0267 注释对账 | 唯一真相源与架构文档 | 是 | 是（679 工具 / 9 基础 / 15 组 / `dynamic` 组名核对） |
| `Verify-ToolSingleSource.py` 30s 门禁 | 本地 / CI | 是 | 是（679 工具 + 2 动态工具 + 13 组 / 15 组声明 / 9 基础工具） |
| 四条工具分层门禁接入 `ci-architecture.yml` | PR 早期契约闸门 | 是 | 是（10 条闸门逐条本地复跑通过，job 名不变） |

## 4. 已执行验证（2026-12-30）

- `Verify-ToolSingleSource.py`：`[OK] 工具单一真相源派生一致：679 工具 + 2 动态工具 + 13 组 / 15 组声明 / 9 基础工具`。
- 十条 CI 静态契约闸门逐条本地复跑通过（含 `Verify-ImmutablePrefix.py`、`Verify-ToolCoreBoundary.py`、`Verify-HostProcessIsolation.py`、`Verify-DocMetadata.py`、`Verify-JccaRegulation.py`）。
- `Verify-ToolSurface.py` 四表一致、`Verify-ToolGroupNodes.py` 三方一致均无回归。

<!-- 🤖 Auto Decision: 新增独立单一真相源门禁而非扩充 Verify-ToolSurface.py / 原因: Verify-ToolSurface 对账四张对外表（base/cli_groups/CliSubCommand/profile），不解析 tool_exposure.yaml 的逐工具 placement 与 15 组声明；独立门禁职责单一且可单独在 CI 定位失败 / 替代方案: 把派生断言塞进 ToolExposureContractTests（需编译 C# 且报错慢） / 验证: Verify-ToolSingleSource.py 10 项集合断言全绿 + ci-architecture.yml 接线 -->
