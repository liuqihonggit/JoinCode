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

### D5 扩展位（二期，未实现）

- 卡死/存活：卡死进程无法自己上报，须服务端按心跳缺失推断（周期心跳指标）或由 `jccperception.exe` 感知 daemon 作本地看门狗补报。
- 闪退：`UnhandledException` 崩溃快照先落盘、下次启动补报（OTLP logs 信号），比崩溃瞬间同步 POST 可靠。
- 两者均不得进一期主路径；实现时按本条例触发条件复审本 ADR。

## 2. 验收记录（真机二值）

- 关（无 OTLP 配置）：stub 收集端 0 请求，无 `[Telemetry.Otlp]` 诊断输出。
- 开（`EXPORT=Otlp` + `http://127.0.0.1:4318` + http 协议）：stub 收到 `POST /v1/traces`（619B）与 `POST /v1/metrics`（468B），`application/x-protobuf`，resource `service.name=JoinCode`。
- 开但缺端点：启动诊断输出 `[Telemetry.Otlp] JCC_TELEMETRY_EXPORT=Otlp 但未设置 JCC_TELEMETRY_OTLP_ENDPOINT，OTLP 导出未启用`。
- 详细四列表见 [TASK412](../../task/TASK412-遥测OTLP用户自定义端点.md)。
