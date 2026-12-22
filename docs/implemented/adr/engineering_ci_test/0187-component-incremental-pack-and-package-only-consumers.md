# 0187. 组件级增量打包 + 消费者只依赖包（成对决策）

> 根因：PR #1584（只改 CI，组件缓存命中）：build job 38s，Restore/Build/Pack 三步均 0.0s。daily #52（main 有模块改动，缓存未命中）：build job 237s。
> 触发条件：涉及「组件级增量打包 + 消费者只依赖包（成对决策）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口；目录地图与场景索引见该文件）
> 🔗 **上游**: [TASK045](../../../proposed/task/TASK045-分层CI实现任务.md)（分层 CI + NuGet 包）、[ADR 0185](0185-defense-in-depth-acceptance-method.md)（验收方式）

- 状态：accepted（2026-12-08 文档治理核对：CI 接线已上线）
- 日期：2026-12-06
- 决策者：项目负责人
- 适用范围：`.github/workflows/ci-build.yml`、`build/sln/JoinCode.Pack.slnx` 内全部可打包组件

## 背景

### 实测：真实代码 PR 的 9 分钟里，43% 是"组件缓存失效后重编整图"

PR #1584（只改 CI，组件缓存命中）：build job 38s，Restore/Build/Pack 三步均 0.0s。
daily #52（main 有模块改动，缓存未命中）：build job **237s**

| 步骤 | 耗时 |
|---|---|
| Restore | 18s |
| Build（source only，Pack.slnx） | **142.7s**，编出 **155 个项目** |
| Pack（158 包） | 19s |

该 job 位于 26 个测试 job 的上游（`needs: build`），所以真实代码 PR 墙钟 ≈ 9 分钟。

### 实测：缓存失效是"内容驱动"，key 不可能变聪明

`component-pkgs` 缓存里是一个整体：129 个 nupkg + 4 个 MockServer exe。任何 `.cs` 变化都可能改变任何一个包的内容，所以 key 必须覆盖全仓源码——key 放宽就是把过期包发给测试 job。

本机复现了这类事故：用当前源码 + 旧 `artifacts/nuget`（commit 9e1c0b1，落后 HEAD）构建 CLI（`-p:UsePackedComponents=true`），得到

```
error CS0117: "EnvSwitchRegistrar"未包含"Select"的定义  [Composition.csproj]
```

生成器（恒新）输出引用新 API，而缓存里的 `JoinCode.Abstractions.*` 是旧包（版本恒 1.0.0，无法靠版本号辨新旧）。这正是 `setup-test-env` 里 "Purge Stale JoinCode Component Packages" 那段补丁要压住的东西。

### 实测：单工程 pack 与全量 pack 产物等价

对同一份已编译产物：

| 方式 | 耗时 | nuspec | 目录结构 |
|---|---|---|---|
| 全量 `dotnet pack Pack.slnx` | 19s（129 包） | 基准 | 基准 |
| 单工程 `dotnet pack Clock.csproj --no-build` | **3.3s** | 逐字一致（仅 `commit` 字段随 HEAD 变化） | 仅 psdcp 元数据 guid 不同 |

结论：增量打包在**产物层面安全**，风险只剩"该重建的漏了"——必须靠内容哈希门禁兜住，不能靠版本号。

### 实测：开关已生效的部分，编译面 155 → 50

本机以 `-p:UsePackedComponents=true` 构建 CLI（当前 19 个引用中仅 4 个受开关控制）：编译项目数 **50**（全量路径 155）。

即：`UsePackedComponents` 这条架构是通的，但只覆盖约 1/4 的引用，剩下 15 个无条件引用仍把整个模块图拖进来。

## 决策

**两件事必须成对落地，单独做任何一半都拿不到收益。**

### 腿 A：组件级增量打包

