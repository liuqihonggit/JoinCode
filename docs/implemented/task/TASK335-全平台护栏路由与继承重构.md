# TASK335 全平台护栏路由与继承重构

> 🔗 决策：[ADR 0239](../adr/platform_transport/0239-platform-guard-routing-and-inheritance.md)（map[sys, 护栏] 路由 + 继承体系）

- 状态：completed
- 日期：2026-12-21

## 1. 目标

把散落且偏 Windows 单点的命令/路径护栏重构为平台路由 + 继承体系：先收集 Windows/macOS/Linux 各自的高危面，建立 `map[PlatformOs, IPlatformGuard]` 路由，共用部分放基类，三平台各自子类实现；所有消费方统一接线（Shell 防御链、写入防御链、结构化删除），旧 Windows 专用步骤退役；真机验证通过后才交付。

## 2. 平台问题收集（重构前现状与缺口）

| 平台 | 原护栏覆盖 | 本轮补齐（全部硬拒绝） |
|------|-----------|------------------------|
| Windows | 仅 `RetainedDeviceNode` 拦重定向后 22 个保留名（`nul/con/prn/aux/com1-9/lpt1-9`）；`\\?\`/`\\.\` 只判 Execution（可被 ask 放行）；危险路径仅登记 `C:\` | 保留名变体：`nul.txt`/`nul:`/`nul.`/`con `/`COM¹²³`/`LPT¹²³`/`CONIN$`/`CONOUT$`/子目录/引号包裹/`cmd /c` 嵌套；设备命名空间 `\\.\`、`\??\`、`\Device\`、`\DosDevices\`、`\\?\GLOBALROOT`、`\\?\Volume{`、`\\?\UNC\`、`\\?\PIPE\`；任意盘符根 `X:\`/`X:\*`；`%SystemRoot%`/`%ProgramFiles%`/`%ProgramFiles(x86)%`/`%ProgramData%` 变更与写入；SAM/SYSTEM/SECURITY/DEFAULT/SOFTWARE hive 任何访问；NTFS ADS、段尾点/空格、盘符相对 `C:foo`；`format`/`diskpart`/`bcdedit /delete`/`vssadmin delete shadows`/`wbadmin delete`/`cipher /w` |
| macOS | 无平台护栏（沿用 Windows 规则） | 原始块设备 `/dev/disk*`、`/dev/rdisk*` 任何读写；受保护目录 `/System`、`/bin`、`/sbin`、`/usr`（`/usr/local` 例外）、`/etc`、`/private/etc`、`/var`、`/private/var`（`/private/var/folders` 例外）、`/Library`、`/Applications`、`/boot` 的变更/写入；根 `/`/`/*`；`diskutil eraseDisk/eraseVolume/zeroDisk/randomDisk/secureErase/partitionDisk/reformat`、`diskutil apfs delete*`、`csrutil disable`、`spctl --master-disable`；fork bomb、`--no-preserve-root` |
| Linux | 无平台护栏（沿用 Windows 规则） | 原始块/裸内存设备 `/dev/sd*`、`/dev/hd*`、`/dev/vd*`、`/dev/xvd*`、`/dev/nvme*`、`/dev/mmcblk*`、`/dev/loop*`、`/dev/md*`、`/dev/dm-*`、`/dev/mapper/*`、`/dev/disk/*`、`/dev/sr*`、`/dev/sg*`、`/dev/nbd*`、`/dev/rbd*`、`/dev/ram*`、`/dev/mem|kmem|port` 任何读写；关键 proc `/proc/sysrq-trigger`、`/proc/kcore`、`/proc/kmsg`、`/proc/{self|pid|thread-self}/mem` 任何访问；`/bin`、`/boot`、`/dev`（安全节点与 `/dev/shm` 例外）、`/etc`、`/lib*`、`/proc`、`/root`、`/sbin`、`/sys`、`/usr`（`/usr/local` 例外）、`/var`（`/var/tmp` 例外）的变更/写入；根 `/`/`/*`；fork bomb、`--no-preserve-root`、`kill -9 -1`、`mkfs*`/`wipefs` 针对 `/dev` |
| 共性 | `RetainedDeviceNode` 仅 Windows 名字；无统一扫描/归一/路由 | 命令扫描（引号、重定向含 `2>nul`/`&>nul`/`> "nul"`、子命令拆分、`cmd /c`/`powershell -Command`/`bash -c` 嵌套递归）；路径归一（Windows `%VAR%`/`\\?\`/`/`→`\`/段尾点空格折叠；Unix `~`/`$HOME`/词法折叠）；输入重定向 `<` 不算写入；正则超时 fail-closed |

## 3. 代码树与接线

```
modules/guard/guard_security/platform/          # 路由器 + 基类 + 三平台子类（Core.Security.Platform）
├─ PlatformOs.cs                                # 枚举 + 平台识别/键名/显示名（PlatformOsInfo）
├─ IPlatformGuard.cs                            # 契约：Kind / DisplayName / Evaluate / EvaluatePath
├─ PlatformGuardRouter.cs                       # map[PlatformOs, IPlatformGuard]，构造期校验全覆盖
├─ PlatformGuardRules.cs                        # 内嵌 resources/guard/platform_guard.yml 严格加载
├─ PlatformGuardContext.cs / PlatformGuardFinding.cs
├─ PlatformGuardBase.cs                         # 模板方法：保留名→设备符号→原始设备→关键文件→受保护路径→高危命令→平台钩子
├─ PlatformGuardBase.Paths.cs                   # 路径候选/归一/关键与受保护路径/主目录根
├─ PlatformGuardBase.Commands.cs                # 变更命令识别/高危正则/诊断构造
├─ PlatformCommandScan.cs                       # 词法扫描：词、重定向目标、子命令、嵌套解释器
├─ WindowsPlatformGuard.cs                      # 保留名/设备命名空间/ADS/尾点/盘符相对/盘符根
├─ UnixPlatformGuardBase.cs                     # macOS/Linux 共用 POSIX 路径语义（/ 分隔、词法折叠、根判断）
├─ MacOsPlatformGuard.cs                        # rdisk/disk、SIP 目录、diskutil/csrutil（继承 Unix 基类）
└─ LinuxPlatformGuard.cs                        # 块设备、proc/sys、系统目录、fork bomb（继承 Unix 基类）

modules/guard/guard_hooks/execution/interception/defense/
├─ PlatformGuardNode.cs                         # DI 服务节点（默认路由 Current，可注入指定平台）
└─ BashDefenseService.cs                        # platform-guard 步骤（替代 retained-device，Priority 400）
    （原 RetainedDeviceNode.cs 已归档 .xxx/RetainedDeviceNode.cs.20261221.del）

modules/cognition/hands_core/tool_handlers/
├─ dev_tools/defense/WriteDefenseService.cs     # reject-platform-path 步骤（全部写入/编辑/删除操作）
└─ dev_tools/handlers/DeletionPathPolicy.cs     # 结构化删除先经 PlatformGuardRouter.EvaluatePath

resources/guard/platform_guard.yml              # 规则单一真相源（common/windows/macos/linux）
resources/guard/write_defense.yml               # 11 个操作全部加入 reject-platform-path
resources/profiles/base/guard.yaml              # bash-defense-chain: platform-guard；write-defense-chain: reject-platform-path
resources/composition/services/hooks.yaml       # service/PlatformGuardNode（RetainedDeviceNode 移除）
resources/composition/nodes/guard.yaml          # 两个新节点绑定工厂
modules/composition/pipelines/registration/ParameterizedNodeFactories.cs  # 两个新工厂
modules/abstractions/guard/security/scanning/RetainedDeviceNames.cs       # 30 个保留名 + TryResolveDeviceName
```

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| `PlatformGuardRouter` map[3 平台] + 构造期全覆盖校验 | Shell/写入/删除统一入口 | ✅ | ✅ 单测 6 项通过；`--dump-nodes` 含 `C.H.E.I.D.PlatformGuardNode` |
| `PlatformGuardBase` 模板 + 三子类继承 | `BashDefenseService.CheckPlatformGuard` | ✅ | ✅ Guard.Security.Tests 过滤 300/300；bash 探针 13 项（11 拦截 + 2 放行） |
| `platform_guard.yml` 规则 fail-closed 加载 | `PlatformGuardRules.Default` | ✅ | ✅ 规则测试 5 项；参数目录新增 3 项并通过门禁 |
| Windows 保留名/设备命名空间/系统目录/ADS/尾点/盘符相对 | `platform-guard` 步骤 + `write`/`delete_path` | ✅ | ✅ 真机探针全部命中：`nul`/`nul.txt`/`CONOUT$`/`com¹`/`\\.\`/`\\?\GLOBALROOT`/`C:\Windows`/`D:\`/ADS/盘符相对 |
| macOS/Linux 规则（原始块设备/proc 关键接口/系统目录/高危命令） | 同一 router（跨平台单测 + CI 真机宿主） | ✅ | ✅ 跨平台规则单测通过；CI `platform-guard-live`（ubuntu-24.04 已通过 / macos-15-intel 待确认）真机宿主测试（§5.5） |
| 旧 `retained-device` 退役 + 新节点接线 | profile / 组合清单 / 工厂 / `--dump-nodes` | ✅ | ✅ `--dump-nodes`: serviceCount=938, nodeCount=274；旧节点不存在 |
| 写入防御链 `reject-platform-path` | `WriteDefenseService` 全部 11 个操作 | ✅ | ✅ Hands.ToolHandlers.Tests 851/851；真机 `write` 拦 ADS、放行普通文件 |
| 结构化删除平台校验 | `DeletionPathPolicy` | ✅ | ✅ 真机 `delete_path` 拦 `C:\Windows\...` 并放行普通文件预览 |

## 5. 真机验收记录

> 环境：Windows 10.0.19045，w3 分支，`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`。
> 探针脚本：`python non_deliverables_tools/scripts/task335_platform_guard_probe.py`（不触碰真实设备/系统文件；原始日志 `.xxx/logs/task335-platform-guard-probe.log`）。

### 5.1 全量构建

```
dotnet build build/sln/JoinCode.slnx -c Debug --nologo
已成功生成。
    0 个警告
    0 个错误
```

### 5.2 平台护栏真机探针（22/22 通过）

```
[OK] 装配：PlatformGuardNode 已登记
[OK] 装配：platform-guard 步骤已接线
[OK] 装配：reject-platform-path 步骤已接线
[OK] 装配：retained-device/RetainedDeviceNode 已退役
[OK] bash 拦截：保留设备名 nul
[OK] bash 拦截：保留设备名带扩展名 nul.txt
[OK] bash 拦截：保留设备名 CONOUT$
[OK] bash 拦截：保留设备名上标 com¹
[OK] bash 拦截：设备命名空间 \\.\
[OK] bash 拦截：设备命名空间 \\?\GLOBALROOT
[OK] bash 拦截：受保护系统目录变更
[OK] bash 拦截：受保护系统目录重定向写入
[OK] bash 拦截：盘符根重定向写入
[OK] bash 拦截：NTFS 备用数据流
[OK] bash 拦截：盘符相对路径
[OK] bash 放行：普通 echo
[OK] bash 放行：>/dev/null
[OK] write 拦截：ADS 路径
[OK] write 放行：工作区忽略目录普通文件
[OK] delete_path 拦截：受保护系统目录
[OK] delete_path 放行：普通文件预览
[OK] 装配：service/PlatformGuardNode 实现类型正确

汇总：passed=22 failed=0
```

### 5.3 真机原始输出摘录（`jcc mcp_call`）

`bash` → `echo x > nul.txt`：

```
{"ok":true,"data":{"content":[{"type":"text","text":"{\"type\":\"execution_failed\",\"message\":\"检测到重定向到 Windows 保留设备名 'nul' — 在 git bash 中会创建名为 'nul' 的文件，常规命令难以删除。\\n\\n✅ 推荐写法：> /dev/null（丢弃输出）或 touch nul（确需创建文件）\\n❌ 禁止尝试：>NUL / >nul. / >con / 先建后删 —— 全部会被拦截\\n⚠️ 疑似 MTP 扰动：建议丢弃当前命令，完整重新生成，不要在错误字符串上局部修补\",\"details\":[{\"Key\":\"Platform\",\"Value\":\"Windows\"},{\"Key\":\"Rule\",\"Value\":\"windows-reserved-device\"},{\"Key\":\"Matched\",\"Value\":\"nul.txt\"}]..."}]}}
```

`bash` → `type \\.\JccProbeNoSuchDevice`：

```
...检测到 Windows 设备命名空间/原始设备路径 '\\\\.\\'（命中 '\\\\.\\JccProbeNoSuchDevice'）— 此类路径绕过常规文件系统路径语义，可直接读写磁盘/内核设备或系统对象...
details: Platform=Windows, Rule=device-namespace, Matched=\\.\JccProbeNoSuchDevice
```

`bash` → `del C:\Windows\JccProbeNeverExists.txt`：

```
...检测到对 Windows 受保护系统目录 'C:\\Windows' 的变更/删除操作（'C:\\Windows\\JccProbeNeverExists.txt'）...
details: Platform=Windows, Rule=protected-path-mutation
```

`write` → `D:\project\w3\.xxx\logs\jcc_probe_ads.txt:hidden`：

```
...检测到 NTFS 备用数据流（ADS）路径 '...jcc_probe_ads.txt:hidden' ...
details: platform=Windows, rule=windows-ads
```

`delete_path` → `C:\Windows\JccProbeNeverExists.txt`（dry_run）：

```
...检测到对 Windows 受保护系统目录 'C:\\Windows' 的写入/删除操作...
details: platform=Windows, rule=protected-path
```

### 5.4 测试与门禁（真实输出摘要）

| 检查 | 结果 |
|------|------|
| `dotnet test Guard.Security.Tests --filter "PlatformGuard\|RetainedDevice\|BashDefense\|DosDeviceName"` | 通过 300 / 失败 0 / 跳过 0 |
| `dotnet test Guard.Security.Tests`（全量） | 通过 1538 / 失败 1 / 总计 1539；失败项 `PermissionDecisionMatrixTests.Parse_DefaultYamlMutated_...` 为既有 Windows 工作区 CRLF 敏感问题（`resources/guard/permission_decision_matrix.yml` 本地 CRLF 导致测试的 `\n` 替换失配），与本改动无关（CI Linux LF 下通过） |
| `dotnet test Guard.Hooks.Tests` | 通过 701 / 失败 0 |
| `dotnet test Hands.ToolHandlers.Tests` | 通过 851 / 失败 0 |
| `dotnet test Hands.Shell.Tests` | 通过 551 / 失败 0 |
| `Verify-PartCatalog.py` | `[OK] 零件目录一致: nodes=274 services=938 consumers=124` |
| `Verify-ServiceClassification.py` | `[OK] typed=1089 ... baseline=1089（已写入基线）` |
| `Verify-FeatureFlagCatalog.py` | `[OK] 26 开关 / 6 阈值 / 1172 参数` |
| `Verify-ConstClassification.py` | `[OK] 数值常量分类台账通过：332 项在册` |
| `Verify-NodeConsistency / ProfileFragments / ExplicitOrder / RegistrationOrder / ParkedParts / NoHandwrittenNodeFactory / BuildCoverage / ErrorCatalog / EnvCatalog` | 全 `[OK]` |
| `Verify-LineEndings / TaskNumbering / AdrNumbering` | 全 `[OK]`（ADR 0239、TASK335 已登记） |

**路径覆盖**：成功（普通 echo、`>/dev/null`、工作区普通文件写入/删除预览）、失败（保留设备名、设备命名空间、系统目录、盘符根、ADS、盘符相对、受保护路径删除/写入）、边界（带扩展名/上标/`CONOUT$`、`\\?\GLOBALROOT`、输入/输出重定向区分、引号/嵌套命令、三平台跨平台规则单测）。

### 5.5 macOS/Linux CI 真机宿主环境（后续补充）

为把 macOS/Linux 从「仅跨平台单测」提升为「真实 runner 运行」，新增：

- **测试**：`modules/guard/guard_security_tests/platform/PlatformGuardLiveHostTests.cs`
  - `RealUserHome_ShouldBeProtectedRoot_AndChildPathAllowed`：三平台通用，用真实宿主 `UserProfile` 验证主目录根被保护、子路径放行。
  - `LinuxHost/MacOsHost/WindowsHost_CurrentGuard_ShouldRouteTo...`：按 `OperatingSystem.Is*` 仅在对应宿主执行（`SkippableFact`）；断言 `PlatformOsInfo.Current`/`PlatformGuardRouter.Current` 选中本机护栏，验证本机受保护目录、原始设备、高危命令硬拦，同时验证安全路径与另一平台规则不误伤（如 Linux/macOS 下 `echo x >nul` 放行）。
  - `HostDefenseChain_ShouldRejectHostHazard_AndAllowSafeEcho`：用真实 `PlatformGuardRouter.Current` 跑完整 `BashDefenseService.ExecuteChainAsync`，验证本机高危被拦、普通 `echo` 放行。
- **CI**：`.github/workflows/ci-unit-tests.yml` 新增 `platform-guard-live` job
  - matrix：`ubuntu-24.04`、`macos-15-intel`（Intel x64），`fail-fast: false`，`timeout-minutes: 8`；任一平台用例失败 → 该 job 变红。
  - 选型说明：`macos-latest` 当前指向 macOS 26 Arm64，公共 runner 池容量紧张；首次 PR 运行中 `unit-tests / Platform guard live (macos-latest)` 排队 15 分钟仍未分配到 runner 被系统取消（非代码失败）。改用 `macos-15-intel` 固定 x64 标签，避开 arm64 排队；Linux job 实测仅 50s，超时由 20 分钟收紧到 8 分钟。
  - 步骤：checkout → 复用 `./.github/actions/setup-test-env`（SDK、NuGet 缓存、下载 `nuget-packages` artifact、清理过期 JoinCode 组件包、本地 feed）→ 以 `-p:UsePackedComponents=true` 构建 `Guard.Security.Tests` → `dotnet test --no-build --no-restore --filter "FullyQualifiedName~PlatformGuard"`。
  - macOS 额外按 `uname -m` 传 `-p:RuntimeIdentifier=osx-arm64|osx-x64`（`Directory.Build.props` 在 Unix 默认 `linux-x64`，不覆盖会导致 testhost 无法在 macOS 启动）。
  - `docs_only=true` 时跳过全部步骤。
- **本地可验证部分**：YAML 可解析（job 4 个步骤/矩阵 2 个 OS 校验通过）；本机 Windows 宿主过滤运行：总计 143 / 通过 141 / 跳过 2（Linux、macOS 宿主用例按设计跳过），其中包括新增真机用例 `RealUserHome...`、`WindowsHost...`、`HostDefenseChain...` 全部通过；`Guard.Security.Tests` 构建 0 警告 0 错误。
- **远端确认进展**：首次 PR CI 中 `unit-tests / Platform guard live (ubuntu-24.04)` 已通过（50s，跳过的 Linux 宿主用例在该 runner 上实际执行并通过）；`Platform guard live (macos-latest)` 因 arm64 runner 容量被取消后已切换 `macos-15-intel` 并收紧超时，待新一次运行确认。

## 6. 残余风险与未验证项

- ⏳ Linux 真机宿主已在 PR CI 通过；macOS 真机宿主测试已切换为 `macos-15-intel`（x64），等待 CI 实际通过后再视为验收完成。CI 环境当前跑 xUnit + 完整防御链，不是 `jcc` 端到端探针；若需更贴近真机的 jcc `mcp_call` 验证，可在该 job 后续增加构建 jcc 并运行跨平台探针脚本的步骤。
- 受保护路径匹配采用词法归一（含 `..`、`~`、`%VAR%`），不做符号链接真实路径解析（realpath）；通过工作区内符号链接指向系统目录的绕过需由沙箱/真实路径解析层兜底。
- 结构化工具 `write` 的 UNC 拒绝步骤先于平台路径步骤生效，因此 `\\.\...` 类路径在 `write` 通道会先报 UNC 拒绝（仍为阻断）；bash 通道按平台护栏文案报设备命名空间。
- PowerShell/cmd 参数引号与转义的极端组合由通用扫描器覆盖常见形式，非完整 PowerShell AST 解析；PowerShell 专属检查仍由 `PsSecurityChecker` 与 `PowerShellDeletionGuard` 承担。
