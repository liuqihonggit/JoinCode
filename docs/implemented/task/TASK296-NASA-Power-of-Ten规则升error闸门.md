# TASK296 — NASA Power of Ten 规则 JCC9501/JCC9504 升 error 闸门

- 状态：completed
- 日期：2026-12-18
- 上游：[ADR 0218](../adr/engineering_ci_test/0218-nasa-power-of-ten-csharp-adaptation.md)、[ADR 0205](../adr/engineering_ci_test/0205-analyzer-feature-switches-and-ratchet.md)

## 1. 目标

JCC9501（禁 goto/直接递归）与 JCC9504（函数体 ≤60 行）存量清零后，将 `.editorconfig` 严重度由 `suggestion` 升为 `error`，形成不可回退的编译闸门；同步修复升档后暴露的违规，完成红绿验收并记录。

## 2. 任务清单

1. `.editorconfig` 将 JCC9501/JCC9504 升为 `error`，不添加路径或逐点豁免。
2. 全仓无增量重编译暴露并清理存量违规。
3. 红绿探针验证 error 闸门对 goto、直接递归、超 60 行方法均生效且撤销后恢复绿色。
4. 目标测试与全仓构建通过，更新 ADR 0218 升档记录。

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `.editorconfig` 两条规则 severity 升为 `error`（[ADR 0218 §5](../adr/engineering_ci_test/0218-nasa-power-of-ten-csharp-adaptation.md)） | 全仓 239 个工程（`Build-AllDomains` 临时解决方案，含 NativeGui.Core.Tests/Host.Tests） | 是 | 是：`build-nasa-ratchet-full-rebuild3.log` exit 0，0 error |
| `DshSettingsStore.Flatten` 递归改显式栈迭代 | `DshSettingsStore` 配置扁平化/合并、`DshSettingsStoreTests` | 是 | 是：DshSettingsStore 相关测试 14 passed |
| `DshSettingsStore.WriteLevel` 递归改显式栈 + `GroupEntriesAtDepth` 保序分组 | 命名空间视图树构建、`DshSettingsStoreTests` | 是 | 是：同上 14 passed |
| `CommitCommand.ExecuteAsync` 拆分 `TryHandlePreflightArguments` / `CommitAndReportAsync` | `/commit` 帮助/非法选项预检与提交报告、`CommitCommandTests` | 是 | 是：`CommitCommandTests` 9 passed |
| JCC9501/JCC9504 规则单测与 error 闸门真机探针 | 分析器诊断、构建闸门 | 是 | 是：`NasaPowerOfTenRulesTests` 6 passed；红探针命中 `JCC9501`（直接递归、goto）与 `JCC9504`（65 行）error，归档探针后绿构建 exit 0 |

## 4. 验收记录（原样摘要）

- 全仓无增量重编译：`dotnet build .xxx/build/full.slnx -c Debug -m --no-incremental` → exit 0，无 JCC9501/JCC9504 诊断（日志 `.xxx/logs/build-nasa-ratchet-full-rebuild3.log`）。
- 红探针：`TempNasaProbe.cs` 注入直接递归/goto/65 行方法 → `error JCC9501`、`error JCC9504`，build exit 1（日志 `.xxx/logs/probe-nasa-red.log`）；将探针 `Move-Item` 归档到 `.xxx/logs/TempNasaProbe.cs.20261218.del` 后 → `greenExit=0`（日志 `.xxx/logs/probe-nasa-green.log`）。
- 测试：
  - `dotnet test modules/generators/aot_safety_tests/AotSafety.Tests.csproj -c Debug --no-restore --filter "FullyQualifiedName~NasaPowerOfTenRulesTests"` → 6 passed
  - `dotnet test native_gui/tests/native_gui.core.tests/NativeGui.Core.Tests.csproj -c Debug --no-restore --filter "FullyQualifiedName~DshSettingsStore"` → 14 passed
  - `dotnet test modules/composition/composition_tests/Composition.Tests.csproj -c Debug --no-restore --filter "FullyQualifiedName~CommitCommandTests"` → 9 passed

## 5. 未验证项

- NativeAOT 发布态构建未在本任务重跑，相关改动仅为等价的迭代实现与私有 helper 拆分，已由 Debug 全仓分析器编译与单测覆盖。