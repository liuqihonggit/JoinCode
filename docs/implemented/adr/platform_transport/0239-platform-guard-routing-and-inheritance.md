# 0239. 全平台护栏路由与继承体系（map[sys, 护栏]）

> 根因：原护栏是「Windows 中心 + 单点补丁」形态，存在三类结构性问题。
> 触发条件：涉及「全平台护栏路由与继承体系（map[sys, 护栏]）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）

- 状态：accepted（2026-12-21 实现；真机验收与平台问题收集见 [TASK335](../../task/TASK335-全平台护栏路由与继承重构.md)）
- 日期：2026-12-21
- 上游：[ADR 0012](../architecture/0012-robocopy-mir-danger-command-interception.md)、[ADR 0113](../data_core_selection/0113-mtp-perturbation-bash-defense.md)、[ADR 0228](../security_concurrency/0228-deletion-guard-policy-chain-and-yaml-rules.md)
- 影响面：`Guard.Security` 新增 `Core.Security.Platform` 子树、`Guard.Hooks` 的 `PlatformGuardNode` 与 `BashDefenseService`、`Hands.Core` 的 `WriteDefenseService` 与 `DeletionPathPolicy`、`resources/guard/platform_guard.yml`、`write_defense.yml`、profile `guard.yaml`、组合清单 `hooks.yaml` / `nodes/guard.yaml`

## 1. 背景

原护栏是「Windows 中心 + 单点补丁」形态，存在三类结构性问题：

