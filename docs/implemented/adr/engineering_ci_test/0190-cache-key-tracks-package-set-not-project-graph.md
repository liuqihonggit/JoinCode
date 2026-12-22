# 0190 - CI 缓存 key 只跟踪「包集合」，不跟踪「工程引用图」

> 根因：PR #891 把 CI 拓扑重做了一遍（Contract Compile 迁出、E2E 闭包裁剪、Module order 拆分），本地投影墙钟 373s → 244s。合入前实测 425s，比 373s 还慢 52s。查 step 级数据才看清：这里面有 100s 以上跟拓扑毫无关系。
> 触发条件：涉及「CI 缓存 key 只跟踪「包集合」，不跟踪「工程引用图」」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

- 状态：accepted（2026-12-08 文档治理核对：缓存 key 已上线）
- 日期：2026-12-07
- 类别：engineering_ci_test
- 相关：ADR 0187（组件增量打包）、ADR 0189（app 层源码编译成本）

## 背景

PR #891 把 CI 拓扑重做了一遍（Contract Compile 迁出、E2E 闭包裁剪、Module order 拆分），本地投影墙钟 373s → 244s。合入前实测 **425s**，比 373s 还慢 52s。查 step 级数据才看清：**这里面有 100s 以上跟拓扑毫无关系**。

### 决定性数据

`Post Run ./.github/actions/setup-test-env` 这一个 step（本质是 `actions/cache` 的 post，保存 `.nuget/packages`）在不同 run 里差了两个数量级：

| run | PR 改了什么 | `Tool Nodes` 总时长 | 其 post 步骤 | 墙钟 |
|---|---|---|---|---|
| 1584 | 未碰 csproj | 94s | **2s** | 373s |
| 1591 | 只改 `.cs`（#890） | 124s | **2s** | 443s |
| 1589 | 137 个 csproj（#888） | 143s | 17s | 482s |
| 1592 | **1 个测试工程 csproj**（#891） | 209s | **77s** | 425s |

原因是那段时间的 key：

```yaml
key: nuget-${{ runner.os }}-${{ hashFiles('**/*.csproj', 'Directory.Build.props') }}
```

`**/*.csproj` 把**全部 137 个工程文件的哈希**塞进了 key。PR #891 只改了一个测试工程的 csproj（把 `CLI` 引用换成 `Engine`），就足以让 20 个 job 的 key 全部打翻。每个 job miss 之后都要重新压缩上传约 3GB 的包目录；更糟的是 20 个 job 会**并发写同一个 key**，只有先完成的那个成功。

同一 miss 状态下 1589 只花 17s、1592 花 77s，差异推测与并发写竞争程度有关，未单独证实——但两种情况都远高于命中时的 2s。

### 为什么这是个结构性问题，不是一次性事故

「改一个 csproj」是这类仓库里最常见的一类改动：给测试工程加一行引用、给新工程加 `IsPackable`、调整 TargetFramework。每一次都会触发全仓 20 个 job 的缓存税。而它的收益是 **0**——csproj 变了对已装好的第三方包没有任何影响。

## 决策

**NuGet 缓存 key 只包含「会影响包集合」的文件：**

```yaml
key: nuget-v2-${{ runner.os }}-${{ hashFiles(
  'Directory.Build.props',
  'Directory.Build.targets',
  'global.json',
  'nuget.config') }}
restore-keys: |
  nuget-v2-${{ runner.os }}-
  nuget-${{ runner.os }}-
```

1. **去掉 `**/*.csproj`**：工程引用图与包集合是两件事。
2. **前缀升到 `nuget-v2-`**：与旧 key 隔离，避免"新旧 key 的缓存条目同时存在"把仓库 10GB 缓存配额撑爆（GitHub 按 LRU 驱逐，配额紧张时会互相踩）。
3. **`restore-keys` 保留旧前缀**：切换时第一轮不吃冷启动亏，能直接恢复旧缓存内容。

