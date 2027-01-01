# 0269. 遥测 OTLP 导出与用户自定义遥测服务器

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 根因：仓库遥测采集面完整（`TelemetryService` 基于 `ActivitySource`/`Meter`，16 个管线 TelemetryHook，crash dump 本地落盘），但导出面是空壳——`TelemetryConfig.ExportFormat` 枚举里的 `Otlp`/`Prometheus` 与 `OtlpEndpoint` 字段全仓库零消费点，无 OpenTelemetry SDK 依赖，选 `Otlp` 会静默退化成 `None`；所有运行状态数据只落在用户本地（console/JSONL/crash-dumps），运营方无法远程得知客户端存活、卡死与闪退。
> 触发条件：为遥测增加远程导出通道（自定义遥测服务器/服务端口）、新增导出格式、或扩展 crash/心跳上报语义时适用。
> 有效期：2027-12-31（到期按 0241 第四十一条复审，条件变化即重估）
>
> 上位规范：[JCC-A 条例 0241](0241-jcca-project-style-regulation.md) · [ADR 0098 万物皆插件] · [ADR 0179 服务零件 ID 单一来源]

- 状态：accepted（2027-01-02）
- 日期：2027-01-02
- 决策者：项目负责人

## 1. 决策

### D1 OTLP 标准协议，不手写导出

- 引入官方 `OpenTelemetry` + `OpenTelemetry.Exporter.OpenTelemetryProtocol`（版本号集中登记 `Directory.Build.props` 的 `OpenTelemetryVersion`，当前 1.22.0）。OTLP 是 protobuf 契约，手写编解码是昂贵替代操作且需跟随上游演进。
- OTel .NET SDK 恰好挂在 `TelemetryService` 底层已有的 `ActivitySource`/`Meter` 原语上（`AddSource`/`AddMeter` 同名单订阅，与自建 `ActivityListener` 并存），**核心采集层与 16 个 TelemetryHook 零改动**。

### D2 插件化 + 可逆 + 开关层级

- 导出器 `OtlpTelemetryExporter`（`Infrastructure.Telemetry`）持有 Tracer/Meter Provider；`OtlpTelemetryPlugin`（插件域）按配置启用/禁用，与 `TelemetryPlugin`（控制台）同构。所有权归 `TelemetryService`（`Enable/DisableOtlpExporter`），避免插件域持有 IDisposable 拥有字段（JCC9301）。
- 开关层级：总开关 `JCC_TELEMETRY_ENABLED` → 子开关 `JCC_TELEMETRY_EXPORT=Otlp` → 端点 `JCC_TELEMETRY_OTLP_ENDPOINT`（可选协议 `JCC_TELEMETRY_OTLP_PROTOCOL` = grpc 默认 / http）。缺端点必须启动诊断告警（`Diag.WriteLine` + logger），禁止静默降级。

### D3 信号路径拼接

- SDK 对自定义 `Endpoint` 不补默认路径（真机实测打到 `/`），导出器按信号拼接：主机根端点自动补 `v1/traces`/`v1/metrics`；用户已写路径（自建收集端自定义路由）原样使用（`BuildSignalEndpoint`）。

### D4 配置映射单一拷贝点

- `TelemetryConfig` 的 DI 构造与 `FromEnvironment` 共享唯一私有拷贝构造，禁止手抄字段清单——曾因 DI 构造漏拷 `OtlpEndpoint` 导致端点静默丢失（真机二值验收发现），结构性消除该类回归。

### D5 卡死旁观者（jccperception 看门狗，二期已实现）

结构性事实：卡死的进程无法自己上报，闪退进程不可信任自己上报。因此「远程得知卡死/闪退」必须有旁观者，本仓库现成的旁观者是 `jccperception.exe` 感知独立进程（ADR 0244），不引入新进程形态。

