# TASK171 — 剩余零件化任务分工（w1 / w2 并行）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 基线：`3b7a7b02b`（P0/P1/P2/P4 已合并；P3/P5 验收基座已合并）
> 总纲：[TASK164](TASK164-零件化总纲-零件目录与YAML单一装配.md) · 验收基座：[TASK170](TASK170-P5-纵深防御验收基座与GIF录制.md)
> 原则：两条流**文件边界不重叠**；各自真机验收后提交，w2 交付后由用户 rebase 回 w1 复核。

## 1. 剩余问题盘点

| # | 问题 | 出处 | 现状 |
|---|---|---|---|
| 1 | 11 条 SKIP：C1–C3（时间回拨）、D3（故障注入）缺接缝；D1/D2（Mock 流）端点覆盖失效 | TASK170 §7 / 全量 summary | 已清零（D2c 于 #840 转 PASS，全量 43 PASS / 0 SKIP） |
| 2 | 供应商解析固定走 hub `localhost:3457`，`JCC_ENDPOINT`/`--settings` 覆盖无效 | TASK170 §7.1-1 | 已修（A-1） |
| 3 | 互斥重复 provider 的报错只给节点 id，不含消费点 | TASK170 §7.1-2 | 已修（B-3） |
| 4 | MockServer 端口占用以未处理异常退出（`-532462766`） | TASK170 §7.1-3 | 已修（A-2） |
| 5 | `Verify-Capabilities.py` / `Verify-ToolSurface.py` 未接入 CI | 本波次交付门禁只在本地跑 | 已接（A-3） |
| 6 | `JCC_SERVICES_DIR` 未进入 `JccEnvVar` 枚举 | TASK167 §7.5 | 已做（A-4） |
| 7 | 965 处 `[Register]` 服务尚未逐域分类 | TASK167 §7.4（P2d） | 进行中（**158 / 830 类型**；ADR 0179 去重后 98 条配置；基线 98，第四批起） |
| 8 | TASK164 §9 中 P1/P2 台账仍是旧值（185 / 58 / 0%） | 复核 dump：`handwritten=0、catalog=258、serviceCount=830` | 已回填（A-5） |

## 2. 分工

### 2.1 A 流 — w1（本会话）

| 任务 | 内容 | 文件边界 | 判据 |
|---|---|---|---|
| A-1 | 修复端点覆盖：显式 `JCC_ENDPOINT` / `--settings` 时不再强制 hub 代理 | `modules/apps/engine/app/builder/EngineApplicationBuilder.cs`、供应商解析相邻实现 | D1/D2 从 SKIP 转 PASS（本地 Mock 收到请求）；默认无覆盖时仍走 hub，行为不变 |
| A-2 | MockServer 端口占用：可读文案 + `exit 1`，不抛未处理异常 | `test/mock/**` | `D4-4` 断言改为 `exit=1` 且含 `[FATAL]` 文案；真机复跑 |
| A-3 | CI 接入两个门禁 | `.github/workflows/ci-unit-tests.yml`（或 architecture gate） | PR CI 输出可见 `Verify-Capabilities` / `Verify-ToolSurface` 且绿 |
| A-4 | `JCC_SERVICES_DIR` 入 `JccEnvVar` 枚举，替换字面量 | `modules/abstractions/abstractions_primitives_configuration/src/app_data/JccEnvVar.cs`、`ServicePartsLoader.cs` | 编译 0 警告；禁用零件真机探针仍 PASS |
| A-5 | 台账回填与缺陷关闭 | `TASK164 §9`、`TASK170 §7.1` | 行值以 dump/验收输出为准；缺陷标注「已修 + 证据」 |
| A-6 | （可选，最后做）P4 残留：background `required` 失败回传、dump `capabilities[]` | `McpPluginBootstrap` / CLI dump | 单独立项评审后再动 |

### 2.2 B 流 — w2（另一个 AI，提示词见 §4）

