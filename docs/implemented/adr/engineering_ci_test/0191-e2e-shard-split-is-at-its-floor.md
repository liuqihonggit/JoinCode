# 0191. E2E 分片已贴着下限，剩下的墙钟瓶颈在「默认分支不写缓存」

> 📍 **导航**: [docs/](../../README.md) › [proposed/adr/](../README.md) › [engineering_ci_test/](README.md)
> 🔗 **上游索引**: `AGENTS.md` CI 流水线铁律 8
> ⚠️ **实施状态**：缓存预热工作流已提交（`ci-cache-warm.yml`），分片数**不动**

- 状态：accepted（2026-12-08 文档治理核对：缓存预热工作流已上线，分片数不动）
- 日期：2026-12-07
- 相关：ADR 0187（组件增量打包）、ADR 0189（app 层源码编译）、ADR 0190（缓存 key 只跟踪包集合）

## 背景

#891 / #892 之后，命中态墙钟 230s、普通 PR 354s（两缓存冷启动）。本 ADR 记录一次
「还想再压」的实测排查，结论是**两处常见的优化冲动都不成立**，别再重复走。

## 测量：E2E 尾项到底卡在哪

从 run 47699979013 的 4 个分片 artifact 里取回 27 份 TRX（`--logger trx` 每过滤器一份），
按 `Times` 的 start/finish 取**进程墙钟**（不能把 `UnitTestResult@duration` 相加：类内用例
并行，相加会把并发重复计进去，实测能把 57.9s 的进程算成 160s——第一版就栽在这）。

27 个进程合计 997s，最重的 5 个：

| 进程（= 一个过滤器） | 墙钟 |
|---|---|
| `MultiProviderE2ETests` | 87.9s |
| `ChatCommandBasicCoverageTests` | 84.3s |
| `DualRoleConversationTestsB` | 77.8s |
| `DualRoleConversationTestsA` | 75.0s |
| `ChatCommandCodeCoverageTests` | 64.9s |

四个分片的实际测试段：A 67s / B 80s / C 83s / **D 90s**。D 片 7 个过滤器 4 路并发，
而它的最重进程就是 87.9s——**D 已经等于「片内最慢那个进程」的下限**。

### 结论 1：加片数没有收益

按 LPT 重新分桶（进程数上限 = ceil(27/k)，保证每片一趟跑完）：

| 片数 | 每片进程数 | 预测测试段 | 最慢片 |
|---|---|---|---|
| 5 | 6,6,5,5,5 | 88/84/78/75/65 | **88s** |
| 6 | 5,5,5,4,4,4 | 同上 | **88s** |
| 7 | 4,4,4,4,4,4,3 | 同上 | **88s** |

因为 `max(片内最长进程, 片内总和/4)` 里的第一项被 `MultiProviderE2ETests` 钉死在 88s。
**分片从 4 加到 7，最慢片只从 90s 变成 88s**，却要多 3 个 job（每片 setup 27s + 编译 30s ≈
+3min 机时），并且和 20 多个 job 抢槽位。不划算。

### 结论 2：把「分片各自编译」提到 build 里，净收益约等于 0

每片 `Build E2E test assembly` 实测 25~38s（5 工程 / 90 `.cs`，从组件包还原）。
已本地验证可行：把输出目录搬到独立位置、**移走 `obj`** 后 `dotnet vstest` 直跑
`SubAgentEventMainAgentPathE2ETests` 5/5 通过（38s，含 3 个 spawn `jcc` 的子进程用例），
说明分片确实可以完全不编译。

但账算不过来：预构建要放进 `build`，而 `build` 是所有 job 的**串行前置**
（编译 20~25s + 上传 68.8MB 测试专属产物约 4s ≈ +25~30s，全仓每个 job 都要等），
分片那头只省 35s（编译 38s − 下载+拷贝 3s）。**净 −5s**，换来一个「产物必须自洽」的
脆弱依赖（测试专属 76 个文件 68.8MB 与 JoinCode 同名的 464 个文件 204MB 必须逐字节一致，
实测确实一致，但这只是当前事实，不是契约）。

真要做，前提是 `build` 不再是串行瓶颈——也就是 ADR 0187 腿 A 的内容寻址版本落地之后。

### 结论 3：build 的 176s 是架构下限

冷启动 `build` = 176s，其中源码编译 103s（147 工程 / 4 核）、pack 20s、还原 15s、
一次 3GB 缓存写约 30~40s。前三项要靠增量打包才能动（ADR 0187），而**最后这一项不用**。

**2026-12-08 修正**：这条「架构下限」只在「缓存未命中就必须全量编 147 个工程」时成立。
ADR 0187 腿 A 已接线（判定基线改为缓存里的内容哈希清单 + 反向闭包），编译段从
141s 降到 25~40s（本机实测增量编译集 2/147 时 10.5s），下限实际由「受影响组件数量」决定，
不再是 147 个工程。剩下的固定开销（pack 20s、还原 15s、缓存写 30~40s）才是新的下限。

## 决定：补上「默认分支缓存」这个结构性缺口

`.github/workflows/ci.yml` 只声明了 `pull_request` 触发，`main` 从来不跑 CI。而 Actions
缓存按 ref 作用域：PR 只能还原「本 PR 早先 run」与「目标分支」写过的缓存。于是
**每一个新 PR 都是冷启动**，哪怕它一行代码都没改：

- 20 多个 job 各自 miss → 各自压缩上传约 3GB 包目录，互相抢同一个 key（run 1592 实测
  `Post Run setup-test-env` 62~77s）；
- `build` 那个 3GB 的 save 压在关键路径上（它是所有测试 job 的前置）。

新增 `ci-cache-warm.yml`：

- 只在**决定 `nuget-v2` key 的 4 个文件**（`Directory.Build.props/targets`、`global.json`、
  `nuget.config`）变化时触发，外加 `workflow_dispatch`。这些文件不常变，成本接近一次性。
- ubuntu + windows 各一个 job（key 带 `runner.os`，是两份缓存）。
- **复用 `.github/actions/setup-test-env`**（新增 `skip-nuget-artifact` 输入）：key、路径、
  restore-keys 必须与 CI 逐字一致，手写第二份迟早漂移成两个 key——run 1592 的缓存税
  就是这么来的。
- 还原 `build/sln/JoinCode.slnx`（226 工程，含 37 个测试工程）＝ CI 各 job 还原范围的超集。
- 守卫：包目录少于 200 个就 `::error::` 失败，避免「暖了个空缓存」还显示绿灯。

**刻意不暖组件缓存**：它按 `modules/**` 哈希，暖了也只帮「不动 modules」的 PR，
却要在每次产品合并后重编一遍 147 个工程，不划算。

## 预期

| 场景 | 改前 | 改后（预期） |
|---|---|---|
| 新 PR 的 `build` | 176s（含 3GB 写） | 约 140s（缓存命中，post ≈ 0） |
| 新 PR 墙钟 | 约 354s | 约 320s |
| 新 PR 机时 | 约 42m | 约 36m（20 多个 job 的 post 归零） |

代价：每次 key 文件变化时，`main` 上多跑 2 个 job ≈ 6~8min 机时。这些文件一年也改不了几次。

## 验收

1. `ci-cache-warm.yml` 在 `main` 上跑过一次后，仓库缓存列表里存在两个 `nuget-v2-<os>-*` 条目
2. 之后第一个普通 PR 的 `Post Run setup-test-env` ≤ 5s（对比 1592 的 62~77s）
3. 该 PR 的 `build` ≤ 150s、墙钟 ≤ 330s
4. 暖缓存 job 在还原失败时红（包目录 < 200 触发守卫）