1. `component-pkgs` 增加 `restore-keys: component-pkgs-${{ runner.os }}-`，未命中时拿到上一版 `artifacts/nuget` 作为基线
2. 新增判定脚本（`Resolve-AffectedComponents.py`，与接线改动同批入库），用**内容哈希清单**判定受影响集：
   - 每个项目的哈希 = 该项目目录下全部文件（排除 `bin/` `obj/` `.xxx/`）+ 全局构建输入
   - 全局输入 = `Directory.Build.props`、`Directory.Build.targets`、`global.json`、`nuget.config`、`JoinCode.Pack.slnx`、`resources/**`
   - 全局输入变化 → 受影响集 = 全部（退回今天的行为）
   - 判定粒度是**项目自身源码**，不需要传递闭包：每个 nupkg 只含自身 DLL + 依赖声明
3. Pack 只打受影响项目（全量 19s → 约 3s），未受影响沿用缓存包
4. 门禁：`verify` 模式断言清单覆盖全部已打包项目且哈希与当前源码一致、每个项目都有对应 nupkg 在盘上
5. 回退开关：`JCC_FORCE_FULL_PACK=true` 强制全量

### 腿 B：消费者只依赖包

把 `modules/**` 的 `ProjectReference` 统一改写成 `ProjectReference(源码)/PackageReference(打包)` 条件对，使 `UsePackedComponents=true` 时 CLI / Hub / MockServer / 测试工程不再从源码拉整图。

- 允许例外：`OutputItemType="Analyzer"` 的源生成器、`ReferenceOutputAssembly="false"` 的产物引用、目标确实不产包（`JoinCode.Engine`、`NativeTui.Host`、`Testing.Common` 等）、**应用入口工程（`OutputType=Exe/WinExe`）**、**包版本与 `$(JccComponentPackageVersion)` 不一致**
- 生成方式：`Convert-ComponentReferences.py` 机械改写（幂等）+ 门禁 `Verify-ComponentReferences.py`；**禁止手写 200 个条件 ItemGroup**（必然漂移）
- 包名唯一来源：`build/component-packages.json`（由真实 nupkg 名单生成，123 个可用作包依赖的组件）。不按 `AllowPack=true` 判定——声明产包不等于真产包（`PithosDB.Core` 声明产包但版本是 1.3.0，与统一版本属性不符），包名也不统一（`Structura` → `JoinCode.Structura`）

**实测改写面**：可改写 435 处 / 136 个文件；豁免 206 处（172 个源生成器、16 个无包目标、7 个应用入口工程、5 个显式 `IsPackable=false`、4 个版本不一致、2 个产物引用）。

#### 修正：第一轮 PR 全红（2026-12-07）

首轮改写把**应用入口工程**也当组件包引用了（`JoinCode.JoinCode` / `JoinCode.Hub` / `JoinCode.gh` / `JoinCode.rg` 共 7 处），PR 上 6 个 job 全红，报错统一为：

```
error NU1101: Unable to find package JoinCode.JoinCode.Engine
error NU1101: Unable to find package JoinCode.NativeTui.Host
```

根因有两条，都属"包不可消费"，与缓存无关：

1. **幻影依赖**：可打包工程（CLI）引用了不可打包工程（`IsPackable=false` 的 `Engine` / `NativeTui.Host`），NuGet 仍按默认 `PackageId` 把依赖写进 nuspec。这类包一旦被 `PackageReference` 消费，restore 必然 NU1101。该缺陷在本轮之前就存在，只是没人消费 CLI 包所以从未发作。
2. **应用工程的包不含可执行宿主**：`JoinCode.JoinCode.nupkg` 只有 `lib/net10.0/jcc.dll` + `runtimeconfig`，没有 apphost。E2E 是 **spawn `jcc.exe` 进程**跑的，改包引用即使 restore 通过，也会在运行期炸。

因此把规则收紧为：**`OutputType=Exe/WinExe` 的工程一律保留源码引用**；版本不一致的包也保留源码引用。收紧后 CLI 仍从源码构建（E2E 本来就显式 `dotnet build ... JoinCode.csproj`），但 CLI 自己的 19 个模块引用走包，编译面 16 个项目 / 36s（改前 65 个项目 / 130s）。

