# 0186. 开发期高频反馈启动预算与独立 slim runner

> 📍 **导航**: [docs/](../../README.md) › proposed/adr
> 🔗 **关联**: [0080](../../implemented/adr/engineering_ci_test/0080-manual-exe-testing-guide.md)（手动 exe 验收）、[0134](../../implemented/adr/engineering_ci_test/0134-layered-ci-nuget-decouple-incremental.md)（CI 分层）、[0083](../../implemented/adr/engineering_ci_test/0083-e2e-script-mode-spec.md)（测试脚本规范）
> 📌 **镜像规则**: AGENTS.md「验证与测试 → 开发期高频反馈启动预算（强制）」

- 状态：proposed
- 日期：2026-12-06
- 决策者：项目架构组
- 验证：Guard.Config.Tests 试点探针（§6 实测记录）

## 1. 背景

开发期是 JIT（Debug）运行，测试是开发者一天中触发次数最高的操作。一次测试 2s，一天跑 100 次就是 200s 纯等待；如果底噪 1.5s，开发者会把"跑测试"降级为"猜代码"，开发体验直接崩坏。

本决策要解决的不是"平均快"，而是**高频重复不形成等待**。为此：

- 开发期启动速度是**独立验收项**，与 Release NativeAOT 发布验收并列；
- Release AOT **不能**作为开发期 JIT 预算的豁免理由；
- 反方向同样成立：JIT 下的优化不得引入反射扫描等破坏 AOT 兼容的做法。

### 1.1 现状实测（2026-12-06，Debug 产物）

| 入口 | 单用例墙钟（热启动） | 用例本体 | 宿主底噪占比 |
|------|----------------------|----------|--------------|
| `dotnet test --no-build --no-restore --filter` | 1562ms / 1564ms | 35ms | ~98% |
| `dotnet vstest <test.dll> --TestCaseFilter` | 1192ms / 1184ms | 33ms | ~97% |
| 独立 exe（直接调用测试类，无 DI） | 146~189ms | 1ms | 总耗时约为预算的 8% |

首次冷启动（文件缓存冷）：`dotnet vstest` 4550ms。

**结论**：2s 预算的真正敌人是宿主底噪，不是用例代码。vstest 底噪已吃掉预算的 60%+，只剩不到 0.8s 留给全部测试逻辑；独立 exe 把底噪降到 ~0.15s，2s 预算有 13 倍余量。

## 2. 决策

### 2.1 预算口径

- **度量对象**：`进程创建 → 目标用例断言完成 → 进程退出` 的墙钟时间。
- **达标判据**：连续 N≥20 次冷启动（每轮新进程），**p95 ≤ 2s**。
- **首次冷缓存**单列记录，不作达标判据，但必须随基线一起报告。
- **排除构建时间**（构建另有预算）；**包含**运行时初始化、程序集加载、静态构造、配置读取、用例执行。
- 用例集为一组时，按**单个用例**分别计时，不以总和达标。
- 2s 推导：100 次/天 × 2s = 200s。超过这个量级说明开发者在"等"，不是在"想"。

### 2.2 反馈分层（2s 不一刀切）

| 层级 | 形态 | 预算 | 使用频率 |
|------|------|------|----------|
| L0 | 纯逻辑，无宿主、无 DI、无 I/O | < 200ms | 随手 |
| L1 | slim runner exe（高频反馈环） | p95 ≤ 2s | 一天几十到几百次 |
| L2 | 正式测试项目（DI 全链装配） | 单项目 p95 ≤ 30s | 提交前 |
| L3 | E2E / 真机验收 | 分钟级 | CI / 交付前 |

- 新增测试必须声明所属层级（Trait/Category）。
- 默认不允许把 L2 用例塞进 L1 快环；确需如此，按 §2.7 显式豁免。

### 2.3 独立 slim runner（第二宿主，不是第二套测试）

每个高频域一个控制台宿主 `<X>.fastrunner.exe`：

