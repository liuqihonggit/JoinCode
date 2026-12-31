# FIX023. 每日风格门禁 S3 与遗留测试预算及 AOT 探针编译错误清理

- 状态：completed
- 日期：2026-12-31
- 关联：`HttpUrl.cs`、`SemanticVersion.cs`、`MimeType.cs`、`BruteForceAnn.cs`、`AbsoluteTimeoutMiddlewareTests.cs`、`DagTests.cs`、`TypedValueJsonContractTests.cs`、`AgentWorktreeManagerTests.cs`、`MergeQueueServiceTests.cs`、`BinaryContentTests.cs`、`NotebookServiceTests.cs`、`aot-pithosdb-probe.csproj`、`null-forgiving-baseline.txt`

## 现象

`Verify-StyleGate.py` 报 3 条 S3（生产代码禁止 null-forgiving `!`）：`HttpUrl.cs:98`、`SemanticVersion.cs:103` 与 `BruteForceAnn.cs:255`；`Verify-NullForgivingBudget.py` 报测试文件存量超基线或基线滞后；`test/aot/aot_pithosdb_probe` 裸 `dotnet build` 报 4 个调用点 JCC9001。PR CI 未跑到这两道每日门禁，问题被带进主干；处理期间合入的强类型化第二批又新增了 2 处 S3（`MimeType.cs:207/211` 的 `out extension!` / `out mimeType!`）与测试 null-forgiving 命中（`TypedValueJsonContractTests.cs`、`AgentWorktreeManagerTests.cs`、`MergeQueueServiceTests.cs`、`BinaryContentTests.cs`、`NotebookServiceTests.cs`）。

## 根因

- `UrlValueRules.TryCreate` 的 `out Uri canonical` 在失败提前返回前只能用 `null!` 占位，缺少 `[NotNullWhen(true)]` 可空注解。
- `SemanticVersion.CompareTo` 重复访问 `other.PreRelease`，流分析不认前文判空，补了 `!`。
- PR #1210 的 `FlatSnapshot` 字段依赖对象初始化器赋值，用 `null!` 占位。
- 测试文件沿用旧式 `!` 断言或 `.Value` 取值，偏离「非空断言先写断言」的白名单模式；`DagTests.cs` 计数下降后基线未同步。
- AOT 探针仅引用 NuGet PithosDB、刻意验证真实磁盘持久化，却未声明分析器排除，CI 用 `-p:JccAnalyzers=false` 掩盖了本地裸编译错误。

## 修复

- `UrlValueRules.TryCreate` 改为 `[NotNullWhen(true)] out Uri? canonical`，失败赋 `null`，并补 `System.Diagnostics.CodeAnalysis` 全局 using。
- `SemanticVersion.CompareTo` 提前提取 `leftPreRelease` / `rightPreRelease` 局部变量判空。
- `MimeExtensionMap.TryGetExtension` / `TryGetMimeType` 改 `[NotNullWhen(true)] out string?`，去掉 `out ...!`。
- `FlatSnapshot` 改只读字段 + 带参构造函数，`Build` 直接返回新实例。
- 测试在使用 `!` 前补 `Should().NotBeNull()` 断言（含强类型化第二批新增的 5 个测试文件）；`ToolTimeoutPolicyTests` 改用 `Duration.FromMinutes(3)` 断言；`DagTests` 用 `NullString()` 辅助方法传入 null；同步删除 `null-forgiving-baseline.txt` 中 `DagTests.cs` 与 `BinaryContentTests.cs` 的僵尸基线。
- `aot-pithosdb-probe.csproj` 声明 `ExcludeJccAnalyzers=true` 并注明 CI 同样关闭分析器的手动探针定位。

## 验收（真实输出）

- `Verify-StyleGate.py`：
```
== 汇总 ==
总计: 0
```
- `Verify-NullForgivingBudget.py`：
```
JCC11003 门禁通过：生产代码 0 处；测试代码存量 857 处 / 225 个文件（基线一致）
```
- `dotnet build test/aot/aot_pithosdb_probe/aot-pithosdb-probe.csproj`：
```
已成功生成。
    0 个警告
    0 个错误
```
- 定向单测：`Abs.Core.Tests` 104 通过（含 TypedValueJsonContractTests、MimeType、FileExtension、HttpUrl、SemanticVersion、EndpointUrl）、`Structura.Tests` DagTests 142 通过、`Hands.Shell.Tests` 30 通过（含 ToolTimeoutPolicyTests、NotebookServiceTests）、`CodeIndex.Tests` ANN/VectorMath 39 通过、`Hands.Api.Tests` BinaryContentTests 6 通过、`Agents.Tests` AgentWorktreeManagerTests 20 通过、`Infra.Utils.Tests` MergeQueueServiceTests 7 通过；`CodeIndex.csproj` 0 警告 0 错误。
- 其余静态门禁 `Verify-PrimitiveCatalog.py`、`Verify-ConstClassification.py`、`Verify-LineEndings.py`、`Verify-NoLockPrimitives.py`、`Verify-JccaRegulation.py`、`Verify-TaskNumbering.py`、`Verify-DocMetadata.py` 全部 exit=0。