| 任务 | 内容 | 文件边界 | 判据 |
|---|---|---|---|
| B-1 | `JCC_TEST_CLOCK_*` 时间接缝：让 exe 级可驱动回拨/前跳 | `modules/abstractions/infrastructure/time/**`、`modules/apps/cli/app/builder/ApplicationBuilder.cs`、`non_deliverables_tools/scripts/acceptance/Test-TimeRollback.ps1`（本轮归 B） | C1–C3 由 SKIP 转 PASS，记录真实回拨/前跳输出 |
| B-2 | `JCC_FAULT_AT` 故障注入接缝：`FaultInjection.ThrowIfTargeted(partId)` + `NodeServiceResolver.TryResolve` 一行调用（未设置时零开销） | `modules/composition/composition/node_registry/core/NodeServiceResolver.cs`、新增助手文件、`Test-FaultInjection.ps1`（本轮归 B） | D3a–D3c 转 PASS；未设置环境变量时启动耗时无变化 |
| B-3 | 解析期报错质量：重复 provider 报错带 `consumer:node`；未知 partId 给最相似候选 | 同 `NodeServiceResolver` 区域 | 真机负向：重复声明 exit=1 且错误含消费点名；幽灵 partId 提示候选 |
| B-4 | P2d 服务分类第一批（建议 2 个域） | 仅 `resources/composition/services/<domain>.yaml` | 每批 `jcc -p hi` 正常、`Verify-PartCatalog.py` 绿、dump `serviceCount` 不变 |
| B-5 | 文档回填 | `TASK170 附录 A`、`TASK167 §7.5`、本文件 §3 | 真实命令 + 原始输出 + 未覆盖路径 |

> 归属声明：`Test-TimeRollback.ps1` / `Test-FaultInjection.ps1` 本轮由 B 修改；A 不得改这两个文件。
> A 保留：`Test-MockStreams.ps1`、`Test-ResourceErrors.ps1`、`Run-Acceptance.ps1`、`Verify-*.py`、`.github/**`。

## 3. B 流交付登记（w2 施工后回填）