### 为什么收窄 key 不会引入正确性问题

缓存命中与否只影响**从哪拿包**，不影响**能不能解析**：

- 新增/升级 `PackageReference` 时 key 不变 → 缓存里没有新版本 → restore 自动回落到 nuget.org 下载。**正确，只是没省到那一次下载。**
- 降级/移除包时缓存里多出旧包 → restore 不会用它，因为版本对不上。
- 自家 `joincode.*` 组件包本就被 `Purge Stale JoinCode Component Packages from Cache` 清掉，强制从当次 pack 的 local-feed 重新解析（ADR 0187 的背景），与本决策无关。

换句话说：**缓存是加速器，不是正确性依赖**——这是收窄可以放心的全部理由。

### 全仓 8 处一致改

`nuget-*` key 散落在 8 个文件（`setup-test-env/action.yml` + 7 个 workflow）。只改一部分会让新旧 key 的缓存条目各存一份，反而加剧配额压力，因此必须一次改全。

## 后果

- 正面：改 csproj 的 PR 不再付全仓缓存税，预期 `Post Run setup-test-env` 从 62~77s 回到 2~5s；Windows 侧单 job 省 60s 以上，20 个 job 合计省 20min 级机时。
- 负面：**切换那一轮必然全量 miss**（key 变了）。这是一次性成本，合并后 main 的 push run 写好 v2 缓存后即消失。本 PR 自身的墙钟不能用来验收，要看它之后的第一个 PR。
- 负面：真正变更包版本的那一次 PR 会多走一次网络下载（几十秒），换取其余所有 PR 的稳定命中。

## 实测（PR #892 的四轮 run）

| run | 缓存状态 | 墙钟 | 机时 | build | 其编译 | E2E |
|---|---|---|---|---|---|---|
| 1592（#891，改 1 个 csproj） | NuGet miss（旧 key） | 425s | 48.5m | 191s | 111s | 绿 |
| 47697176384 | v2 首跑，两缓存都 miss | **354s** | **42.9m** | 176s | 103s | 绿 |
| 47697917414（只加 docs） | 两缓存全命中 | **231s** | **36.3m** | **34s**（Build skip） | — | **红（断链）** |
| 47698717001（修 path 后） | component v2 miss，NuGet 命中 | 364s | 42.2m | 175s | 109s | 绿 |
| **47699447982（再推 docs）** | **两缓存全命中** | **230s** | **39.3m** | **41s**（Build skip） | — | **绿** |

最后一行是决定性的：**命中路径下 E2E 四片全绿、所有 `Post Run setup-test-env` < 3s、墙钟 230s**。回归修复与缓存税修复在同一条路径上同时成立。

### 最关键的一行对比

`47699447982` 与改动前的 `1584` **同为「组件缓存 + NuGet 缓存全命中」**，这才是干净的同条件基线：

| | 1584（#891 之前） | 47699447982（#891 + 本 PR 之后） | 变化 |
|---|---|---|---|
| 墙钟 | 373s | **230s** | **−143s（−38%）** |
| 机时 | 59.4m | **39.3m** | **−20.1m（−34%）** |
| job 数 | 27 | 30 | +3 |

也就是说：ADR 0188 / 0189 那两轮拓扑改造的**真实收益是 −38% 墙钟**，之前一直没能证明，是因为手头唯一可比的 run（1584）被当成了「普通 PR」——它其实是全命中态，而 #891 首跑是 miss 态，两者根本不可比。

（机时 36.3m → 39.3m 的差异来自缓存内容变大后 `Upload E2E Exes` 从 3s 涨到 9s，属预期代价。）

### 缓存税的收益（同 PR 内两轮对比）

| 指标 | 首跑（miss） | 命中态 |
|---|---|---|
| `Tool Nodes` 总时长 | 133s | 120s |
| ↳ 其 `Post Run setup-test-env` | 18s | **<3s** |
| `Module order (CLI)` post | 11s | **<3s** |
| `Unit - gui-host` post | 60s | **<3s** |