1. **平台错配**：`RetainedDeviceNode`（只认 `>nul` 等重定向）与 `PathValidationData` 的 `C:\Windows` 静态前缀在所有平台统一生效；macOS/Linux 的原始块设备、`/proc` 关键接口、`/proc/sysrq-trigger`、`diskutil eraseDisk`、`csrutil disable`、fork bomb 等没有任何硬护栏。
2. **Windows 符号覆盖不全**：只拦「重定向 + 22 个保留名」，漏掉 `CONOUT$`/`CONIN$`、上标 `COM¹²³`/`LPT¹²³`、带扩展名/冒号/尾部空格的变体、引号包裹或子目录中的设备名、`\\.\PhysicalDrive0`、`\\?\GLOBALROOT`、`\Device\`、`\??\` 等设备命名空间，以及任意盘符根（旧表只登记 `C:\`）、NTFS ADS、尾部点/空格、盘符相对路径。
3. **散落与重复**：符号匹配逻辑分布在 Node/分类器/删除策略/写入策略中，新增平台或新增符号时需要多处改代码，容易漏接线或形成第二份真相。

## 2. 平台问题收集（设计输入）

| 平台 | 高危面（本体系必须硬拦截） |
|------|----------------------------|
| Windows | 保留设备名全变体（`nul`/`con`/`prn`/`aux`/`com1-9`/`lpt1-9` + 上标 `¹²³` + `CONIN$`/`CONOUT$`，含扩展名/冒号/尾点/引号/子目录）；设备命名空间 `\\.\`、`\??\`、`\Device\`、`\DosDevices\`、`\\?\GLOBALROOT`、`\\?\Volume{`、`\\?\UNC\`、`\\?\PIPE\`；任意盘符根 `X:\`/`X:\*`；`%SystemRoot%`/`%ProgramFiles%`/`%ProgramData%` 等系统目录的变更与重定向写入；SAM/SYSTEM/SECURITY 注册表 hive 任何访问；NTFS ADS（`file:stream`）、段尾点/空格、盘符相对 `C:foo`；`format`/`diskpart`/`bcdedit /delete`/`vssadmin delete shadows`/`wbadmin delete`/`cipher /w`。 |
| macOS | 原始块设备 `/dev/disk*`、`/dev/rdisk*` 任何读写；SIP 保护目录 `/System`、`/bin`、`/sbin`、`/usr`（`/usr/local` 例外）、`/etc`、`/private/etc`、`/var`、`/Library`、`/Applications` 的变更/写入；根 `/` 与 `/*`；`diskutil eraseDisk/eraseVolume/zeroDisk/randomDisk/secureErase/partitionDisk/reformat`、`diskutil apfs delete*`、`csrutil disable`、`spctl --master-disable`；fork bomb、`--no-preserve-root`。 |
| Linux | 原始块/裸内存设备 `/dev/sd*`、`/dev/hd*`、`/dev/vd*`、`/dev/xvd*`、`/dev/nvme*`、`/dev/mmcblk*`、`/dev/loop*`、`/dev/md*`、`/dev/dm-*`、`/dev/mapper/*`、`/dev/disk/*`、`/dev/mem|kmem|port` 任何读写；关键 proc 文件 `/proc/sysrq-trigger`、`/proc/kcore`、`/proc/kmsg`、`/proc/*/mem` 任何访问；`/bin`、`/boot`、`/dev`、`/etc`、`/lib*`、`/proc`、`/root`、`/sbin`、`/sys`、`/usr`（`/usr/local` 例外）、`/var`（`/var/tmp` 例外）变更/写入；根 `/`/`/*`；fork bomb、`--no-preserve-root`、`kill -9 -1`、`mkfs*`/`wipefs` 针对 `/dev`。 |
| 三平台共性 | 变更类命令识别（`rm`/`del`/`Remove-Item`/`dd`/`chmod`/`tee`…）统一供「受保护路径只在变更或输出重定向时拒绝」使用；命令分割、引号处理、嵌套解释器（`cmd /c`、`powershell -Command`、`bash -c`）递归扫描；正则超时 fail-closed；输入重定向（`<`）不当作写入。 |

## 3. 决策

- **D1 — 路由表 `map[PlatformOs, IPlatformGuard]` 是唯一入口。**
  `PlatformOs`（`windows`/`macos`/`linux`）为键，`PlatformGuardRouter.Guards` 为 FrozenDictionary 路由表；构造期校验枚举每个值都有实现（缺一项直接抛错）。消费方只调用 `PlatformGuardRouter.Current` / `For(os)` / `Evaluate` / `EvaluatePath`，禁止各自 `new` 平台护栏或写平台 if/else。
- **D2 — 继承模式：共用模板在基类，平台差异在子类。**
  `PlatformGuardBase`（partial 三文件：主模板、路径归一、命令匹配）固定判定顺序：保留设备名 → 设备命名空间 → 原始设备 → 关键系统文件 → 受保护路径/根 → 高危命令 → 平台特有钩子；共享扫描（`PlatformCommandScan`）、路径归一、边界比较、规则匹配、诊断构造都在基类。`WindowsPlatformGuard` 与 `UnixPlatformGuardBase → MacOsPlatformGuard / LinuxPlatformGuard`（Unix 系中间基类收敛 POSIX 路径语法，macOS/Linux 只声明平台枚举）构成继承树；平台规则段、路径语法（Windows 盘符/反斜杠/`%VAR%`/尾点语义；Unix 词法折叠/`~`/`$HOME`）与特有钩子（Windows 的 ADS、尾部点空格、盘符相对）分层落位。根/通配符判断与路径分隔符是抽象成员，三平台各自显式实现。
- **D3 — 规则数据单一真相源 `resources/guard/platform_guard.yml`。**
  `PlatformGuardRules` 内嵌加载并严格校验（version、未知键、空表、非法正则 fail-closed；正则超时来自参数目录 `PlatformGuardRules.RegexTimeoutMs`，嵌套深度/预览长度来自参数目录）。Windows 保留设备名唯一数据源仍是 `RetainedDeviceNames`（扩为 30 个并新增 `TryResolveDeviceName` 解析扩展名/冒号/尾部空格），不在 YAML 重复维护。
- **D4 — 全链路接线，旧单点步骤退役。**
  - Bash 防御链：`retained-device` 步骤退役（`RetainedDeviceNode` 归档到 `.xxx/`），替换为 `platform-guard`（`PlatformGuardNode`，优先级 400 不变）；profile `bash-defense-chain`、组合清单 `hooks.yaml`、节点绑定 `nodes/guard.yaml`、工厂 `BashPlatformGuardStepNodeFactory` 同步，`--dump-nodes` 可核对。
  - 写入防御链：新增 `reject-platform-path`（`WriteDefenseService.RejectPlatformPath`，优先级 1050，紧跟 `reject-unc-path`）并进入 `write_defense.yml` 全部操作；工厂与节点绑定同步。
  - 结构化删除：`DeletionPathPolicy` 先走 `PlatformGuardRouter.EvaluatePath`。
  - 诊断沿用「拦截即引导」（ADR 0233）：保留设备名保留 JCC9005 与历史文案，其余统一 JCC9013，携带 Platform/Rule/Matched 详情与可操作建议。
- **D5 — 变更语义与安全边界。**
  关键文件/原始设备/设备命名空间任何访问都拒绝；受保护系统目录只在「变更类命令 + 命中」或「输出重定向目标命中」时拒绝（只读 `cat /etc/hosts`、`dir C:\Windows` 放行）；`/dev/null` 等安全设备与 `/usr/local`、`/var/tmp` 等显式例外；`touch nul` 按 ADR 0012 保持放行（仅重定向/写入目标拦保留设备名）。正则超时按命中处理（fail-closed）。

## 4. 替代方案（已拒绝）

| 方案 | 拒绝原因 |
|---|---|
| 继续在 `RetainedDeviceNode` 里堆 Windows 特判 | 平台错配不解决、macOS/Linux 仍裸奔、符号清单继续散落 |
| 只加数据表、不做平台路由与继承 | 同一命令在 macOS/Linux 会误用 Windows 保留名规则（如 `>nul` 误拦），且各消费方仍需按 OS 分支 |
| 每种平台各自实现完整检查类（无基类） | 命令扫描、路径归一、重定向抽取、诊断构造重复三份，后续新增规则必然漂移 |
| 对受保护目录的只读访问也一票拒绝 | `cat /etc/hosts`、`dir C:\Windows` 属正常排障，误伤会让用户关闭防护 |
| 保留旧 `retained-device` 步骤并行运行 | 两条链并存产生重复拒绝与口径分叉，违背「不能有没接线的地方」 |

## 5. 验收判据

- [x] 路由表覆盖全部平台枚举、按平台返回对应子类、未知枚举 fail-closed（`PlatformGuardRouterTests`）。
- [x] 三平台规则单测（保留名变体/设备命名空间/盘符根/系统目录/ADS/尾点/盘符相对/原始块设备/proc 关键接口/高危命令/安全例外/跨平台不误伤）。
- [x] 全量构建 0 警告 0 错误；`--dump-nodes` 出现 `PlatformGuardNode`、`platform-guard`、`reject-platform-path`，`retained-device`/`RetainedDeviceNode` 消失。
- [x] 真机探针（Windows）：22/22 通过，覆盖 bash / write / delete_path 三通道及放行路径（详见 TASK335 §5）。
- [x] 受影响测试项目：Guard.Hooks.Tests 701、Hands.ToolHandlers.Tests 851、Hands.Shell.Tests 551 全通过；Guard.Security.Tests 新增/相关过滤 300 通过（全量 1538/1539，唯一失败为既有的 CRLF 敏感测试，与本改动无关）。
- [x] 平台护栏真机宿主测试 `PlatformGuardLiveHostTests`（真实宿主路由器选中本机护栏、本机高危拦截、安全路径放行、完整 BashDefense 链）+ CI job `platform-guard-live`（`ubuntu-24.04` / `macos-15-intel` 矩阵，超时 8 分钟，packed 组件 + macOS 宿主 RID 覆盖）；本地 Windows 宿主过滤运行 143 项（141 通过 / 2 跳过：Linux、macOS 用例仅在对应 runner 执行），YAML 解析与本机构建 0 警告 0 错误。
- [ ] macOS/Linux GitHub CI 实际执行结果（`Platform guard live (ubuntu-24.04)` 已通过；macOS 改用 `macos-15-intel` 后待确认，见 TASK335 §5.5、§6）。