顺带修正了包名解析：早期实现按文件名剥 `.1.0.0`，把 1.3.0 的 `JoinCode.PithosDB.Core` 误判为不存在。现以 nuspec 的 `<id>`/`<version>` 为准。

**实测效果（本机，同一工程）**：

| 场景 | 编译项目数 | 耗时 |
|---|---|---|
| `Vault.Memdir.Tests` 源码路径 | 80 | 8.4s（obj 已热） |
| `Vault.Memdir.Tests` 打包路径 | **3** | 7.3s |
| CLI 源码路径 | 155 | 94.6s |
| CLI 打包路径（改写前，19 个引用仅 4 个受控） | 50 | 43.6s |
| CLI 打包路径（改写后） | **14** | 23.2s |

三条路径均 0 错误；源码路径经 `JoinCode.Pack.slnx` 全量编译回归通过。


## 放弃的备选

| 备选 | 为什么放弃 |
|---|---|
| 只加 `restore-keys` | 单独加无收益：Build 步骤仍全量（MockServer/CLI 要用源码重编），Pack 仍全量 |
| 缓存 `artifacts/bin` + `obj` 做 MSBuild 增量 | 新 checkout 给所有源码新 mtime，MSBuild 判定全部过期；靠 touch 伪造时间戳能骗过 up-to-date 检查，但那等于用"看起来新"替代"确实新"，是假绿温床 |
| 只做腿 A | 天花板 19s，且引入清单维护成本，不划算 |
| 只做腿 B | Build 仍要全量（打 129 个包必须编 129 个项目），测试 job 受益但 build job 不受益 |
| 放宽缓存 key | 直接把过期包发给测试 job，等价于本 ADR 背景里那个 CS0117 |

## 回退

- 环境变量 / workflow input `JCC_FORCE_FULL_PACK=true` → 完全退回今天的全量 build + pack
- 腿 B 的改写是幂等的、可脚本反向还原

## 验收

1. 同一 commit 下，"全量 pack" 与 "缓存 + 增量 pack" 产出的 nupkg 集合，nuspec 与 DLL 逐一一致
2. 代码 PR 实测：build job 从 237s 降到 60s 量级，PR 墙钟 9m → 6~7m
3. 门禁能捕获人为制造的"该重建未重建"（改一个模块源码、删除清单对应项 → verify 必须红）
4. 测试 job 编译面下降（日志中 `-> ` 行数）且全绿

## 实施进度（2026-12-07）

| 腿 | 状态 | 证据 |
|---|---|---|
| 腿 B：消费者只依赖包 | ✅ 已落地并全绿 | PR #888，CI run 1589 共 27 个 job 全 success |
| 腿 A：组件级增量打包 | ⬜ 未开始（**卡在版本寻址**，见下） | build job 仍全量 pack 129 个组件 |

**腿 A 的前置阻塞（2026-12-07 补记）**：增量打包必须先能回答"这个 nupkg 是不是当前源码的产物"。
组件包版本恒 `1.0.0`，同版本号下旧包与新包不可区分，缓存里的旧包会被 restore 当成新包用——本地已实测复现
（配旧 `artifacts/nuget` 编 CLI 报 `CS0117: EnvSwitchRegistrar 未包含 Select 的定义`）。
因此腿 A 的前置是把版本改成**内容寻址**：`1.0.0-<该组件源码+依赖版本的内容哈希>`。这样未改动组件版本不变
（缓存可复用）、改动组件版本必变（旧包不可能被误用），顺带能拆掉 `setup-test-env` 里那段
`Remove-Item -Recurse` 的 purge 补丁。判定逻辑（按 git diff 求受影响工程 + 源码闭包 + 全局文件强制全量）已本地验证可行，
但脚本**暂不入库**：它没有任何调用点，入库即成为死代码（本轮 CI 改造 PR 已按此原则剔除）。
接线前必须先落地版本寻址，届时再连同 workflow 改动一起提交。

**腿 B 实测（CI run 1589，组件缓存未命中的真实代码 PR）**：

