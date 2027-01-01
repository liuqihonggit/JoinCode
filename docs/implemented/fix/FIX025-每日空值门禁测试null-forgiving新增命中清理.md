# FIX025. 每日空值门禁测试 null-forgiving 新增命中清理

- 状态：completed
- 日期：2027-01-01
- 关联：`ShellSandboxPolicyTest.cs`、`RewindCommandTest.cs`、`HookFailureBlockingTests.cs`、`InterruptHookManagerTests.cs`、`NativeJsonContextTests.cs`、`SlashArgCompletionTests.cs`

## 现象

`CI Daily Main Verify`（run 53137471839）的 `Style gate (daily)` job 失败：`Verify-StyleGate.py` 汇总总计 0，`Verify-NullForgivingBudget.py` 报 6 项测试代码 null-forgiving 未登记基线或超出基线：

- `modules/cognition/hands_shell_tests/core/ShellSandboxPolicyTest.cs` 2 处
- `modules/composition/composition_tests/ux/RewindCommandTest.cs` 3 处
- `modules/guard/guard_hooks_tests/execution/core/HookFailureBlockingTests.cs` 1 处
- `modules/guard/guard_hooks_tests/lifecycle/InterruptHookManagerTests.cs` 2 处
- `modules/llm/llm_tests/adapters/llm/serialization/NativeJsonContextTests.cs` 10 -> 11
- `native_tui/tests/NativeTui.Tests/repl/SlashArgCompletionTests.cs` 3 处

## 根因

- 2027-01-01 合入的 #1225 / #1226 / #1228 / #1229 在新增测试里直接写 `!`（含 `?.` 判空后仍用 `!` 取值、反序列化表达式尾部直接 `!`），未按 ADR 0209 的三类合法模式书写（`null!` 类实参、非空断言后 `!`、`Assert.NotNull` 后置条件）。
- 空值门禁只在每日工作流的 `style-gate` job 运行，PR CI 不含该步骤（TASK374 的分层决定），新增 `!` 未经拦截进入 main。

## 修复

- `ShellSandboxPolicyTest`、`RewindCommandTest`、`HookFailureBlockingTests`：在使用 `!` 前补 `Should().NotBeNull()` 断言（既有白名单模式）。
- `NativeJsonContextTests`：新增的 verbosity 用例改为文件既有的 `deserialized.Should().NotBeNull(); deserialized!.Verbosity...` 写法。
- `InterruptHookManagerTests`：`captured()` 的返回值落局部变量后 `Assert.NotNull(payload)`（xunit 的 `[NotNull]` 后置条件），去掉 `captured()!`。
- `SlashArgCompletionTests`：用 `Assert.NotNull(shell.Suggester)` 取代 `?.` 判空加 `shell.Suggester!`，后续断言直接使用非空成员。
- 基线 `null-forgiving-baseline.txt` 无需改动：修复后计数回到基线 857 处 / 225 个文件。

## 验收（真实输出）

- `python non_deliverables_tools/scripts/Verify-NullForgivingBudget.py`：
```
JCC11003 门禁通过：生产代码 0 处；测试代码存量 857 处 / 225 个文件（基线一致）
```
- `pwsh non_deliverables_tools/scripts/Build-AllDomains.ps1 -Changed`：
```
[build] 通过：5 个项目，用时 00:59.94
```
构建日志 `0 个警告` / `0 个错误`。
- 定向单测：`Hands.Shell.Tests` 的 `ShellSandboxPolicyTest` 21 通过；`Composition.Tests` 的 `RewindCommandTest` 15 通过；`Guard.Hooks.Tests` 的 `HookFailureBlockingTests` 与 `InterruptHookManagerTests` 15 通过；`Llm.Tests` 的 `NativeJsonContextTests` 12 通过；`NativeTui.Tests` 的 `SlashArgCompletionTests` 8 通过。
