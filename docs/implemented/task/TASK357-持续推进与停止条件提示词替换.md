# TASK357 持续推进与停止条件提示词替换

- 状态：已完成
- 日期：2026-12-24
- 范围：`resources/prompts`、`modules/cognition/brain_prompts_tests/snapshots`

## 目标

把提示词中「禁止主动询问是否继续 / 禁止中途暂停询问是否继续」的硬性禁令，替换为「持续推进与停止条件」引导：未完成就保持推进，允许状态说明与澄清，先自行排查常见故障，仅缺少用户输入或硬性阻碍时停下，且不免除高危/破坏性操作确认。

## 落地清单

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `proactive.yml` 新增「持续推进与停止条件」并写入用户提供的完整段落 | 常驻系统提示词 | 删除「禁止因时间/长度关系中断任务。禁止主动询问用户是否继续」旧句，替换为六段新规则 | `jcc prompt --section proactive` 真机输出完整六段，exit 0 |
| `doing_tasks.yml` 渐进式开发条目去掉「不询问 / 禁止中途暂停询问是否继续」 | 常驻系统提示词 | 改为持续推进、不等待，并指向「持续推进与停止条件」 | `jcc prompt --section doing_tasks` 输出命中，exit 0 |
| `goal_driven.yml` 去掉「不反复询问是否继续」 | 常驻系统提示词 | 改为「不无故停下等待用户指示」 | `jcc prompt --section goal_driven` 输出命中，exit 0 |
| `round_gate.yml` 全局原则与停止条件对齐 | 轮次闸门提示词 | 改为「缺少用户输入就无法继续、或遇到明确不能越过的限制时才停下」 | 提示词一致性门禁通过；该段不在快照可打印集合内 |
| 提示词黄金快照刷新 | `Brain.Prompts.Tests` | 快照同步 proactive / doing_tasks / goal_driven 新文案 | `dotnet test Brain.Prompts.Tests` 247/247 通过 |

## 验证记录

- 全仓编译：`pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1` → `[build] 通过：240 个项目，用时 01:54.14`，退出码 0。
- 测试：`dotnet test modules/cognition/brain_prompts_tests/Brain.Prompts.Tests.csproj` → `通过: 247，失败: 0`，退出码 0。
- 真机：`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe prompt --section proactive` → 输出「## 持续推进与停止条件」及六段新文案，exit 0；`--section doing_tasks` → 「渐进式开发：…持续推进、不等待（推进与停止条件见“持续推进与停止条件”）…」exit 0；`--section goal_driven` → 「…不无故停下等待用户指示。」exit 0。
- 门禁：`Verify-PromptYamlConsistency.py`（102 个 yml）、`Verify-DocMetadata.py --check-index`、`Verify-TaskNumbering.py`、`Verify-JccaRegulation.py`、`Verify-LineEndings.py`、`Verify-StyleGate.py` 全部 exit 0。

<!-- 🤖 Auto Decision: 以「持续推进与停止条件」替换禁止询问继续的硬性禁令，保留渐进式开发提交纪律与高危操作确认；替代方案（仅删禁令不留引导）会让模型在可自行排查的故障前停下，弃。验证：全仓 240 项目编译、Brain.Prompts.Tests 247/247、jcc prompt 三段真机输出与门禁全过。 -->