| 步骤 | 改前 | 改后 |
|---|---|---|
| E2E Mock A/C 的 `Build E2E test assembly` | 99~135s（65 个项目） | **56~61s**（16 个项目） |
| `Unit - storage` 的 `Test - storage`（编译+跑测） | 133s（其中 112.5s 是 5 次 MSBuild） | **38s** |
| `Unit - apps-tools` | 198s（restore 即 NU1101） | **82s** |
| job 机时合计 | 59.4m | **49.1m** |

墙钟 482s（8.0m）——这一轮组件缓存未命中，`build / Build` 仍要先全量编 129 个组件才能打包（腿 A 未做）。当前关键路径已从"编译"转为"E2E 测试执行"：E2E 各分片 210s 里只有约 57s 是编译，其余在跑用例。下一个瓶颈是 `build / Contract Compile (all implementers)` 244s。

**新增的三条不可改写规则（已写进脚本与门禁豁免）**：

- 应用入口工程（`OutputType=Exe/WinExe`）不改包引用：包里没有 apphost，E2E spawn `jcc.exe` 会炸
- 带 `Aliases=` 的引用不改：`PackageReference` 无法承载 extern alias（`Composition.Tests` 的 `extern alias composition` 直接 CS0430）
- 包版本与 `$(JccComponentPackageVersion)` 不一致的不改（`JoinCode.PithosDB.Core` 是 1.3.0）

## 落地记录：腿 A 接线（2026-12-08）

### 推翻「前置必须内容寻址版本」

上文 2026-12-07 的补记把「组件包版本恒 1.0.0」当成腿 A 的硬前置。**这个结论是错的**：
它把「新旧包不可区分」当成了版本号问题，实际是**基线选错**。

- 当时的判定是 `git diff base..head`，隐含假设「缓存里的包 == base 的产物」。
- 但 `component-pkgs` 缓存由 `restore-keys` 拿到**上一版**，可能落后 base 若干个 commit。
  本机实测：PR 只改 `modules/tools/gh/`，缓存里的 `JoinCode.Abstractions.Primitives.Tools`
  还是迁移前的（不含 `TrashDirectoryCatalog`），于是
  `GitHubToolHandlers.P4.cs(942,106): error CS0103: 当前上下文中不存在名称"TrashDirectoryCatalog"`
  —— 与背景里那次 CS0117 同一形态，只不过这次是 **CI 自己会犯**。

改用「缓存里那份内容哈希清单」当基线后，版本号不必动：

    受影响集 = { 组件 : hash(当前源码) != hash(缓存清单) }

配套性由清单保证（清单与 nupkg 同一次 cache save/restore，天然配套），不再依赖版本号区分新旧。
代价是多一条不变式：`artifacts/ci/component-hashes.json` 必须与 `artifacts/nuget` 在同一个
cache 条目里，任何一半单独复制都会退化成假绿。

### 判定规则（最终版）

| 项 | 规则 |
|---|---|
| 基线 | `artifacts/ci/component-hashes.json`（缓存里那份），不是 `git diff` |
| 无清单 | 全量（首次运行 / 缓存被清） |
| `__global__` 指纹变化 | 全量 —— `Directory.Build.*`、`Directory.Packages.props`、`global.json`、`nuget.config`、`build/**`、`resources/**`、`modules/generators/**` |
| 单工程目录指纹变化 | 该工程受影响 |
| **编译集** | 受影响工程 ∪ **反向闭包**（谁引用我） |
| 正向依赖 | 不编 —— packed 模式下从 nupkg 解析（腿 B） |
| 受影响 ≥20 或编译集 ≥107 | 全量 |
| 回退开关 | `JCC_FORCE_FULL_PACK=true`（repo variable）立刻退回旧行为 |

**反向闭包不是优化项，是正确性项**：A 的公共签名变了而 C 只换包不重编，C 的 DLL 仍按旧 A 编译，
编译期全绿、运行期 `MissingMethodException`。这是「该重建的漏了」唯一能发作的形态，
所以解析 `csproj` 时**不区分条件引用对的两支**，源码边与包边都算 —— 宁可多算。