- 参数：`--case <pattern>`、`--list`、`--repeat N`、`--json`；退出码 = 测试结果。
- 只引用被测项目 + 目标测试类库，**禁止引用 composition root / 完整宿主程序集**。
- 用例清单通过**源生成或显式注册**获得，禁止启动期反射扫描（`Assembly.GetTypes()`）。
- 与正式测试项目**共用同一份测试类**；fast 用例集必须是正式测试集的**子集**，由静态门禁校验，防止快环悄悄少跑。
- 快环必须覆盖失败、取消、边界路径；只能跑绿用例的快环属于假反馈。
- 环境隔离：`JCC_APP_DATA_FOLDER` 等指向临时目录，不读写真实用户目录。

### 2.4 启动路径红线

高频 runner 的启动路径禁止出现：

1. DI 容器构建 / 全量服务注册；
2. `Assembly.GetTypes()`、源码生成器注册表反射遍历；
3. 网络探测（模型列表、更新检查、遥测）；
4. 全仓 / 全目录文件扫描；
5. 配置全量反序列化（按需读单个键）；
6. 日志、遥测、文件轮转初始化；
7. 固定 `Task.Delay` / `Thread.Sleep` / 退避等待（改事件驱动 + 硬超时）；
8. 后台 timer、定时任务、预热线程；
9. TUI / 终端初始化。

### 2.5 禁止挡箭牌

以下话术/行为不构成豁免，出现即视为违规：

| 禁用说法 | 必须动作 |
|----------|----------|
| "等 Release AOT 就快了" | 给出 JIT 下的优化路径；AOT 是发布手段，不是开发期答案 |
| "开发期慢是正常的" | 按 §2.1 给出 p95 与基线对比 |
| "vstest/框架慢，不是我们的问题" | 换宿主（独立 exe / xUnit v3 / MTP），开发体验仍是我们的交付物 |
| "平均才 1.8s" | 必须报 p95、max；长尾不得用平均值掩盖 |
| "CI 是绿的" | CI 通过不豁免本地高频环预算 |
| "热机后 0.8s" | 每轮新进程；预热数字不算达标 |

**根因判定顺序**：空宿主（零用例）启动 >2s → 根因在宿主层，先换宿主，禁止靠优化用例去凑数。

### 2.6 度量与守卫

- 脚本 `Measure-TestStartup`（PowerShell 或 Python）：N≥20，输出 p50/p95/max + 基线 diff；超预算退出码非零；脚本本身遵守 30s 上限。
- 基线文件入库（`non_deliverables_tools/baselines/test-startup.json`）；基线变化必须在 PR 描述中给出前后对比。
- **确定性守卫**（抗 flaky）：程序集加载数、启动 I/O 次数、DI 注册数设上限告警；墙钟只作趋势参考。
- **失败信息不降级**：堆栈、断言消息、stdout 必须保留，否则快而无用。
- 超预算处理顺序：删启动 I/O → 惰性化 → 去 DI → 换 slim 宿主 → 依赖裁剪 → JIT 参数调优（最后）。
- 若某域确实压不进 2s，用常驻 runner（watch 模式增量重跑）把反馈降到亚秒；2s 是底线，不是目标。

### 2.7 例外

- 例外必须显式：在测试类/文件上标注原因 + 到期复盘日期，并登记到基线文件。
- 平台差异、CI 慢机不构成放宽本地预算的理由。

### 2.8 与 AOT 的关系

- 开发期 JIT 预算与 Release AOT 验收是**两个独立验收项**，互不替代。
- JIT 优化不得引入 `dynamic`、反射 emit、启动期类型扫描等破坏 AOT 兼容的做法。

## 3. 替代方案（考虑过但放弃）

| 方案 | 优点 | 放弃理由 |
|------|------|----------|
| 继续用 `dotnet test` + 优化测试代码 | 零迁移成本 | 实测底噪 1.19~1.56s，已占预算 60%~78%，无法达标 |
| 全面迁移 xUnit v3 / Microsoft.Testing.Platform | 宿主即 exe，长期最优 | 影响 60+ 测试项目，迁移面过大；先以独立 slim runner 局部破局，后续可演进 |
| 每个测试一个独立 exe | 隔离最好 | 工程数量爆炸，构建与维护成本不可控 |
| 依赖 Release AOT | 启动最快 | 开发期必须 JIT；且本决策明确禁止把 AOT 当挡箭牌 |
| 加机器 / 提配置 | 不改代码 | 反馈延迟的根因是进程与装配模型，不是 CPU |