| 任务 | 提交 | 真机证据（命令 + 输出摘要） | 未覆盖路径 |
|---|---|---|---|
| B-1 | `3724e71ca` | `JCC_DEBUGLOG=1 JCC_TEST_CLOCK_ROLLBACK_MS=3600000 jcc tool tree` → `[CLOCK] wall-rollback count=1 rollbackMs=3600000 activeMs=53`，exit=0；`JUMP_MS=10800000` → `[CLOCK] suspended gapMs=10800000 totalMs=21600058`，exit=0；两者同时 → 无 `active-regressed`、无未处理异常，exit=0；未设置时 `[CLOCK]` 打点 0 条、`-p hi` 仍 exit=10。脚本 `Test-TimeRollback.ps1` 2s 内完成，C0–C3 全 PASS | ① C1「不触发超时/不重复计费」需要真实长任务与计费链路，`tool tree` 不产生计费；② `-p` 主路径不经过 `RunSubCommandAsync` 的自检点，时钟接缝目前只挂在子命令入口；③ `ClockSeam.Current` 的 DI 注册只在 `BuildBridgeGuardServices`，`-p` 用的引擎容器未接入 |
| B-2 | `d8ce09c5b` | `Test-FaultInjection.ps1`（14s）：D3a `part:query-pipeline:usd-budget-mw` → exit=1 且 stderr 含 `[FAULT] … 'query-pipeline:usd-budget-mw'`；D3b `part:chatinit-pipeline:crash-snapshot-mw` → exit=1，启动期 fail-closed；D3c `part:does-not-exist` → exit=0 不误伤；D3d 未设置 296ms / 已启用未命中 299ms（中位数，容差 300ms） | ① D3b 用的是**启动期管线节点**而非 `service/IFileSystem`：服务侧注入要在生成的服务注册表加一行，生成器不在 B-2 文件边界内；② D3d 是耗时对照而非指令级零开销证明，`FaultInjection.IsEnabled` 的静态布尔判断未做反汇编取证 |
| B-3 | `fbc4d3db2` | 重复声明：外部 `base.yaml` 的 `llm-providers` 写两条 `anthropic` → `--dump-nodes --verify` exit=1，消息 `[COMPOSE] 消费点 'llm-providers' 内节点 'anthropic' 重复声明（llm-providers:anthropic）`；`Test-SwitchEarlyExit.ps1` 的 B5 由 FAIL 转 PASS。幽灵 partId：`JCC_FAULT_AT=part:chat-pipeline:chat-timing-mwx` → exit=10（不误伤），日志 `[FAULT] 故障注入目标 'chat-pipeline:chat-timing-mwx' 不在当前工厂表（240 个键）；最相似候选: chat-pipeline:chat-timing-mw`；拼错消费点名时退化为 3 个消费点候选 | ① 候选匹配用的是「前缀包含」，不是编辑距离，短名/完全无关的拼写只能给到消费点级候选；② 服务清单 YAML 里的未知 `service/*` 仍靠 `Verify-PartCatalog.py` 静态拦截，启动期候选提示未做（生成器 ID 与目录 ID 口径未统一，同 TASK167 §7.5） |
| B-4 | `5610e3421` | `resources/composition/services/{housekeeping,telemetry}.yaml` 登记 7 条服务零件；`JCC_DEBUGLOG=1 jcc -p hi` → `[COMPOSE] services loaded=7 files=3 disabled=0 lifetimeOverrides=0 source=embedded`，exit=10；`--dump-nodes --json` → `serviceCount=830`、明细 830 条（与分类前一致）；`Verify-PartCatalog.py` 绿 | ① 只登记 `id`，未逐条写归属/owner（价值低、噪音高）；② 965 处 `[Register]` 仍余 823 条未分类，按域分批推进；③ 未做「分类覆盖率只增不减」门禁（`ServicePartPolicy.Unclassified` 已提供度量口径，尚无脚本消费） |
| B-5 | （本次文档提交） | `Run-Acceptance.ps1` 全量：`PASS=36 FAIL=0 SKIP=6 → .xxx/logs/acceptance/20261203-233310/summary.md`（122s）；C1–C3、D3a–D3e 全 PASS；B5 PASS | 剩余 6 条 SKIP 均属 A 流：D1/D2a/D2b/D2c/D2d 依赖 A-1 的端点覆盖修复；D4-4 依赖 A-2 的 MockServer 构建与端口占用处置 |

### 3.1 A 流交付登记（w1 施工后回填）

| 任务 | 提交 | 真机证据（命令 + 输出摘要） | 未覆盖路径 |
|---|---|---|---|
| A-1 端点覆盖 | `b80236185` | `Test-MockStreams.ps1`：D1 `requests=1 exit=0 出话=True`；D2a/D2d `requests=4 exit=10`、D2b `requests=2 exit=1`，均无未处理栈。默认路径 `JCC_DEBUGLOG=1 jcc -p hi` 仍输出 `[HUB] Hub 服务可用…`；`JCC_ENDPOINT` 显式路径输出 `[HUB] 显式端点…跳过 Hub 探测` | D2c（客户端超时不可注入）仍 SKIP |
| A-2 端口占用 | `476c56e8f` | `Test-ResourceErrors.ps1` D4-1..D4-4 全 PASS；占用 18086 时 stderr=`[FATAL] DeepSeek.MockServer 启动失败: IOException: Failed to bind to address http://localhost:18086.`，exit=1 | 其他 MockServer（openai/anthropic/responses/mcp）未逐个复跑，同代码模式未改 |
| A-3 CI 接门禁 | `fd36ef9ad` | 本地 `Verify-Capabilities.py` → `[OK] capabilities=7 plugins=6 gated=2 catalog=6`；`Verify-ToolSurface.py --live` → `[OK] 工具与命令表面四表一致`（幽灵 0）；workflow YAML 解析通过 | CI 实际跑绿需 PR；本轮按计划暂不开 PR |
| A-4 枚举迁移 | `1e04edd27` | `JCC_SERVICES_DIR` 禁用 `service/KvStoreTtlCleanupService`：exit=10，`[COMPOSE] services loaded=1 files=2 disabled=1 source=external(1 overridden)` + `[SERVICE-PART] disabled=…`；目录缺失 exit=1 且文案含变量名与处置。Debug 编译 0 警告 | 无 |
| A-5 台账 | 本文档提交 | `jcc --dump-nodes --json`：`nodeCount=258 serviceCount=830 factorySources={handwritten:0,catalog:258,both:0}`；全量 `Run-Acceptance.ps1` → **PASS=33 FAIL=0 SKIP=7**（`.xxx/logs/acceptance/20261203-232148/summary.md`） | SKIP 7 = C1–C3、D3a–D3c（B 流接缝）、D2c（超时不可注入） |