### 为什么 `Purge Stale JoinCode Component Packages` 不能删

版本号仍是 1.0.0，`.nuget/packages` 里可能残留**上一次解压出来的旧包目录**（同版本号，
NuGet 认为已安装，不会从 local-feed 重新解压）。本机实测：不清缓存时增量路径必红 CS0103，
清掉 `joincode.*` 后同一条命令 0 错通过。所以 purge 补丁在腿 A 落地后依然必需
——内容寻址版本才能拆掉它，本次没做。

### 实测（本机，同一工作区）

| 路径 | 命令 | 耗时 |
|---|---|---|
| 全量基线 | `dotnet build Pack.slnx -m:1` + `pack` | 95s + 20s（129 包） |
| 增量（改 1 个组件） | 判定 + restore + `build compile-set.slnx` + pack | 2.1s + 3s + **10.5s** + 3s |

增量编译集 = `modules/tools/gh/gh.csproj` + `modules/apps/cli/JoinCode.csproj`（反向引用方），
共 2/147。产物 `artifacts/bin/JoinCode/Debug/net10.0/jcc.exe` 真机启动：`--version` 正常、
`gh pr view 903 --json mergedAt` 返回正确合并信息、`artifacts/nuget` 包数仍为 129（未漏包）。

CI 预期：`build` 的编译段 141s → 约 25~40s（Linux 4 核，`-m` 并行）。

### 新增门禁

- `static-gates` 里 `Resolve-AffectedComponents.py --verify`：断言引用图非空（slnx 解析退化会红）、
  反向闭包包含直接引用方、全局输入变化触发全量、无清单触发全量。
  **判太窄 = 假绿且无其它信号**，只能靠这道闸守。
- `Assert component package inventory is complete`：pack 后断言 `artifacts/nuget` ≥120 个 nupkg
  ——增量路径最大的风险不是编错而是漏包（下游 NU1101，十分钟后才炸）。

### CI 上接线踩的三个坑（都有 run id，别再重复走）

内联 bash 的三个陷阱，本质是同一条：**这三步的属性必须逐步完全一致**，
因为 `restore` 生成的 assets 决定 `build` 走源码引用还是 PackageReference。

| # | 症状 | run | 根因 |
|---|---|---|---|
| 1 | 判定 `incremental`、日志「增量编译 2 个工程」，Build 仍 111s 在编 `Structura`/`BclBridge` | 47880042018 | `Restore` 没传 `-p:UsePackedComponents=true` → assets 按源码模式锁定，Build 再传也不改判 |
| 2 | `NU1101: Unable to find package JoinCode.Structura`（源只有 nuget.org） | 47884885941 | build job 不走 `setup-test-env`，`nuget.config` 里没有 local-feed；packed 模式要 `artifacts/nuget` 的组件包 |
| 3 | `NETSDK1004: Assets file artifacts/obj/Structura/project.assets.json not found` | 47886079162 | `Build` 没传 packed → Restore 只还原 2 个工程，Build 按源码求值拉进 35 个依赖 |

**修法是把三步抽成一个脚本**（`non_deliverables_tools/scripts/ci-pack-components.sh`），
CI 与本地跑同一条命令 —— 之前两次根因都是「本地验证时我手动传了属性、CI 脚本里漏传」，
代价是两轮 CI（各 7 分钟）。脚本还承担责任：local-feed 用**相对路径** `artifacts/nuget`
（本地与 CI 解析一致，试过 `--source` 传绝对 URL，MSYS 会把 `https://` 转成相对路径写进
assets，`build --no-restore` 时 NU1301）、以及 nupkg ≥120 的漏包断言。

### CI 实测（run 47887281048，Linux 4 核 `-m` 并行）

判定：`上一版清单 148 条（当前 148 条）` → `模式: incremental —— 1 个工程内容变化；
反向引用方 1 个 → 编译集 2/147`。

