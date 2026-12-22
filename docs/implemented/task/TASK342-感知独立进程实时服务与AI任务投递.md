# TASK342 感知独立进程实时服务与 AI 任务投递

- 状态：completed
- 日期：2026-12-22
- 关联：[ADR 0244](../adr/architecture/0244-perception-daemon-independent-process.md)、[DSG078](../design/DSG078-感知推荐决策闭环与AB实验设计.md)、[TASK340](TASK340-万物皆后台纳入感知工厂主动与被动感知.md)

## 目标

1. 真正落地独立进程 `jccperception.exe`，由 `jcc` 按子开关 `PerceptionDaemon` 拉起，与查询进程 PID 不同。
2. AI 可通过 `jcc perception watch add|list|remove` 把持续观察任务存入感知工厂；daemon 实时评估文件/进程/Git 条件，达标事件经感知工厂 `daemon` provider 注入 ReAct。
3. 保持本地快路径不等待 daemon；daemon 不可达时 provider 显式降级。
4. 开关 `Perception` → `PerceptionDaemon` 二值真机验收（关闭 → 开启），并补静态门禁/属性测试。

## 清单

- [x] P1 契约：daemon DTO/routes/端口推导与 JSON 上下文（Abstractions）
- [x] P2 独立进程：HTTP 服务、watch 注册表状态机、实时评估循环、持久化与空闲清理
- [x] P3 AI 投递：`jcc perception watch add|list|remove` 与 `daemon status`
- [x] P4 工厂接入：`daemon` provider/source、`PerceptionDaemon` 开关、父子层级、参数目录
- [x] P5 构建发布：slnx/JoinCode 构建复制/publish.ps1/AOT 发布校验
- [x] P6 真机二值验收：关闭→开启同输入对比、独立 PID、watch 达标注入与台账、清理
- [x] P7 门禁/单测/文档回填与 PR CI

## 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| daemon 进程/HTTP 契约 | PerceptionRuntimeFactory / PerceptionCommand | 是 | 是（独立 PID + appDataHash 校验） |
| `daemon` provider/source | QueryEngine 感知收集 | 是 | 是（关闭无 daemon、开启注入必达事件与台账） |
| `PerceptionDaemon` 开关 | providers.yaml / 工厂过滤 | 是 | 是（off/on/父开关关闭/degrade 四场景） |
| watch 投递与实时达标 | `<perception>` 注入 + 台账 | 是 | 是（armed→triggered、remove、TTL 清理） |

## 真机验收记录

命令（真实执行）：

```powershell
python non_deliverables_tools\scripts\Verify-PerceptionDaemonFlow.py --workdir .xxx\e2e\perception-daemon-run2 --timeout 90
```

原样输出（关键行）：

```text
[INFO] appdata_hash=6f1578dd daemon_port=45173
[OK] prep: CLI 自动拉起 daemon 且健康返回 appDataHash 一致
[OK] prep: watch add 成功返回 watchId/armed
[OK] prep: watch 先武装后达标（armed → triggered，记录 triggeredSeq）
[OK] prep: daemon 为独立进程（PID 与 CLI 不同且健康响应含 PID）
[OK] prep: 结束 daemon 后端口不可达（状态已落盘）
[INFO] off: exit=0 requests=1 ledger=13
[OK] off: provider 列表不含 daemon 且无 daemon wired 日志
[OK] off: 请求不含 watch 达标事件/主题
[OK] off: 台账无 daemon.watches_active 规则
[OK] off: 未拉起 daemon 进程（隔离 appdata 端口不可达）
[INFO] on: exit=0 jcc_pid=62060 requests=2 ledger=27
[OK] on: provider 列表含 daemon 且日志 daemon wired available=True
[OK] on: 查询端自动拉起 jccperception（started pid 日志）
[OK] on: daemon 独立进程 PID ≠ jcc PID
[OK] on: 快照读取到 1 个 watch 句柄与 1 个达标事件
[OK] on: mock 请求包含 <perception> 必达事件与 watch 标记
[OK] on: 台账记录 daemon.watches_active 评估 met/watch-triggered
[OK] on: 对同一输入与 off 产生开关差异（off 无注入，on 注入）
[INFO] parent-off: exit=0 requests=1
[OK] parent-off: 进程正常结束且总开关关闭日志存在
[OK] parent-off: 未创建感知 Session、无 daemon wired 日志
[OK] parent-off: 不拉起 daemon、请求不含 watch 事件、台账不新增
[INFO] degrade: exit=0 requests=1
[OK] degrade: 不可达端点不阻塞查询（exit=0，模型请求照常完成）
[OK] degrade: provider 仍装配但源显式 [降级] 感知源 daemon
[OK] cleanup: watch remove 返回 removed=true
[OK] cleanup: 移除后 watch 列表为空
[OK] cleanup: 短 TTL watch 到期自动清理（列表不再包含）
[OK] 感知独立进程（自动拉起/独立 PID/二值开关/必达注入/降级/清理）真机验收通过
```

单测/属性测试（真实执行）：

```text
dotnet test modules\cognition\brain_other_tests\Brain.Other.Tests.csproj -c Debug --no-build --filter "FullyQualifiedName~Core.Tests.Query.Perception"
已通过! - 失败: 0，通过: 104，已跳过: 0，总计: 104，持续时间: 468 ms
```

门禁：`Verify-PerceptionCatalog.py`、`Verify-FeatureFlagCatalog.py`、`Verify-JccaRegulation.py`、`Verify-DocMetadata.py`、`Verify-StyleGate.py` 均通过。证据目录：`.xxx/e2e/perception-daemon-run2/`（含 `independent-process-evidence.json`、off/on/degrade 请求与台账）。