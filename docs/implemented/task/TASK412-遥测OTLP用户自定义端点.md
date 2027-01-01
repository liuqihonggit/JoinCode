# TASK412 — 遥测 OTLP 用户自定义端点

> 三要素登记: 见 [ADR 0269](../adr/architecture/0269-otlp-telemetry-user-defined-endpoint.md)（根因/触发条件/有效期以 ADR 为准）。

## 1. 目标

用户可配置自定义遥测服务器（OTLP 端点），客户端把 Span 追踪与指标经标准 OTLP 协议导出；卡死与闪退经旁观者（jccperception 看门狗）与启动补报远程可见（二期，ADR 0269 D5/D6）。

## 2. 任务清单

### 一期（OTLP 导出）

- [x] `JccEnvVar` 新增 `JCC_TELEMETRY_OTLP_ENDPOINT` / `JCC_TELEMETRY_OTLP_PROTOCOL`
- [x] `TelemetryConfig.FromEnvironment` 读取端点与协议；DI 构造改单一拷贝构造（修漏拷 bug）
- [x] `TelemetryOtlpTransport` 枚举（grpc/http）
- [x] `OtlpTelemetryExporter`（OTel SDK 1.22.0，Tracer/Meter Provider 挂接现有 ActivitySource/Meter，信号路径拼接）
- [x] `OtlpTelemetryPlugin`（`plugins.yaml` 登记 `telemetry-otlp`，`required: false`，后台加载）
- [x] 缺端点启动诊断告警（消除原 `Otlp` 格式静默降级）
- [x] `Directory.Build.props` 集中版本 `OpenTelemetryVersion=1.22.0`
- [x] ADR 0269 + doc_metadata 登记

### 二期（看门狗 + 补报）

- [x] `PerceptionDaemonWatchKinds.HeartbeatStale` 契约 + `PerceptionWatchProbe` 停滞评估（缺失/停滞达标，缺失即不存活）
- [x] `WatchdogTelemetryReporter`（daemon 侧触发上报 OTLP logs，端点从环境变量继承，未配置不上报）
- [x] `HeartbeatWatchdogPlugin`（主进程心跳文件 5s + 首拍立即写，投递 heartbeat_stale watch 15s 间隔 24h TTL，卸载移除 watch）
- [x] `OtlpLogReporter`（crash dump 启动补报，`.reported` 标记，10s 预算 5 份上限）
- [x] 开关：`PerceptionWatchdog`（flags.yaml + 枚举 + 门面属性）、参数 `PerceptionDaemon.WatchdogStaleMs`（默认 60000）
- [x] `plugins.yaml` 登记 `telemetry-heartbeat-watchdog`（required: false，后台加载）
- [x] Prometheus 格式告警降级（消除第二处静默退化）

## 3. 四列验收表

### 一期

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `OtlpTelemetryExporter`（Infrastructure.Telemetry） | `TelemetryService.EnableOtlpExporter`（插件启用） | ✅ | ✅ 真机 stub 收到 /v1/traces 619B + /v1/metrics 468B protobuf，resource service.name=JoinCode |
| `OtlpTelemetryPlugin`（Plugins.Infrastructure） | `plugins.yaml` telemetry-otlp 条目 → `CapabilityPluginCatalog` 源生成工厂 | ✅ | ✅ `[CAPS-PLUGIN] telemetry-otlp=loaded mode=background` |
| 配置读取 `TelemetryConfig`（端点/协议/格式） | DI 单例（telemetry.yaml `service/TelemetryConfig`）→ 插件初始化判定 | ✅ | ✅ 关=0 请求；开=2 请求；缺端点=告警输出 |
| 静默降级修复 | 缺端点时启动诊断 | ✅ | ✅ `[Telemetry.Otlp] ... 未设置 JCC_TELEMETRY_OTLP_ENDPOINT`（JCC_DEBUGLOG=1） |
| 信号路径拼接 `BuildSignalEndpoint` | traces/metrics 分路径导出 | ✅ | ✅ 主机根端点自动补 `/v1/traces`、`/v1/metrics`；带路径端点原样 |

### 二期

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `HeartbeatStale` watch kind（契约+探针） | daemon Tick 评估 | ✅ | ✅ 停滞分支 `stale:…ms` 与缺失分支 `heartbeat-missing` 均触发；正常心跳 `armed/fresh` 不误报 |
| `WatchdogTelemetryReporter`（daemon） | heartbeat_stale 触发时上报 | ✅ | ✅ 开=stub 收到 `/v1/logs` 715B JSON；关（无端点）=触发但 0 新请求 |
| `HeartbeatWatchdogPlugin`（插件） | plugins.yaml telemetry-heartbeat-watchdog → 宿主加载 | ✅ | ✅ 开=启动诊断 + `heartbeat/{pid}.json` 立即落盘 + watch 注册重试；关（`JCC_PERCEPTION_WATCHDOG=false`）=跳过启动、无心跳文件 |
| `OtlpLogReporter`（Infrastructure.Telemetry） | OtlpTelemetryPlugin 端点就绪后补报 | ✅ | ✅ 开=2 份 dump 推 `/v1/logs`（1903B/695B）+ `.reported` 标记；关=0 请求无标记 |
| Prometheus 告警降级 | `TelemetryPlugin.InitializeAsync` | ✅ | ✅ 开=启动输出「未接线…导出已停用」；关=零输出 |

强类型收口（TASK396/常量分类门禁驱动）：`TelemetryConfig.OtlpEndpoint`/`ServiceVersion` → `EndpointUrl`/`SemanticVersion` 值对象，daemon 端点链路同步 `EndpointUrl`；时长/预算常量 → `Duration`；心跳路径 → `FilePath`；插件 `Version` 收敛为基类虚拟默认（独立版本线才覆写）。**EndpointUrl 启用消费场景登记**：遥测 OTLP 端点配置链路（TelemetryConfig → OtlpTelemetryExporter/OtlpLogReporter/WatchdogTelemetryReporter），真机验收见本表与 ADR 0269 §2。

二值验收（同一输入、关→开各跑一次，AI 亲测）：见 ADR 0269 §2 二期表。
未验证路径：gRPC 协议真机（默认协议，未起 gRPC 收集端）；daemon 触发上报的 gRPC 端点形态（logs 仅 JSON 通道）；GUI/TUI 宿主下看门狗行为（与 doctor 同插件链路，预期一致）。

## 4. 坑记录

- Roslyn 源生成器产物不落盘时（`EmitCompilerGeneratedFiles=false` 默认），`obj/generated/*.g.cs` 可能是历史调试残留，不能作为"生成器没跑"的证据——判断依据应是编译产物 DLL 本身。
- `jcc` 运行时依赖副本按构建顺序拷贝，改过底层工程后必须重建顶层入口工程刷新副本，否则真机跑的是旧依赖。