## 4. w2 提示词（交给另一个 AI）

```text
你在仓库 d:\project\w1 的 w2 工作树上工作（分支 w2）。这是一个 .NET 10 / NativeAOT 项目，
先读 AGENTS.md，再读 docs/proposed/task/TASK171-剩余零件化任务分工.md、TASK164、TASK167、TASK170。

目标：只完成 TASK171 §2.2 的 B 流任务（B-1 时间接缝、B-2 故障注入接缝、B-3 解析报错质量、
B-4 服务分类第一批 2 个域、B-5 文档回填）。不要做 A 流任务，不要碰 w1 分支。

开工前：
1) git fetch origin main && git switch w2 && git reset --hard origin/main（w2 是临时工作分支，可重置）
2) 若仓库里没有 TASK171 文档：git fetch origin w1 && git checkout origin/w1 -- "docs/proposed/task/TASK171-剩余零件化任务分工.md"，先单独 commit 该文档
3) 读 TASK170 附录 A、TASK167 §7.5，确认接缝落点；拿不准先写变更说明再动代码

硬约束：
- 禁止修改：resources/profiles/**、resources/composition/capabilities.yaml、plugins.yaml、root.yaml、parked.yaml、
  Verify-Capabilities.py、Verify-ToolSurface.py、.github/**、ServicePartPolicy.cs、test/mock/**、
  Test-MockStreams.ps1、Test-ResourceErrors.ps1、Run-Acceptance.ps1（这些属 A 流）
- 本轮你独占：Test-TimeRollback.ps1、Test-FaultInjection.ps1
- 禁止 git pull/rebase/merge；禁止创建或合并 PR；只 commit + push 到 w2
- 每个任务独立闭环：实现 → dotnet build modules/apps/cli/JoinCode.csproj -c Debug（0 警告）→ 真机验收 → commit
- 真机验收必须启动 artifacts/bin/JoinCode/Debug/net10.0/jcc.exe，带超时监控（单条 60s 上限），断言退出码；
  不得用单元测试替代；异常/挂起/死锁要贴真实 stderr
- 验收脚本统一用 pwsh -NoProfile -File non_deliverables_tools/scripts/acceptance/<脚本>；脚本必须 30s 内结束
- 回拨/前跳用例要记录：设置的环境变量、命令、退出码、关键打点行、时间相关业务表现
- 完成后把真实命令与输出摘要填进 TASK171 §3，未覆盖路径必须写原因；commit 消息用「类型: 描述」中文

完成标准：TASK171 §2.2 五项的判据全部满足；C1–C3、D3 在 Run-Acceptance 里由 SKIP 变 PASS；
w2 上所有提交已 push；最后输出一份 ≤200 字交接摘要（提交列表 + 证据路径 + 未覆盖项）。
```

## 5. 合并与复核（用户操作 → A 流执行）

1. 用户将 `origin/w2` rebase 到 `w1`（或提供 commit 列表）。
2. A 流复核：`dotnet build`、全部 `Verify-*.py`、`Run-Acceptance.ps1` 全量跑一遍。
3. 全绿后由 A 流统一开 PR（auto-merge squash）并守 CI；红则 A 流修。

### 5.1 复核结果（A 流实跑，2026-12-03）

w2 的 `d8ce09c5b`、`3724e71ca`、`fbc4d3db2`、`5610e3421`、`06a644892`、`eb2811428` 已 rebase 到 w1，A 流逐项复核：