| 步骤 | 全量（run 47878124745） | 增量（run 47887281048） |
|---|---|---|
| build job 总时长 | 216s | **116s** |
| restore + build + pack | 21 + 138 + 18 = 177s | **52s**（三步合计一个 step） |
| `artifacts/nuget` 包数 | 129 | 129（未漏包） |

所有 `needs: build` 的 job 一并提前（build 是关键路径头）。

## 落地记录：腿 A 第二轮收紧（2026-12-08）

第一轮接线后 build 段的墙钟仍在 100~183s 之间摆动，排查 run 48051032333（PR #910）后定位到
**两个"判得太宽"的口子**——它们让「只改了一点点」的 PR 退化成全量 147 工程重编。

### 口子一：`resources/**` 被整体当全局输入

旧 `GLOBAL_INPUT_DIRS = ("build", "resources", "modules/generators")`，理由写的是
"源生成器输入"。但实测：

- 229 个 resources 文件里 **213 个**是被具体 csproj 用 `EmbeddedResource` / `AdditionalFiles`
  **显式声明**的；
- 本仓 `Directory.Build.props` 里**没有** resources 级通配（只有一条 lock baseline 的
  `AdditionalFiles`）；
- 所有源码生成器一律走 `AdditionalTextsProvider` / `context.Options.AdditionalFiles`，
  **没有任何一处读硬编码路径**（`grep -rn "resources" modules/generators/*.cs` 命中的全是注释与诊断文案）。

既然归属是显式的，就按归属计入组件指纹：改哪个资源只动哪个组件。
剩下 16 个未被 Pack 工程引用的文件（`tools/policies/*.yaml` 被不在 Pack.slnx 里的分组 exe 引用、
两个 README、`honesty/checklist.yaml`、`group_map.yaml`、`manual-services.yaml`）
**不进入任何组件包**，变化不需要重编，只在诊断里列出来供人核对。

`build/**` 同理收窄成 `build/sln/*.slnx` + `build/component-packages.json`（工程/组件清单），
改 `build.ps1` 这类本地脚本不再触发全量。

### 口子二：反向闭包不分青红皂白

反向闭包的唯一理由是**公共签名漂移**（A 的签名变了而 C 不重编 → 运行期 MissingMethodException）。
但**嵌入资源不产生 IL 签名**：改 `resources/prompts/templates/*.yml` 只会改 A 自己程序集里的
资源流，A 的公开类型/方法一个都没动，C 完全没有重编的必要。

所以工程指纹拆成四份，按「是否可能改签名」分级：

| 指纹 | 覆盖 | 变化时 |
|------|------|--------|
| `c` 代码 | 工程目录内 `*.cs` / `*.csproj` | 加反向闭包 |
| `a` 生成器输入 | `AdditionalFiles` 声明的 `resources/**` | 加反向闭包 |
| `e` 嵌入资源 | `EmbeddedResource` 声明的 `resources/**` + 工程目录内其它文件 | **只重编自己** |
| `h` 聚合 | 上述三者 | 判定「是否受影响」 |

`AdditionalFiles` 仍算签名风险：生成器拿它当输入，可能据此生成**公开成员**
（`NodeBindingGenerator` 从 `composition/nodes/*.yaml` 生成节点目录类）。

### 新增：`reuse` 模式（0 编译）

清单、全局输入、Pack 外被引用工程三者**全一致**时，缓存里的 nupkg 与 exe 就是这版源码的产物，
任何编译都是纯浪费（实测这一段 134s）。此时 `ci-pack-components.sh reuse` 直接返回。

正确性前提是「产物输入全在监控面内」——Pack.slnx 已含 `JoinCode` / `Engine` / `Hub` / `Sdk` /
6 个 MockServer，所以 `artifacts/bin` 的每个 exe 都由监控面内的工程产出。唯一的缺口是
**Pack 工程引用了、但本身不在 Pack.slnx 里的工程**（实测 2 个：`modules/tools/github_client`
的 `GitHubClient.csproj` 引用未按 ADR 0187 腿 B 成对声明、以及一个 generator 已在全局输入内），
它们的源码会被编进 Pack 产物却不被监控。处理方式：单列 `__externals__` 指纹，
**变化即全量**（算不出可信编译集，宁可多编）。

