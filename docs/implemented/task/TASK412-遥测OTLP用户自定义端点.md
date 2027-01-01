# TASK412 — 遥测 OTLP 用户自定义端点

> 三要素登记: 见 [ADR 0269](../adr/architecture/0269-otlp-telemetry-user-defined-endpoint.md)（根因/触发条件/有效期以 ADR 为准）。

## 1. 目标

用户可配置自定义遥测服务器（OTLP 端点），客户端把 Span 追踪与指标经标准 OTLP 协议导出，运营方得以远程观测客户端运行状态（卡死/闪退的远程可见性留二期扩展位，见 ADR 0269 D5）。

## 2. 任务清单

- [x] `JccEnvVar` 新增 `JCC_TELEMETRY_OTLP_ENDPOINT` / `JCC_TELEMETRY_OTLP_PROTOCOL`
- [x] `TelemetryConfig.FromEnvironment` 读取端点与协议；DI 构造改单一拷贝构造（修漏拷 bug）
- [x] `TelemetryOtlpTransport` 枚举（grpc/http）
- [x] `OtlpTelemetryExporter`（OTel SDK 1.22.0，Tracer/Meter Provider 挂接现有 ActivitySource/Meter，信号路径拼接）
- [x] `OtlpTelemetryPlugin`（`plugins.yaml` 登记 `telemetry-otlp`，`required: false`，后台加载）
- [x] 缺端点启动诊断告警（消除原 `Otlp` 格式静默降级）
- [x] `Directory.Build.props` 集中版本 `OpenTelemetryVersion=1.22.0`
- [x] ADR 0269 + doc_metadata 登记

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `OtlpTelemetryExporter`（Infrastructure.Telemetry） | `TelemetryService.EnableOtlpExporter`（插件启用） | ✅ | ✅ 真机 stub 收到 /v1/traces 619B + /v1/metrics 468B protobuf，resource service.name=JoinCode |
| `OtlpTelemetryPlugin`（Plugins.Infrastructure） | `plugins.yaml` telemetry-otlp 条目 → `CapabilityPluginCatalog` 源生成工厂 | ✅ | ✅ `[CAPS-PLUGIN] telemetry-otlp=loaded mode=background` |
| 配置读取 `TelemetryConfig`（端点/协议/格式） | DI 单例（telemetry.yaml `service/TelemetryConfig`）→ 插件初始化判定 | ✅ | ✅ 关=0 请求；开=2 请求；缺端点=告警输出 |
| 静默降级修复 | 缺端点时启动诊断 | ✅ | ✅ `[Telemetry.Otlp] ... 未设置 JCC_TELEMETRY_OTLP_ENDPOINT`（JCC_DEBUGLOG=1） |
| 信号路径拼接 `BuildSignalEndpoint` | traces/metrics 分路径导出 | ✅ | ✅ 主机根端点自动补 `/v1/traces`、`/v1/metrics`；带路径端点原样 |

二值验收（同一输入、关→开各跑一次，AI 亲测）：

- 关（无 OTLP 环境变量）：`jcc doctor`，stub 0 请求。
- 开（`EXPORT=Otlp` + 端点 + http 协议）：同一命令，stub 2 请求（/v1/traces + /v1/metrics）。
- 未验证路径：gRPC 协议真机（默认协议，未起 gRPC 收集端）；Prometheus 格式（本期范围外，仍是空壳，属后续）。

## 4. 坑记录

- Roslyn 源生成器产物不落盘时（`EmitCompilerGeneratedFiles=false` 默认），`obj/generated/*.g.cs` 可能是历史调试残留，不能作为"生成器没跑"的证据——判断依据应是编译产物 DLL 本身。
- `jcc` 运行时依赖副本按构建顺序拷贝，改过底层工程后必须重建顶层入口工程刷新副本，否则真机跑的是旧依赖。
