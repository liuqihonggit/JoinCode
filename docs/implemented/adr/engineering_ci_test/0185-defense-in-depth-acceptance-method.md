# 0185. 纵深防御验收方式（运行逻辑／数据／录制／用户／方案检索／computer use）

> 根因：编译通过、单元测试通过，都不能证明功能可用：DI 可能失效，进程可能卡死，退出码可能被内部 Environment.Exit 覆盖，边缘条件可能根本没有被走到。验收必须纵深防御——每一层能自动拦截的就地拦截，拦不住的才下沉，用户介入是最后一道防线，而不是第一发现人。
> 触发条件：涉及「纵深防御验收方式（运行逻辑／数据／录制／用户／方案检索／computer use）」相关代码、配置、流程或文档变更时适用；正文前提与当前项目/版本/技术栈不满足时不得套用（0241 第三十八条）。
> 有效期：2027-12-22（到期复审；条件变化即重估）

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口；目录地图与场景索引见该文件）
> 🔗 **上游**: [ADR 0080](0080-manual-exe-testing-guide.md)（手动 exe 测试）、[TASK170](../../../proposed/task/TASK170-P5-纵深防御验收基座与GIF录制.md)（验收脚本基座）

- 状态：accepted
- 日期：2026-12-06
- 决策者：项目负责人
- 适用范围：所有交付前功能验收 — CLI/exe、MCP 工具、TUI/GUI、SDK、数据与配置变更

## 背景

编译通过、单元测试通过，都不能证明功能可用：DI 可能失效，进程可能卡死，退出码可能被内部 `Environment.Exit` 覆盖，边缘条件可能根本没有被走到。验收必须纵深防御——每一层能自动拦截的就地拦截，拦不住的才下沉，用户介入是最后一道防线，而不是第一发现人。

本 ADR 把用户提出的六类验收要求固化为项目验收标准，并绑定到仓库里已有的机制与脚本。

## 决策

### 1. 运行逻辑验收

#### 1.1 实际启动 exe，走 CLI 真实路径

- 必须实际启动 exe（`artifacts/bin/JoinCode/Debug/net10.0/jcc.exe`），通过启动参数 / `mcp_call` 触发目标路径。
- 任何出错、异常栈、DI 失效、卡死、死锁，一律判不通过。
- **不得用单元测试作为挡箭牌**：单元测试只能作补充证据，不能替代真机运行。

#### 1.2 启动超时监控 + 异常退出码断言

- 每次启动都必须带硬超时（exe 探针默认 60s；静态检查脚本 30s，见 AGENTS.md「短任务脚本必须 30 秒内结束」）。
- 超时按失败处理（`exit=124`），避免把卡死当成「挂起 / 再等等」。
- 必须显式断言退出码属于期望集合；非 0、崩溃码（如 `-532462766`）、被 `Environment.Exit` 覆盖的退出码都要能识别。

#### 1.3 生命周期边界防御与攻击

- **开关早退攻击**：关闭首节点、关闭末节点、关闭能力、注入幽灵节点、制造互斥冲突，断言早退发生在预期位置，且有证据（请求计数、落盘、日志）证明没有「假装成功」。
- **边缘条件正确性**：空输入、超长输入、特殊字符、重复操作、极小终端（`COLUMNS=20 LINES=5`）、非 tty、关闭窗口，逐项确认行为正确，而不是崩溃或静默。

#### 1.4 时间回拨

- 用时钟接缝验证墙钟回拨与前跳（`JCC_TEST_CLOCK_OFFSET_MS` / `ROLLBACK_MS` / `JUMP_MS`，实现见 `ClockSeam` / `TestTimeProvider`）。
- 判据：活跃时长不倒退、超时不误判、后台任务不被误杀、无死循环。

#### 1.5 mock 数据流、异常流、崩溃埋点、真实流量录制回放

- 通过开关注入 mock 出口/入口（MockServer，ADR 0077），覆盖正常流与异常流：HTTP 500、畸形 JSON、超时（hang）、断连。
- 用故障注入（`JCC_FAULT_AT`）在零件级制造非正常崩溃，断言 fail-closed、错误含目标 partId、不产生半装配。
- **真实流量录制与回放交给工具**：真实链路跑一遍并留存可回放样本；回放不依赖外部服务，能稳定复现同一路径。

#### 1.6 资源错误与 UI 错误

- 资源错误：只读目录、文件被独占锁、端口占用、profile/配置目录缺失，必须给出可读错误并明确退出，不允许未处理异常栈。
- UI 错误：TUI 非 tty、极小终端、关闭窗口；GUI 启动、布局、焦点、退出。渲染错位、遮挡、焦点丢失、无响应都算缺陷。

#### 1.7 埋点验收（边缘条件的最后手段）

- 边缘条件无法通过正常行为到达、单元测试也难以覆盖时，用**唯一打印助记符**（`Diag.WriteLine("[TAG] ...")` + `JCC_DEBUGLOG=1`）证明代码路径命中。
- 助记符必须全仓唯一、可 grep；验收报告必须附命中日志，否则视为未验证。

#### 1.8 CI 偶发失败（flaky）的受控重试