### 场景实测（本机，`--verify` 之外逐条真改文件跑判定）

| 改动 | 判定 | 编译集 | 旧行为 |
|---|---|---|---|
| 无改动 | `reuse` | 0 | full 147 |
| 改 `resources/prompts/dtot/*.yml`（嵌入资源） | `incremental` | **1** | full 147 |
| 改 `resources/guard/security_patterns.yml`（嵌入资源） | `incremental` | **1** | full 147 |
| 改 `resources/composition/nodes/*.yaml`（生成器输入） | `incremental` | 3（含反向闭包） | full 147 |
| 改一个 `.cs` | `incremental` | 4（含反向闭包） | 保持 |
| 改 `modules/generators/**` | `full` | 147 | 保持（正确） |
| 改 `build/build.ps1` | `reuse` | 0 | full 147 |
| 改 `modules/tools/github_client/*.cs` | `full` | 147 | 此前**漏判**（不重编，假绿） |

最后一行是这次顺带补掉的一个真实缺陷：`GitHubClient` 的源码变化此前**完全不进监控**，
因为它不在 Pack.slnx 而旧版只监控 Pack 工程目录。

### 门禁加强（`static-gates` 的 `--verify`）

| 断言 | 守的是什么 |
|---|---|
| resources 归属 ≥180 个 | 通配模式解析退化（比如只认字面量路径、漏 `**` 语义）会让大量资源变成"未归属"→ 改了不重编 → 假绿 |
| 清单全一致 → 必须是 `reuse` | 防止有人把"无变化"重新判成 full，白白丢掉 134s 的复用 |
| 全局输入变化 → full | 原有 |
| Pack 外被引用工程变化 → full | reuse 的正确性前提；漏了这条 reuse 会假绿 |
| 代码变化 → 编译集含全部直接引用方 | 原有，防止反向闭包退化 |
| 纯嵌入资源变化 → 编译集**恰好只含自己** | 新收益点，同时防"分级"退化成"一律不扩闭包" |
| `AdditionalFiles` 变化 → 必须仍拉引用方 | 防止分级被误用到生成器输入上 |

### 对总墙钟的影响

run 48051032333 的 385s 里，`build / Build` 占 183s（其中 `Build and pack components` 134s），
是**唯一在关键路径头**的单点（23 个 job 全等它）。

- 改 `resources` / 本地脚本 / 纯测试代码的 PR：build 段 134s → **0.4s**（reuse）或 ~10s（单组件增量）
- 改 `generators` / `Directory.Build.*` / slnx 的 PR：仍是 full（这是正确行为，无法优化）
- 改普通 `.cs` 的 PR：保持第一轮的 ~52s

下一步（未做，需改分支保护里 30 个必需检查名）：合并测试域以减少 job 数，消除 build 结束后
53~62s 的排队；以及按实测 TRX 重排 e2e 四片（当前 A136/B184/C166/D144s，最重片压着墙钟）。

### CI 实测（run 48059591291，PR #911，reuse 路径）

同一份代码，只差一个注释提交，build 判定从 `full` 变成 `reuse`：

| 步骤 | full（run 48058066303） | reuse（run 48059591291） |
|---|---|---|
| `build / Build` 总时长 | 183s | **61s** |
| `Build and pack components` | 134s | **0.4s** |
| run 墙钟（created → updated） | 385s（6m25s） | **289s（4m49s）** |

61s 的构成：checkout 5 + cache 23 + purge 2 + resolve 1 + reuse 0.4 + 上传 artifact 12 + post 5
+ job 收尾。**上传 artifact 的 12s 已经是这一段最大项**——因为下游 20 多个 job 都要下载，
不能省。

注意 run 48058066303 走 full 是**预期的一次性成本**：`SCHEMA` 从 1 升到 2，
旧清单被判为「不可用」，主动退回全量。此后每次 run 都会写回 schema 2 清单。

