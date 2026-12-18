# TASK299 真实用户走查第四十六批 — 退出码帮助的跨平台提示

- 起点：`w2 = ebeb64cf7`（PR #1083 合并后，与 main 同点）。
- 依据：[ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)（输入—预期—实际—修复—复验闭环；P0 功能/信任 > P1 统一结构 > P2 易用性）、[ADR 0080](../adr/engineering_ci_test/0080-manual-exe-testing-guide.md)（真实命令输出）.
- 范围：`jcc -h exit` 帮助文本与对应回归测试。不改退出码枚举、不改 CI 判断、不改运行时行为。

## 1. 真实证据与根因

走查从 `jcc --help` 暴露的 7 个帮助主题入手，逐个真机拉取并验证「帮助承诺」与「真实行为」是否一致。`-h exit` 一项发现跨入口语义不一致：

| # | 输入 | 预期（帮助承诺） | 实际输出 | 判定 |
|---|------|----------------|----------|------|
| 1 | `jcc -h exit` | 表列 `1234 --await 超时`，尾注「退出码用于脚本判断：0=成功，非 0 按上方含义处理」 | 表与尾注如述，无任何平台/截断说明 | 承诺面向所有 shell 脚本 |
| 2 | `jcc --await 3 -p "hi"`（Git Bash） | exit=1234 | exit=**210**，stdout/stderr 全空 | 与承诺不符 |
| 3 | 同上 `--json` | 结构化错误信封 | `{"ok":false,"error":{"code":"TIMEOUT_AWAIT_DIAGNOSTIC",...}}` 完整输出，exit 仍 210 | 输出正确，退出码仍不符 |
| 4 | 同 exe 经 PowerShell `Start-Process -PassThru -Wait` | `.ExitCode=1234` | **1234** | .NET/Windows 完整值正确 |
| 5 | 计算验证 | — | `1234 mod 256 = 210`；`1240~1244 → 216~220` | 与 #2 完全吻合 |

根因：**POSIX shell（bash/sh）只保留进程退出码的低 8 位**。`ExitCode.AwaitTimeout = 1234`（及 `1240~1244` 超时族）在 Windows/.NET 层是完整 32 位值，`PowerShell $proc.ExitCode` 与 CI 的 `if ($exitCode -eq 1234)` 判断都正确；但经 bash 执行时 `1234 & 0xFF = 210`。帮助文本把「用于脚本判断」的退出码原样列出，却没有说明这一跨平台事实，导致 bash 脚本按 `if [ $? -eq 1234 ]` 判断永远不成立。

优先级判定（ADR 0201 D1）：**P1 统一结构** —— 同一种退出码信息在不同入口（.NET/PowerShell vs bash）含义不同，导致自动化消费失败；但核心功能正常、错误信息可读，不属 P0。修共享根因（帮助文本），不为 bash 单写一套退出码。

## 2. 设计决策

- **不改退出码枚举值**：`AwaitTimeout=1234` 是 CI/E2E 脚本依赖的历史契约（`ci-e2e.yml:238/357`、`run_e2e_test.ps1:369` 用 .NET `ExitCode` 判断 1234，行为正确）。改成 ≤255 会破坏这些判断。
- **不改运行时行为**：`Environment.Exit(1234)` 保留，Windows/.NET 层契约不变；bash 的截断是 POSIX 语义，jcc 无法也不应规避。
- **只补帮助文本的跨平台说明**：在 `-h exit` 尾注明确「退出码是 Windows/.NET 完整值；bash/sh 等 POSIX shell 只保留低 8 位（如 1234→210）」，让脚本作者能正确判断。
- 回归测试守住「1234 仍可见」（不破坏既有断言）与「新增截断说明可见」。

替代方案：
1. 把退出码全改到 ≤255 —— 放弃，破坏 CI/E2E 既有契约，且 Windows 层原本正确。
2. 运行时检测父 shell 并按不同值退出 —— 放弃，过度工程，且违背「单一退出码真相」。
3. 只在 README 写一句说明 —— 放弃，`-h exit` 是脚本作者真正会看的地方，帮助内自洽优先。

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| `-h exit` 尾注补 POSIX 低 8 位截断说明 | `modules/apps/cli/app/builder/ApplicationBuilder.cs` ShowExitCodes | 是 | 是：真机 `jcc -h exit` 尾注新增「上表为 Windows/.NET 完整值，bash/sh 等 POSIX shell 只保留低 8 位（如 1234→210、1240→216）」，exit 0 |
| 回归测试守住 1234 可见 + 截断说明可见 | `test/unit/host.tests/cli/CliHelpTopicsTests.cs` | 是 | 是：新增 `ShowHelp_ExitTopic_ExplainsPosixExitCodeTruncation`；`CliHelpTopicsTests` 2/2 通过 |
| 真机双读退出码（bash=210 / PowerShell=1234）| 真实命令输出 | 是 | 是：修复前已取证 bash `--await` → 210、`Start-Process` → 1234、`1234 mod 256=210`；修复后 bash 复验仍 210，与新说明吻合 |
| 完整编译 | 主项目 | 是 | 是：`dotnet build JoinCode.csproj -c Debug` 0 警告 0 错误（未关分析器） |
| 无缝部署 | `Deploy-JccDev.ps1 -SkipBuild` | 是 | 是：新版本 `dev-c6-8df5cfca0eb8526`，验证通过、指针切换、deploy_exit=0 |

## 4. 未验证路径（如实披露）

- 未验证 macOS/Linux 原生 PowerShell 与 bash 的行为；本批只在本机 Windows + Git Bash 取证。POSIX 截断是 shell 层通用语义，与 OS 无关，但不同 shell（zsh/fish）未逐一验证。
- 未改动 CI/E2E 脚本的判断逻辑（它们本来就正确）；只验证其依赖的 1234 枚举值未变。
- 其它退出码族（1240~1244）的截断值由数学推导给出（216~220），未逐条真机触发（需要卡死各子系统才能复现，成本不成比例）。

## 5. 复验命令与真实输出

```
$ jcc -h exit | tail -2
退出码用于脚本判断：0=成功，非 0 按上方含义处理；上表为 Windows/.NET 完整值，bash/sh 等 POSIX shell 只保留低 8 位（如 1234→210、1240→216）
exit=0

$ jcc --await 2 -p hi >/dev/null 2>&1; echo $?
210

$ jcc --bogus
  ✖ [ARG_PARSE_ERROR]  未知选项: --bogus
  💡 使用 --help 查看可用选项
exit=3

$ dotnet test Host.Tests.csproj --filter FullyQualifiedName~CliHelpTopicsTests
已通过! - 失败: 0，通过: 2，总计: 2
```

未验证：zsh/fish 的截断值、1240~1244 逐条真机触发（见 §4）。