- 背景：PR #882 的 CI 出现 `Host.Tests` 1/1490 偶发失败，本地 1494 全绿无法复现，
  重跑 job 后通过。4 路并发（`ci-test-shards.sh`）下慢机的资源竞争是常见根因。
- `ci-test-shards.sh` 对**失败分片自动重跑一次**，但必须守三条红线，不允许借重试掩盖真红：
  1. 首次失败的测试名 + `Error Message` + 栈帧必须先原样输出（CI log 是唯一现场）；
  2. 重跑仍失败 → 判定真红，退出码 1，附两次证据；
  3. 重跑通过 → 输出 `[FLAKY] ... 建议治理该测试或标记 Category=Flaky` 警告，退出码 0。
     `build` 模式不重试（编译错误确定性）；`SHARD_RETRY=0` 可关闭重试做裸跑对比。
- 配套验收：`Test-CiShardRetry.ps1` 用 fake dotnet 覆盖五场景（确定通过 / 真失败 /
  首次失败二次通过 / 关闭重试 / `parallelism=1` 串行），断言退出码与证据输出，
  已注册进 `Run-Acceptance.ps1` 默认套件。
- 覆盖范围（2026-12-06 全覆盖）：Linux 与 Windows 的 `unit-tests` job **都走** `ci-test-shards.sh`，
  仅并发度不同（Linux 4 / Windows 1 保持串行以避开进程争节点）。此前 Windows 是 workflow
  内联的 `dotnet test` 循环、不享受重试，是覆盖盲区；现已统一，两种 OS 的 flaky 都能自证。
- 定位 flaky 根因仍优先于重试：`--filter "Category!=Flaky"` 已由 CI 使用，治理方向是
  把墙钟断言改确定性（见 PR #883），重试只是兜底 + 留证据，不是替代治理。

#### 1.9 任务文档状态门禁（文档账实一致）

- 背景：TASK078 的 proposed 文档标着 ⏳「待实施」，但代码早在 PR #527/#529 完成。
  根因是状态用自由文本写成十几种样子（implemented / 已实现 / in-progress / 调研中…），
  机器无法判定，**提示打勾必然退化**。按用户要求「严格加脚本而不是提示」建立门禁。
- 单一真相源：每份 `docs/proposed/task/*.md` 顶部的 `<!-- TASK-STATUS … -->` 块
  （`status` / `evidence` / `updated`，部分完成用 `partial: true`）。
- 双向校验（`Check-TaskDocStatus.py`，R0–R7）：
  - 正向：status=完成 → evidence 必须有以 `(#N)$` 精确匹配的已合并 PR，**防虚标**；
  - 反向：git log 有 `^(feat|fix): … TASKxxx … (#N)$` 合并提交但文档标未完成 → FAIL，
    **防 TASK078 类滞后**（实测发现 TASK065/071/104 共 5 份真实滞后，已补证据）；
  - 内部：status=完成但表格仍有 `⏳` → FAIL（说明文字里的 ⏳ 不算）；
  - 棘轮：改动过的文档缺状态块 → FAIL；存量无块只 WARN，动一次补一次，只进不退。
- 不可绕过：CI 的 `task-doc-gate` job 在 `ci.yml` **无条件运行**——detect 的
  `non-docs=false` 会让纯文档 PR 跳过所有测试 job，门禁若挂在那后面就能靠"只改文档"绕过。
- 迁移：`Migrate-TaskDocStatus.py` 保守迁移 141 份存量（不明示完成的一律标进行中，
  不因 git 里出现引用就虚标）；当前全仓 0 FAIL / 0 WARN / 846 条规则 PASS。
- 验收：`Test-TaskDocGate.ps1` 六 CASE（全仓清洁 + 四类变异 + CI 配置），
  走正式入口 `Run-Acceptance -Suites Test-TaskDocGate` **6/6 PASS**。

### 2. 数据层面

- **数据一致性**：写入前后一致、重启后仍存在（持久化）、双通道读取一致（命令返回 vs 直接查存储）、并发与重复操作不产生半写入。
- **格式一致性**：统一 JSON 结构（`error` / `message` / `data` / `meta`），`message` 非空，字段类型与命名稳定；跨命令一致，不出现大小写、时间格式、编码（UTF-8 无 BOM）、行尾分叉。
- **品味数据**：空数组 vs `null`、`0` vs 缺失、排序稳定性、重复项、截断，都要按契约确认，不能「看起来对」就放过。

### 3. 录制 GIF

- **实际启动时先开始录制，再进行操作**，保证动作、界面元素连贯；禁止先操作后补录。
- 使用 FFmpeg 录制（或项目内等价的 `Record-RunGif.ps1`：Win32 抓帧优先，文本帧降级）；产物落 `.xxx/records/<case>.gif`。
- 判据：帧数 > 10、首帧在启动前或启动瞬间、可正常播放；录制失败必须非 0 退出并打印原因，禁止静默产出空文件。

### 4. 用户验收