### 新瓶颈：build 之后 45~59s 的排队

reuse 把 build 压到 61s 之后，「26 个 job 抢 20 个并发槽」变成主要矛盾：

| job | 启动时刻（相对 detect） | 排队 |
|---|---|---|
| 大部分 job | 74s | 0 |
| `Unit - gui-host`（windows） | 119s | 45s |
| `E2E - Mock Server D` | 133s | 59s |

实测总墙钟 289s 里，最后一段基本就是「排队 + 一个 shard 的执行」。

### 排队问题：实测否掉了「合并测试域」这条路

第一反应是把 11 个 unit 域合成 4 个（每个内部并发跑多个域的工程），让 build 后的 job 数
从 26 降到 20、正好填满槽位。**实测不成立**，因为测试工程的编译**不能并发**：

```
dotnet build（4 路并发，packed 模式，清空 4 个测试工程的 obj 后）
→ error MSB4018: GenerateDepsFile.WriteDepsFile
  [test/unit/testing.common/Testing.Common.csproj]
```

`Testing.Common` 是多个测试工程共享的 ProjectReference，**它不在 Pack.slnx 里、走源码引用**，
所以 packed 模式并不会把它换成 nupkg —— 4 个并发进程同时写它的 `deps.json`，文件锁。

于是「合并域」的代价是 build 从「各域并行」变成「各域串行求和」：abstractions-core 的
6 个工程串行 build 已占 79s，再叠 3 个域就是 150s+，比现在最慢的 126s 还长。
**减 job 数省下的 59s 排队，会以 40s+ 的编译时间还回去，净亏。**

（`ci-test-shards.sh` 的 `build` 模式注释里本来就写着「仅用于项目之间无共享依赖的场景」，
只是当时没人把这条约束和「合并测试域」联系起来。现在有具体报错与工程名，不用再试一次。）

所以排队只能靠**提高并发槽位**（GitHub 计划的并发上限，当前 20），这条路不动 job 结构、
也不动分支保护。若将来要合并域，前置条件是先把 `Testing.Common` 也纳入组件包，
让它走 nupkg 而不是源码引用 —— 那是一次独立的结构调整。

## 修正（2026-12-12）：签名风险变化不再「把引用方一起编」，直接全量

前面「编译集 = 受影响 ∪ 反向闭包」这条规则**在 packed 模式下不成立**，实测被 PR #989 打红。

`UsePackedComponents=true` 时引用走 `PackageReference`，而组件包版本恒 `1.0.0`：restore 在编译
开始前就把旧包锁进 assets，本阶段新编出来的程序集还没打包。于是「被引用方 + 引用方」放进同一个
编译集时，引用方实际按**旧签名**编译：

- 用到新成员 → 假红。实测 `Slash` 报 `CS1061: IHookConfigurationManager 不含 GetLoadDiagnostics`，
  而该接口就在同一编译集里（`Guard.Hooks`）刚被改过。
- 没用到新成员 → 更糟，假绿：打包出去的引用方仍是旧 DLL，运行期 `MissingMethodException`。

两阶段打包（编 → 打 → 清 `.nuget` 里同版本包 → 再 restore → 再编引用方）能保住增量，但要在
中途做包淘汰，与上面「Purge Stale … 不能删」同一根因，脆弱。

改判：

| 变化类别 | 判定 |
|---|---|
| `e` 嵌入资源（`EmbeddedResource`） | 仍 `incremental`，只重编自己 —— 「改一句提示词不付编译税」的收益保留 |
| `c` 代码 / `a` 生成器输入，**有**引用方 | **全量**（代价 ≈90s，换缓存内容 == 这版源码） |
| `c` 代码，**无**引用方（叶组件） | 仍 `incremental`，只编自己 |

`Resolve-AffectedComponents.py --verify` 的断言 7 / 7b / 9 已按此改写（原断言 7 断言「代码变化必须
incremental 且带引用方」，正是这条错规则）。要恢复真正的增量，前置条件是把组件包改成
内容寻址版本，见上一节末尾。