`gui-host` 那 60s 是 Windows 侧第一个结束的 job 承担的一次性写入（`build` 在 ubuntu，写的是 `nuget-v2-Linux-*`，Windows 是另一个 key）。这说明**缓存写入成本是 per-OS 一份、per-key 一次**，不是 per-job 一次。


### 顺带修掉的一个回归：缓存命中路径上的 E2E 断链

本 PR 的第二轮 run（只加了 docs 提交）E2E 全红，40+ 用例挂在
`DualRoleConversationRunner.ResolveExeFromArtifactsBin("jcc.exe")`。原因与缓存 key 无关，但**只有缓存命中时才会发生**：

`component-pkgs` 缓存的 path 从来不含 `artifacts/bin/JoinCode`（尽管它的名字就叫 "Component NuGet Packages + **E2E Exes**"）。改动前看不出来——E2E 测试工程直接 `ProjectReference` CLI 宿主，编译时 `jcc.exe` 会顺带落进测试输出目录。ADR 0189 把引用面换成 Engine 后，jcc 改由 `CopyJccHostOutput` 从 `artifacts/bin/JoinCode` 同步，于是：

| PR 类型 | 组件缓存 | Build | `artifacts/bin/JoinCode` | E2E |
|---|---|---|---|---|
| 改源码 | miss | 全编 103s | 存在 | 绿 |
| **只改文档** | **命中** | **整个 skip** | **不存在** | **全红** |

修复三件事：cache path 补齐 `JoinCode` / `Hub`（与 `Upload E2E Exes` 的 6 个目录对齐）；key 升 `component-pkgs-v2-`（path 变了 key 不变时，旧缓存内容不含新目录却仍会命中）；新增 `Assert E2E exes are complete` 断言，让这类缺失在 build 阶段就失败，而不是 5 分钟后在 E2E 里表现为「找不到 exe」。

**教训（比这个 bug 本身更重要）**：缓存命中与未命中是**两条不同的执行路径**。ADR 0189 当时验证的是未命中路径（本地全量打包 + packed 编译），命中路径从未被走过，所以断链一直到「只改文档的 PR」才暴露。凡改动 `if: cache-hit` 控制的分支，两条路径都必须各跑一次。

### 待验证的稳态

key 已写好，下一个不碰 `Directory.Build.*` / `global.json` / `nuget.config` 的 PR 应当是命中态：预期 `Post Run setup-test-env` 全部回到 2~5s，墙钟 ~290s 量级（354s 减去 gui-host 那 60s 与其余 post 的十几秒）。若第二次 run 仍出现 >20s 的 post，说明还有没识别出来的 key 抖动源。

## 未做（已知上限）

即便 key 稳定，**一旦真的 miss，仍然是 20 个 job 各上传一次**。彻底做法是把读与写拆开：

- 测试 job 用 `actions/cache/restore`（只读）
- `build` job 独占 `actions/cache/save`

这样 miss 只写一次。代价是需要给 `setup-test-env` 加 `cache-write` 输入，并确认所有测试 job 都在某个 `build` 之后启动（当前拓扑成立）。本次不做，先观测命中率是否已足够——如果 v2 命中率接近 100%，这项优化边际收益很小。

## 验收

1. ✅ 全命中的 run 里，所有 `Post Run setup-test-env` ≤ 5s —— 实测 `47699447982` 全部 < 3s（对比 1592 的 62~77s）
2. ✅ 墙钟 ≤ 400s —— 命中态 230s、miss 态 354~364s，均在阈值内
3. ✅ 全仓 `grep "hashFiles('\*\*/\*.csproj'"` 结果为空
4. ✅ 命中路径 E2E 四片全绿（`47699447982`）—— 这是回归的原始复现场景
5. ✅ miss 路径 E2E 四片全绿（`47698717001`）—— 两条路径各验一次
