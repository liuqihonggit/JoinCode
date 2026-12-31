# FIX024. 权限矩阵测试换行依赖与遗留测试 null-forgiving 清理

- 状态：completed
- 日期：2027-01-01
- 关联：`PermissionDecisionMatrixTests.cs`、`TypedValueJsonParameterizedTests.cs`、`WorktreeMiddlewareOrderAgnosticTests.cs`、`permission_decision_matrix.yml`

## 现象

- `Guard.Security.Tests` 的 `PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_UnknownActionOrMissingRowThrows` 在 Windows `core.autocrlf=true` 工作区失败：测试对默认 YAML 删除 `light` 行后，`PermissionDecisionMatrix.Parse` 未抛出预期的 `InvalidOperationException`。
- `Verify-NullForgivingBudget.py` 报告两个测试文件存在未登记基线的 null-forgiving：`modules/llm/agents_tests/agents/worktree/WorktreeMiddlewareOrderAgnosticTests.cs`（1 处）与 `test/unit/abs.core.tests/values/TypedValueJsonParameterizedTests.cs`（18 处）。

## 根因

- `PermissionDecisionMatrixTests.LoadDefaultYaml()` 原样返回内嵌资源文本，随后按 `"...\n"` 字面量替换整行；`core.autocrlf=true` 检出时资源工作区为 CRLF，嵌入资源保留 `\r\n`，导致按行删除字符串匹配不到，被“变异”的 YAML 仍然完整合法。这是测试对工作区换行的隐含依赖，不是解析器缺陷。
- `TypedValueJsonParameterizedTests` 的 18 个值对象空值分支仍使用 `(XxxRef)dto!` 旧式强转；`WorktreeMiddlewareOrderAgnosticTests` 对可空的 `EntityResolver.Resolve<WorktreeEntity>(...)` 直接补 `!`。`Verify-NullForgivingBudget.py` 基线是「测试代码只减不增」，且 `--write-baseline` 明确拒绝新增未登记文件，因此应按白名单模式消除 `!` 而不是扩充基线。

## 修复

- `PermissionDecisionMatrixTests.LoadDefaultYaml()` 在读取嵌入资源后统一把 `\r\n` 与孤立 `\r` 归一为 `\n`，使按行变异在 LF/CRLF 工作区都成立；不修改资源文件与生产解析器。
- `TypedValueJsonParameterizedTests` 18 处 `(XxxRef)dto!` 改为 `Assert.IsType<XxxRef>(dto)`，既做类型断言又取得非空强类型值。
- `WorktreeMiddlewareOrderAgnosticTests` 改用 `EntityResolver.Resolve<WorktreeEntity>(...) ?? throw new InvalidOperationException(...)` 后 `await using var record = resolved`，并保留非空断言。

## 验收（真实输出）

- `dotnet test modules/guard/guard_security_tests/Guard.Security.Tests.csproj -c Debug --filter "FullyQualifiedName~PermissionDecisionMatrixTests"`：
```
已通过! - 失败:     0，通过:    17，已跳过:     0，总计:    17
```
- `dotnet test modules/guard/guard_security_tests/Guard.Security.Tests.csproj -c Debug --no-build`：
```
已通过! - 失败:     0，通过:  1575，已跳过:     2，总计:  1577
```
- `dotnet test test/unit/abs.core.tests/Abs.Core.Tests.csproj -c Debug`：通过 2387，失败 0。
- `dotnet test modules/llm/agents_tests/Agents.Tests.csproj -c Debug`：通过 856，失败 0；`WorktreeMiddlewareOrderAgnosticTests` 20/20 通过。
- `python non_deliverables_tools/scripts/Verify-NullForgivingBudget.py`：
```
JCC11003 门禁通过：生产代码 0 处；测试代码存量 857 处 / 225 个文件（基线一致）
```
- 全仓构建 `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1`：通过 242 个项目，用时 01:50.37，日志 `.xxx/logs/build/20270101-031018-full.log`。