## 4. 后果

**正面**：

- 高频反馈从 ~1.56s 降到 ~0.15~0.20s（试点实测），一天 100 次节省约 2 分钟纯等待；
- 启动路径 I/O、DI、反射问题在快环中被持续暴露，而不是留到发布期；
- 与 CI 分层（ADR 0134）互补：本地快环、提交前 L2、CI 全量。

**代价**：

- 每域新增一个 runner 宿主项目与用例清单生成；
- 测试类需保持"可直接实例化"（构造内禁止重型 DI/IO）；
- 需要度量脚本、基线文件与子集门禁；
- 双宿主存在漂移风险，必须靠"共用测试类 + 子集门禁"压制。

## 5. 实施计划

| 阶段 | 内容 | 验收 |
|------|------|------|
| P1 | ADR + AGENTS 铁律 + 本文档试点实测 | 文档评审通过 |
| P2 | Guard.Config.Tests 正式 fastrunner 原型（源生成用例清单） | 单用例 p95 ≤ 2s，`--list/--case/--json` 可用 |
| P3 | `Measure-TestStartup` + 基线 + 子集门禁 | 脚本 <30s，超预算 exit≠0 |
| P4 | 推广到 2~3 个高频域（cognition / tools / native_tui） | 各域基线入库并达标 |

## 6. 试点校准（实测记录）

**环境**：Windows 10 Pro，.NET SDK 10.0.301，Debug 产物，`Guard.Config.Tests`。

**用例**：`ConfigLayerTests.Exists_SettingsNotNull_ReturnsTrue`（纯逻辑，无 IO）。

**命令与结果**：

```text
# 1) vstest 直跑测试 dll（3 次）
run1: 4550ms（首次冷缓存）
run2: 1192ms  （用例本体 33ms）
run3: 1184ms

# 2) dotnet test --no-build --no-restore（2 次）
run1: 1562ms（用例本体 35ms）
run2: 1564ms

# 3) 独立 exe 探针（5 次，无 DI，直接调用测试类）
run1: 189ms（case_elapsed=1ms）
run2: 146ms
run3: 183ms
run4: 157ms
run5: 165ms
```

**结论**：2s 预算在独立 exe 方案下可达且余量充足；在 vstest 方案下接近上限，任何稍重的测试类都会击穿。正式实现必须采用 §2.3 的源生成/显式注册宿主，探针中的 `AssemblyLoadContext` 仅用于取证，不作为方案。

## 7. 落地验收（实施后回填）

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| ADR 0186 条款 + AGENTS 铁律 | 全开发流程 | ✅ | ✅ 试点实测（§6） |
| `fastrunner` 原型（Guard.Config.Tests） | 高频反馈环 | ✅ | ✅ 11 用例，20 次冷启动 p50 122.1ms / p95 129.3ms / max 145.0ms |
| `Measure-TestStartup` + 基线文件 | 本地 / 夜间门禁 | ✅ | ✅ 正常 PASS、超预算 exit 1、脚本 2.6s |
| fast 用例集 ⊆ 正式集合门禁 | CI 静态检查 | ✅ | ✅ fast=11 ⊆ official=1190；反例 exit 1 |

> 本表在 P2~P4 每完成一项即回填；未回填项视为未交付。

### 7.1 P2/P3 落地（2026-12-06）

| 类型 | 路径 |
|------|------|
| 宿主 | `modules/guard/guard_config_fastrunner/Program.cs`、`Guard.Config.FastRunner.csproj` |
| 度量 | `non_deliverables_tools/scripts/Measure-TestStartup.py` |
| 子集门禁 | `non_deliverables_tools/scripts/Verify-FastRunnerSubset.py` |
| 基线 | `non_deliverables_tools/baselines/test-startup.json` |

- 用法：`JoinCode.Guard.Config.FastRunner.exe --case Exists_SettingsNotNull --repeat 3`
- 实测（20 次冷启动）：`p50=122.1ms p95=129.3ms max=145.0ms`，预算使用率 6.5%。
- 失败路径：`--self-test-fail` 退出码 1，堆栈含 `Program.cs:line`；无匹配/参数错误退出码 2。
- 门禁耗时 1.85s，fast=11 全部命中 official=1190。