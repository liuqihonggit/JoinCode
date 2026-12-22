# FIX017. YamlDotNet 漏洞导致每日与夜间 CI 还原失败

- 状态：completed
- 日期：2026-12-22
- 关联：PR #1141 合并后定时任务；CI Daily Main Verify run 51042112918；CI Nightly Build run 51024677914

## 现象

main 上两个每日定时工作流报红，失败都发生在 NuGet 还原阶段，尚未进入编译：

- `CI Daily Main Verify` 的 `build / Build`：`error NU1903: Warning As Error: Package 'YamlDotNet' 18.1.0 has a known high severity vulnerability, https://github.com/advisories/GHSA-r5w3-c3gf-w53h`。
- `CI Nightly Build` 的 `Nightly Build + Pack`：同一 `NU1903`，`build/sln/JoinCode.slnx` 中依赖 YamlDotNet 的项目全部还原失败。

PR 的常规 CI 受 NuGet 缓存影响未暴露，定时任务在全新 runner 上刷新漏洞数据后触发；仓库开启了 `TreatWarningsAsErrors=true`，`NU1903` 直接升级为错误。

## 根因

- 仓库统一版本源 `Directory.Build.props` 的 `YamlDotNetVersion` 仍为 `18.1.0`，`native_tui` 独立构建域在 `NativeTui.Core.csproj` 也硬编码 `18.1.0`。
- 安全公告 `GHSA-r5w3-c3gf-w53h` 标记 18.1.0 存在高危漏洞；该公告在 12 月 22 日定时任务运行时生效。
- 升级验证中发现 **18.1.1 仍被当前 NuGet 漏洞库标记为受影响**，18.1.2 才解除；因此不能只升一个补丁位到 18.1.1。

## 修复

- `Directory.Build.props`：`YamlDotNetVersion` 18.1.0 → 18.1.2（覆盖 Primitives.Shared / Primitives.Tools / Infrastructure / Plugins.Infrastructure 的 `PackageReference`）。
- `native_tui/src/NativeTui.Core/NativeTui.Core.csproj`：独立构建域硬编码版本同步为 18.1.2。
- 同步更新 ADR 0176 与 DSG055 中残留的 "仓库内置 YamlDotNet 18.1.0" 事实描述。
- 不新增 NuGet 缓存绕过或 `NoWarn` 豁免：漏洞告警本身应保留，修复方式是消除易受攻击版本。

## 验收表（四列）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `YamlDotNetVersion=18.1.2` 统一版本源 | 4 个 `$(YamlDotNetVersion)` PackageReference 项目 | 是 | 是：Pack/全量解决方案无缓存 restore 成功，0 警告 0 错误 |
| native_tui 独立构建域版本同步 18.1.2 | `NativeTui.Core.csproj`（传递到 NativeTui.Markdown/Host） | 是 | 是：`JoinCode.Pack.slnx` 与 `JoinCode.slnx` 全量编译通过 |
| 漏洞依赖清零 | `dotnet list package --vulnerable --include-transitive` | 是 | 是：所有项目均「没有易受攻击的包」 |

## 验证记录

```text
restore_pack_exit=0 restore_all_exit=0   # dotnet restore ... --no-cache --nologo
build_pack_exit=0  已成功生成。0 个警告 0 个错误 已用时间 00:00:59.77
build_all_exit=0   已成功生成。0 个警告 0 个错误 已用时间 00:00:52.94
dotnet list build\sln\JoinCode.slnx package --vulnerable --include-transitive --no-restore
  → 所有项目：在给定当前源的情况下，给定项目“...”没有易受攻击的包。
已通过! - 失败: 0，通过: 1763，总计: 1763 - JoinCode.Abs.Core.Tests.dll
已通过! - 失败: 0，通过:  233，总计:  233 - JoinCode.CliNodes.Tests.dll
```

注：先用 18.1.1 重建时 `dotnet list package --vulnerable` 仍对全部项目报 `YamlDotNet 18.1.1 High GHSA-r5w3-c3gf-w53h`；改到 18.1.2 后漏洞扫描清零，restore/build 均无 `NU1903`。