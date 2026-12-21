# TASK327 诊断引导缺口清零与门禁升级

> 🔗 决策：[ADR 0207](../adr/engineering_ci_test/0207-ai-guided-diagnostics-contract.md)（AI 引导式诊断契约）、[ADR 0233](../adr/engineering_ci_test/0233-blocking-must-guide.md)（拦截即引导）

- 状态：completed
- 日期：2026-12-21

## 1. 目标

把 ADR 0207 遗留的「Description 只喊禁止、修复写法藏在 HelpLinkUri」缺口清零，并把审计脚本从本地自检升级为 CI 硬门禁。这是 ADR 0233「存量触达即补」的第一次触达。

## 2. 现状盘点与判定

审计脚本报 7 条候选，人工复核后分两类：

| 类别 | 规则 | 判定 |
|------|------|------|
| 真缺口 | JCC3004 / JCC3008 / JCC9305 | Description 只有根因，修复写法与豁免出口全在 HelpLinkUri（AI 读不到）→ 补进 Description |
| 误报 | JCC1018 / JCC12006 / JCC12007 / JCC4008 | 引导已在 Description 括号/分号里，或由 `{1}` 占位符合成拼接（ADR 0207 §2.2）→ 不改规则，改脚本 |

## 3. 改动清单

| # | 改动 | 落点 |
|---|------|------|
| 1 | JCC3004 补 `Fix: set RedirectStandardError=false / consume stderr...` + 豁免 | `rules/UnreadStderrRule.cs` |
| 2 | JCC3008 补 `改为 await foo.ConfigureAwait(false)` + 宿主/测试豁免 | `rules/ConfigureAwaitFalseRule.cs` |
| 3 | JCC9305 补 `using var` / 手动释放 / 转移所有权三类写法 + 借用豁免 | `rules/memory_leak/LocalDisposableLeakRule.cs` |
| 4 | 脚本加否定语境处理（`禁止使用` 的 `使用` 不算引导） | `Verify-AnalyzerGuidance.py` |
| 5 | 脚本识别 `{N}` 动态占位符为已引导 | 同上 |
| 6 | 词表补 `fix/consume/remove/覆盖/登记/豁免/构造` | 同上 |
| 7 | `--strict` 接入 `ci-architecture.yml` | `.github/workflows/ci-architecture.yml` |
| 8 | 重跑生成脚本刷新门禁索引 | `docs/reference/gates.md` |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| 三条诊断引导补齐 | AI 读 `Diagnostic.GetMessage()` | ✅ | ✅ 审计脚本 --strict 0 候选；36 测试通过 |
| 脚本否定语境/动态占位符 | CI 门禁 | ✅ | ✅ 三组正反例红绿（§5） |
| CI 门禁接线 | PR 静态门禁 | ✅ | ✅ gates.md 显示 `ci-architecture.yml` |

## 5. 验收记录

### 5.1 审计脚本（正例）

```
$ python non_deliverables_tools/scripts/Verify-AnalyzerGuidance.py --strict
TOTAL_RULES 119
EMPTY_DESCRIPTION 0
NO_GUIDANCE (候选，需人工复核) 0
RESULT: PASS
exit=0
```

### 5.2 反例验证（只喊禁止必须被抓到）

用 `.xxx/negtest_src/FakeRule.cs` 注入 `Description = "禁止使用 foo。这是坏习惯。"`：

```
NO_GUIDANCE (候选，需人工复核) 1
  NOGUIDE: JCC9999 | FakeRule.cs | 禁止使用 foo。这是坏习惯。
RESULT: FAIL —— 诊断必须给出可执行引导 (ADR 0207)
exit=1
```

### 5.3 正例验证（有引导必须放行）

注入 `Description = "禁止使用 foo。改为 bar.ConfigureAwait(false)，豁免时用 #pragma。"`：

```
NO_GUIDANCE (候选，需人工复核) 0
RESULT: PASS
exit=0
```

### 5.4 编译与测试

```
$ dotnet build modules/generators/aot_safety_generator/AotSafety.Generator.csproj -c Debug
已成功生成。0 个警告 0 个错误

$ dotnet test modules/generators/aot_safety_tests/AotSafety.Tests.csproj ... --filter "ProcessDeadlockAnalyzerTests|LocalDisposableLeakRuleTests|AwaitWithoutConfigureAwaitInLib"
已通过! - 失败: 0，通过: 36，已跳过: 0，总计: 36
```

**路径覆盖**：成功（119 条规则 + 注入有引导）、失败（注入只喊禁止）、边界（否定语境、动态占位符、英文描述）。

**未验证路径**：CI 环境实际运行（Python 3 版本差异）；本地 Python 语义一致，`timeout 30` 与 CI 写法相同。

**决策记录**：否定语境处理用 `NEGATION = re.compile(r"(禁止|不得|不允许|不要|避免|不能).{0,12}")` 遮蔽后判定。替代方案是扩展词表加精确短语，但无法覆盖「禁止使用」中「使用」被误算的通用问题，故采用遮蔽法。