- 主进程侧（`HeartbeatWatchdogPlugin`，插件域）：周期写心跳文件 `~/.jcc/runtime/heartbeat/{pid}.json`（5s，首拍立即写），并向 daemon 投递 `heartbeat_stale` watch（目标=心跳文件，Value=停滞阈值 `PerceptionDaemon.WatchdogStaleMs`，默认 60000ms；间隔 15s；TTL 24h）。正常卸载同步收尾：写 `"state":"exiting"` 终态心跳、有界等待 watch 移除的 DELETE 发出——异常退出/卡死时两者都缺失，由 daemon 旁观触发。
- daemon 侧：新增 watch kind `heartbeat_stale`（文件缺失或停滞超阈值即达标，与 `file_changed` 语义相反）。触发时若继承到 `JCC_TELEMETRY_OTLP_ENDPOINT`，经 OTLP logs JSON 上报到 `{端点}/v1/logs`（`WatchdogTelemetryReporter`）；上报前读心跳文件，带 `"state":"exiting"` 终态即判正常退出（DELETE 丢失的兜底），跳过远端上报只留本机记录。未配置端点则只落本机快照（AI 经 perception snapshot 可见），不发起网络请求。OTLP logs JSON 构造在 daemon 与 `OtlpLogReporter` 两处各自直白实现（daemon 不引 OpenTelemetry SDK，保持依赖最小），格式变更须同步两处。
- 开关层级：`JCC_PERCEPTION`（总）→ `JCC_PERCEPTION_WATCHDOG`（子，默认开）→ 依赖 `JCC_PERCEPTION_DAEMON`（关闭则旁观者不存在，插件跳过）。

### D6 闪退补报（OTLP logs，二期已实现）

- `OtlpLogReporter`（`Infrastructure.Telemetry`）：启动时扫描 `~/.jcc/runtime/crash-dumps/crash_*.json` 中无 `.reported` 标记者，整份 dump JSON 作为一条 ERROR log 上报 `/v1/logs`，成功写 `<文件名>.reported` 标记，失败保留待下次启动重试（最多 5 份、10s 预算，端点不可达即停轮询）。
- 由 `OtlpTelemetryPlugin` 在 OTLP 端点就绪后触发；短命 CLI 进程不阻塞（fire-and-forget，通常无待报 dump 零开销）。
- Prometheus 格式告警降级：`EXPORT=Prometheus` 是 pull 模型需常驻 metrics 端口，短命 CLI 拉不起端口——启动诊断告警并停用导出，禁止静默退化（与 D2 缺端点告警同款）。

### D7 二期不做（明确边界）

- 心跳文件周期清理（每次会话遗留一个 `{pid}.json` 小文件，量级可忽略）；watch 超 24h TTL 的长会话续约；服务端侧聚合/告警规则——均属运营侧职责，客户端不越界。

## 2. 验收记录（真机二值）

### 一期（OTLP 导出）

- 关（无 OTLP 配置）：stub 收集端 0 请求，无 `[Telemetry.Otlp]` 诊断输出。
- 开（`EXPORT=Otlp` + `http://127.0.0.1:4318` + http 协议）：stub 收到 `POST /v1/traces`（619B）与 `POST /v1/metrics`（468B），`application/x-protobuf`，resource `service.name=JoinCode`。
- 开但缺端点：启动诊断输出 `[Telemetry.Otlp] JCC_TELEMETRY_EXPORT=Otlp 但未设置 JCC_TELEMETRY_OTLP_ENDPOINT，OTLP 导出未启用`。
- 详细四列表见 [TASK412](../../task/TASK412-遥测OTLP用户自定义端点.md)。

### 二期（看门狗 + 补报）

| 场景 | 开侧 | 关侧 |
|---|---|---|
| Prometheus 告警 | `EXPORT=Prometheus` 启动输出「未接线（pull 型导出需常驻 metrics 端口），导出已停用」 | 无配置时零输出 |
| 心跳看门狗 | doctor 启动输出 `[HeartbeatWatchdog] 启动 pid=…`，`heartbeat/{pid}.json` 立即落盘，daemon 未运行时 watch 注册按 30s 重试 | `JCC_PERCEPTION_WATCHDOG=false` 输出「开关关闭，跳过启动」，本 pid 无心跳文件 |
| 看门狗触发上报 | daemon（继承端点）对 heartbeat_stale watch 触发 → stub 收到 `POST /v1/logs`（715B JSON）；文件停滞分支 `stale:…ms`、缺失分支 `heartbeat-missing` 均触发；正常心跳保持 `armed/fresh` 不误报 | daemon 无端点时 watch 照常触发（本机快照可见），stub 0 新请求 |
| 正常退出防误报 | doctor 退出后心跳文件终态 `"state":"exiting"`；watch 移除 DELETE 有界同步等待；exiting 文件触发的 watch（`stale:1336ms`）stub 0 上报，同条件 running 停滞文件上报 1 条——兜底与真报双向成立 | — |
| crash 补报 | 待报 dump 经 `/v1/logs` 上报（2 份，1903B/695B JSON），`.reported` 标记落盘，下次启动跳过 | 无端点时 0 请求、无标记 |
