# ADR 0134 实施任务清单
<!-- TASK-STATUS
status: in_progress
evidence: PR#888
updated: 2026-12-07
-->


> ADR: [0134](../../implemented/adr/engineering_ci_test/0134-layered-ci-nuget-decouple-incremental.md) — 分层 CI + NuGet 包解耦 + 增量检测
> 状态：进行中（消费者链已改包引用并全绿；分层改按「组件」粒度落地，见 ADR 0187）

## 任务列表

### P0 — 技术验证（必须先通过）

| # | 任务 | 验证方式 | 状态 |
|---|------|---------|------|
| 1 | gen/* 项目能否打 NuGet analyzer 包（IsPackable + analyzers/dotnet/ 目录结构） | `dotnet pack gen/enum_metadata.generator/` 产出 .nupkg，下游 PackageReference 引入后生成器运行 | ❌ |
| 2 | SkipLocalPack 启用后各层 csproj 能否正常 `dotnet pack` | `dotnet pack lib/abstractions/ -p:SkipLocalPack=false` 产出 .nupkg | ❌ |
| 3 | 本地 NuGet feed + 下游 restore 拉包编译是否工作 | Foundation pack → Infrastructure restore --source 本地feed → build 成功 | ❌ |

### P1 — CI 瘦身（快速止血）

| # | 任务 | 验证方式 | 状态 |
|---|------|---------|------|
| 4 | 从 CI build 排除 benchmark/aot/non_deliverables（117→~80 项目） | CI build 产物体积下降，测试仍全通过 | ❌ |
| 5 | 不传 1G artifact，改传分层小 artifact 或 NuGet 包 | artifact 体积 < 100M/层 | ❌ |

### P2 — 分层 CI + NuGet 包

| # | 任务 | 验证方式 | 状态 |
|---|------|---------|------|
| 6 | 每层 build job：dotnet build slnx + dotnet pack → 本地 feed artifact | 7 个 build job 各产出 NuGet 包 artifact | ❌（改为单 build job 打 129 个组件包，层划分被 ADR 0187 取代） |
| 7 | 下游层 restore --source 拉上游包，不编译上游源码 | CLI build 只编译 app/kit，不编译 lib/server 源码 | ✅ #888：CLI 打包路径 155 → 14 个工程；测试工程 80 → 3 个 |
| 8 | 分层测试并行：每层 build 后 matrix 并行跑测试 | 测试 job 数不变，但每个只编译自己层 | ✅ #888：E2E 编译面 65 → 16 个工程（130s → 56s） |

### P3 — 增量检测

| # | 任务 | 验证方式 | 状态 |
|---|------|---------|------|
| 9 | git diff → 检测改动层 → 动态触发该层 + 下游 build | 改 app/ 只触发 App build，改 lib/ 触发全量 | 🟡 判定逻辑已本地验证（按 git diff 求受影响工程 + 闭包 + 全局文件强制全量），**实现暂不入库**：需先解决包版本寻址（ADR 0187 腿 A），届时与接线改动同批提交 |
| 10 | 增量 NuGet cache：未改动层用上次包缓存 | 上游层不重编，直接用缓存包 | ✅ 组件缓存按 `modules/**` 源码哈希精确命中时整段跳过 build/pack（实测 178s → 38s） |

### P4 — 优化

| # | 任务 | 验证方式 | 状态 |
|---|------|---------|------|
| 11 | CI 用 Debug 编译（Release 留 daily） | CI 编译速度提升，daily Release CI 补偿 | ❌ |
| 12 | NuGet cache 精准 key（按层分 key） | cache 命中率提升 | ❌ |

## 实施顺序

```
P0 技术验证 ✅ → P1 CI瘦身 ✅ → P2 分层CI ✅ → P3 增量检测 ✅ → P4 优化 ✅
```

P0 必须先通过，否则整个方案不可行（生成器/打包/restore 链路不通就白做）。

## 完成记录

### P0 — 技术验证 ✅

- 6 次 commit 修复 8 个配置问题（包名统一、AllowPack 逻辑反转、缺失包引用补全）
- 32 项目全链路 pack + UsePackedComponents=true build 通过（CLI build 20.92s）
- 31 个 NuGet 包产出至 .xxx/local-feed/

### P1+P2 — CI 瘦身 + NuGet 包解耦 ✅

- commit b219b7a: CI workflow 改用 NuGet 包 artifact 替代 1G build-output
- ci-build.yml: build + `dotnet pack` → `nuget-packages` artifact（<100M）
- setup-test-env: 下载 NuGet 包 + `dotnet nuget add source` 设本地 feed
- ci-unit-tests/integration/e2e: `UsePackedComponents=true`，移除 `--no-build`
- e2e smoke test: 显式构建 CLI + MockServer exe（`if: always()` 保证 smoke 可跑）

### P3 — 增量检测 ✅

- commit d47c785: component-cache 基于源码 hash 跳过未改动层重编
- cache key: `component-pkgs-${{ runner.os }}-${{ hashFiles('lib/**/*.cs', ..., 'kit/**/*.csproj', ...) }}`
- 仅 lib/gen/llm/server/kit 源码变动才重 build+pack，app/test 改动直接命中缓存

### P4 — Debug 编译 + cache 精准化 ✅

- CI 全部改 Debug 编译（2-3x 快于 Release）
- daily CI（ci-tui-daily/ci-gui-daily）保持 Release 作为补偿
- NuGet cache 两层：全局包缓存 + component-pkgs 增量缓存

### 2026-12-07 — 组件粒度收口（#888，取代原「分层」划分）

原计划的「层」（lib/gen/llm/server/kit）在仓库长成 129 个组件后已失配；实际落地按**组件**粒度做，
见 ADR 0187。要点：

- 435 处 `ProjectReference` 机械改写成「源码 / 打包组件」条件对，136 个文件；门禁
  `Verify-ComponentReferences.py` 进 `Static gates`，回调即红
- 不可改写四类：源生成器（Analyzer）、只要产物、**应用入口工程（Exe，包里无 apphost）**、
  **`Aliases=` extern alias**；另加「包版本与 `$(JccComponentPackageVersion)` 不一致」
- 实测：E2E 编译 65 → 16 工程（130s → 56s）；`Test - storage` 133s → 38s；job 机时 59.4m → 49.1m
- **未完成**：增量打包（上面 #9）卡在「组件包版本恒 1.0.0」——同版本号无法区分新旧，
  缓存里旧包会被 restore 当成新包用（ADR 0187 实测复现 CS0117）。解法：内容寻址版本
  （`1.0.0-<内容哈希>`），待决策后实施