| 环节 | 命令 | 真实结果 |
|---|---|---|
| 编译 | `dotnet build modules/apps/cli/JoinCode.csproj -c Debug` | 已成功生成，**0 警告 0 错误**（84s） |
| 门禁 | 10 个脚本各带 30s 上限顺序执行（日志 `.xxx/logs/gates/*`） | 全部 exit=0：`nodes=258 services=830 consumers=120`、`手写工厂 0`、`停放 entries=0`、`profile=4 分片=10`、`capabilities=7 plugins=6 gated=2`、`工具与命令表面四表一致`、`手写注册 188/188` |
| 全量验收 | `pwsh -NoProfile -File non_deliverables_tools/scripts/acceptance/Run-Acceptance.ps1` | **PASS=41 FAIL=0 SKIP=1**（`.xxx/logs/acceptance/20261203-234035/summary.md`） |

- C1–C3 由 SKIP 转 PASS：C1 `wall-rollback count=1 activeMs=46`；C2 `suspended totalMs=21600056（≥3h）`；C3 `倒退=False 未处理异常=False`。
- 补 C4（w1 收尾）：`-p` 主路径经 `EngineSessionFactory` 也命中接缝 —— `EngineApplicationBuilder.BuildHost` 注册 `ClockSeam.Current`，`CreateSessionAsync` 首行驱动自检；真机 `JCC_TEST_CLOCK_ROLLBACK_MS=3600000 jcc -p hi` → stderr `[CLOCK] wall-rollback count=1 rollbackMs=3600000 activeMs=50`，exit=10（无凭据基线）。C4 PASS（`.xxx/logs/acceptance/20261204-002538-C4-p-path/stderr.txt`）。
- D3a–D3e 全 PASS：D3a/D3b exit=1 且 stderr 含 `[FAULT]` 与目标 ID；D3c exit=0 不误伤；D3e exit=10 且候选命中 `chat-pipeline:chat-timing-mw`；D3d 中位数 296ms/289ms。
- 剩余唯一 SKIP：**D2c**（客户端超时阈值由供应商配置决定且不可注入，硬超时会与真挂死混淆）。
- 复核结论：接缝在未设置环境变量时零开销（D3d/D4 基线耗时无变化，C 组未设置时 `[CLOCK]` 打点 0 条），无未处理异常；B 流改动未越界 A 独占地盘。

### 5.2 w1 收尾：`-p` 主路径接时钟接缝（2026-12-04）

B-1 的时钟接缝原先只挂在子命令入口（`RunSubCommandAsync`），`-p`/GUI/TUI 的会话主路径不经此处。收尾补齐：

| 环节 | 命令 | 真机结果 |
|---|---|---|
| 编译 | `dotnet build modules/apps/cli/JoinCode.csproj -c Debug` | 已成功生成，**0 警告 0 错误** |
| 接缝落点 | `EngineApplicationBuilder.BuildHost` 注册 `ClockSeam.Current`；`EngineSessionFactory.CreateSessionAsync` 首行驱动自检 | 未设置 `JCC_TEST_CLOCK_*` 时仍是 `TimeProvider.System`，自检一次静态判空返回 |
| C0–C4 | `pwsh -NoProfile -File non_deliverables_tools/scripts/acceptance/Test-TimeRollback.ps1` | 全 PASS；C4 `-p hi` + `ROLLBACK_MS=3600000` → `[CLOCK] wall-rollback count=1 rollbackMs=3600000 activeMs=50`，exit=10 |
| 全量 | `Run-Acceptance.ps1` | **PASS=42 FAIL=0 SKIP=1**（`.xxx/logs/acceptance/20261204-003405/summary.md`） |
| 台账 | `Scan-ManualServiceRegistrations.py` | 189 处 / 台账 189 处（引擎容器新增 1 处 TimeProvider 注册，`manual-services.yaml` 已同步抬基线） |