- **尽可能不依赖用户验收**：能自动证明的必须自动证明。
- 只有在主观体感、环境/凭据、无法自动化时才让用户查看；给用户的是明确复现步骤 + 观察点 + 已取证结果，避免问题扩大化。
- 用户不应成为第一发现人：提交用户验收前，命令、输出、证据必须齐全。

### 5. 按工程 / 解决方案类型检索验收方案

- 动手前先检索该工程 / 解决方案类型的既有验收方案，避免细节遗漏：
  - 真机 CLI：[ADR 0080](0080-manual-exe-testing-guide.md)；MockServer：[ADR 0077](0077-mockserver-jcc-joint-testing.md)；GUI 异步：[ADR 0082](0082-gui-async-test-avalonia.md)；E2E 脚本：[ADR 0083](0083-e2e-script-mode-spec.md)；工具全量：[ADR 0149](0149-tool-full-coverage-validation-two-layer.md)；验收脚本基座：[TASK170](../../../proposed/task/TASK170-P5-纵深防御验收基座与GIF录制.md)。
- 新工程类型没有现成方案时，先写验收方案再开工，不允许「边做边想验收」。

### 6. 使用 computer use 工具实际操作

- GUI / 桌面类交付必须用 computer use 工具真实操作（点击、输入、滚动、切换、关闭），不能只看截图、日志或代码。
- 操作前先观察（截图 / snapshot），操作后再观察确认状态变化；异常对话框、焦点丢失、渲染错位、无响应都判缺陷。
- 用户原文写作「compose use」，本 ADR 按 computer use（桌面 / 浏览器控制工具）执行。

## 落地映射

| 验收要求 | 现有机制 / 脚本 | 证据位置 |
|---|---|---|
| 启动探针、超时、退出码 | `non_deliverables_tools/scripts/acceptance/Invoke-ExeProbe.ps1` | `.xxx/logs/acceptance/<yyyyMMdd-HHmmss>/` |
| 总入口 | `Run-Acceptance.ps1 -Profile base -Cases ...` | `summary.json` / `summary.md` |
| 开关早退攻击 | `Test-SwitchEarlyExit.ps1`（B1–B5） | 请求计数、`[ORDER]` / `[CAPS-PLUGIN]` 日志 |
| 生命周期 | `Test-Lifecycle.ps1`（A1–A4） | 退出码、孤儿进程、`.lock` 残留 |
| 时间回拨 | `Test-TimeRollback.ps1` + `ClockSeam` / `TestTimeProvider` | `[CLOCK] wall-rollback` / `suspended` |
| mock 正常/异常流 | `Test-MockStreams.ps1` + MockServer（ADR 0077） | `requests` 计数、stderr |
| 故障注入 | `Test-FaultInjection.ps1` + `FaultInjection` | `[FAULT]` + partId |
| 资源 / UI 错误 | `Test-ResourceErrors.ps1` / `Test-TuiBounds.ps1` | 退出码 + 可读错误 |
| GIF 录制 | `Record-RunGif.ps1` | `.xxx/records/<case>.gif` |
| 埋点 | `Diag.WriteLine` + `JCC_DEBUGLOG=1`（ADR 0080） | 命中日志 |
| GUI 实际操作 | computer use 工具 | 操作前后截图 + 录像 |

## 验收完成定义（DoD）

1. 真机命令与真实输出原样贴出（不得总结成「通过了」）。
2. 成功、失败、边界三类路径各有记录；未验证路径必须列原因。
3. 超时与退出码断言有记录，不出现「卡住当挂起」。
4. 涉及数据：一致性、格式一致性证据齐全。
5. 交互类：GIF / 截图 / 录像证据齐全，且从启动前开始录制。
6. 边缘条件：埋点助记符命中日志附上。
7. 用户介入仅作为最后一道防线，且给出可执行步骤。

## 替代方案

| 方案 | 否决理由 |
|---|---|
| 只跑单元测试 | 无法覆盖进程启动、DI、卡死、退出码、真实 IO |
| 只保证编译通过 | 编译通过不等于功能可用 |
| 让用户手工验收代替自动验收 | 用户成为第一发现人，问题扩大化 |
| 用截图代替计算机实际操作 | 发现不了焦点、时序、交互与无响应 |
| 事后补录 GIF | 动作与界面不连贯，无法作为证据 |

## 后果

- 单次验收耗时上升，但缺陷在交付前暴露，回滚成本下降。
- 新验收脚本必须复用 `non_deliverables_tools/scripts/acceptance/` 基座，不得各写一套。
- 验收记录必须落 `.xxx/`，不得污染仓库根目录。

## 相关文档

- [ADR 0080](0080-manual-exe-testing-guide.md) 手动测试 exe 与测试执行规则
- [ADR 0077](0077-mockserver-jcc-joint-testing.md) MockServer + jcc 联合测试
- [ADR 0082](0082-gui-async-test-avalonia.md) GUI / 异步 UI 测试
- [ADR 0083](0083-e2e-script-mode-spec.md) E2E 脚本模式
- [ADR 0149](0149-tool-full-coverage-validation-two-layer.md) 工具全量验证两层架构
- [TASK170](../../../proposed/task/TASK170-P5-纵深防御验收基座与GIF录制.md) 纵深防御验收基座与 GIF 录制