> 环境说明：w2 并行施工期间两次全量出现 D1/D2 SKIP（w2 的 Mock 占着 18099）与 A3 孤儿=1（w2 新起的 jcc 被计入）；w2 空闲窗口复跑得 42/0/1，且 `Test-MockStreams.ps1 -Port 18199` 单独复跑 D1/D2a/D2b/D2d 全 PASS。均为并行工作树的环境争用，不是本改动回归。

### 5.3 主干复跑（2026-12-04，含 #839/#840/#841）

| 环节 | 命令 | 结果 |
|---|---|---|
| 全量 | `Run-Acceptance.ps1` | **PASS=43 FAIL=0 SKIP=0**（`.xxx/logs/acceptance/20261204-012132/summary.md`） |
| D2c | hang + 两个超时环境变量 | `requests=1 exit=1 含 Stream idle timeout 两路均失败 无未处理栈 耗时 9410ms`；证据 `.xxx/logs/acceptance/20261204-012312-D2c-hang/stderr.txt` |
| 服务分类 | 八份 `services/*.yaml` | **98 条配置 / 158 个类型 / 830**（ADR 0179 去重，基线 98）；两道门禁绿 |

## 6. A 流自主决策记录

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策(A-1): 用「显式端点」而非「传了 --settings」作为跳过 Hub 的判据 -->
<!-- 原因: --settings 也常用于只带沙箱/UI 偏好；只有确实声明了 vendor endpoint 时才代表调用方自行选定供应商 -->
<!-- 替代方案: 一律按 --settings 非空跳过 Hub（会误伤仅用 settings 调策略的用户）；已否决 -->
<!-- 验证: Test-MockStreams D1/D2a/D2b/D2d PASS；默认无显式端点仍走 Hub；JCC_ENDPOINT 路径同样跳过 Hub ✅ -->

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策(A-2): 只在 DeepSeek.MockServer 入口包 try/catch，不改 KestrelMockServer 公共启动语义 -->
<!-- 原因: 端口占用需要进程级可读结局；公共类仍应把异常抛给宿主，避免测试框架失去失败栈 -->
<!-- 替代方案: 在 KestrelMockServer.StartAsync 内吞异常（会让所有调用方失去诊断信息）；已否决 -->
<!-- 验证: Test-ResourceErrors D4-1..D4-4 PASS；占用端口 exit=1 且 stderr 含两行 [FATAL] ✅ -->

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策(A-3): 两个门禁挂到 module-order job（该 job 已构建 jcc），不新建 job -->
<!-- 原因: Verify-Capabilities 需要 --dump-nodes、Verify-ToolSurface --live 需要 mcp_list，复用已有构建产物避免重复编译 -->
<!-- 替代方案: 新建独立 job 并再构建一次 CLI（CI 时长与配额翻倍）；已否决 -->
<!-- 验证: 本地两门禁 exit=0；workflow YAML 解析通过 ✅ -->

<!-- 🤖 Auto Decision: 2026-12-03 -->
<!-- 决策(A-4): JccEnvVar.ServicesDir 走源码生成器的 ToValue()，不保留字面量常量 -->
<!-- 原因: 环境变量名单一真相源；错误文案与读取点同源，改枚举即同步 -->
<!-- 替代方案: 常量指回枚举（留两处引用）；已否决 -->
<!-- 验证: 外部目录禁用零件 exit=10 且 [COMPOSE]/[SERVICE-PART] 命中；目录缺失 exit=1 文案含变量名 ✅ -->

<!-- 🤖 Auto Decision: 2026-12-04 -->
<!-- 决策: 时钟接缝在引擎侧用「BuildHost 注册 + CreateSessionAsync 自检」两处补齐，而不是让服务各自 new TestTimeProvider -->
<!-- 原因: TimeProvider 必须单源；引擎容器是 -p/GUI/TUI 的唯一组装点，挂在这里才能覆盖会话主路径，且未设置环境变量时等价于 System -->
<!-- 替代方案: 只改 CLI 子命令入口（-p 路径永远拿不到测试时钟）；已否决 -->
<!-- 验证: C0–C4 全 PASS，C4 证明 -p 命中 [CLOCK]；全量 PASS=42 FAIL=0 SKIP=1（D2c 不可注入）✅ -->

