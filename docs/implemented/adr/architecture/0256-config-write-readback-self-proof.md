# 0256. 配置写入口写后重读自证

> 根因：配置写入曾出现「接口返回成功、重启后还是旧值」——`JccChatSession.UpdateVendorProfileModelAsync` 把 YAML `settings.yml` 按 JSON 改写、写死 `~/.jcc`（TASK377 桌面走查发现），同类隐患是共享写入口的写路径与读路径不对称（序列化字段、YAML↔JSON 转换、DPAPI 加密与编码、文件占用）。原防线靠「每个新增 GUI 动作的人记得补一条独立重读测试」，依赖记忆且只覆盖被测路径，TUI/Slash 同入口不受保护。
> 触发条件：新增或修改写用户配置（`settings.yml` / `auth.yml` / `vendors.yml`）的代码或共享写入口的序列化/加密/编码；在 GUI Host 直接写文件时适用；非配置数据（会话、附件、偏好、`dsh-settings.yml`）不适用。
> 有效期：2027-12-28（到期复审；条件变化即重估）

- 状态：accepted（2026-12-28）
- 关联：[ADR 0176](../state_machine_serialization/0176-guard-config-yaml-migration.md) · [ADR 0185](../engineering_ci_test/0185-defense-in-depth-acceptance-method.md) · [ADR 0255](0255-custom-vendor-profile-and-shared-store.md) · [TASK377](../../task/TASK377-供应商登录引导与自定义供应商档案连接测试落地.md)

## 1. 决策

### D1 把「写成功 = 重读读得回来」放进共享写入口，而不是每个调用方的测试

共享写入口写盘后立即用**生产读路径**独立重读并比对写入值；读不回或不一致就失败（抛异常/返回 `false`），不把失败伪装成成功。

| 写入口（L1 共享层） | 重读器（生产读路径） | 判定 |
|---|---|---|
| `ConfigurationService.SetAsync` / `RemoveAsync` | `ConfigLoader.LoadSettingFromSettingsJsonAsync` | 写入值回读相等 / 删除后回读为 `null` |
| `ConfigLoader.SaveApiKeyToJccAsync` / `RemoveApiKeyFromJccAsync` | `LoadStoredApiKeyAsync`（DPAPI 解密后明文） | 等于写入明文 / 删除后为空 |
| `VendorProfileStore.SaveCustomAsync` / `RemoveCustomAsync` | `LoadCustomFromDirectoryAsync`（YAML → 归一档案） | 档案 `display_name/protocol/api_key_env_var/endpoint/model/effort/models_endpoint` 全等 / 删除后清单不含该供应商 |

- 新动作只要走这些入口就自动获得保证，不再要求为每个 GUI 动作单独补重读测试；契约测试只守入口往返（`JccChatSessionSettingsPersistenceTests`、`VendorProfileStoreTests`）。
- `SaveCustomAsync` 的「定义已写、密钥失败」由 `SaveApiKeyOrExplainAsync` 包成面向用户的 `VendorValidationException`：明确告知 `vendors.yml` 已保存、`auth.yml` 失败，可重试；调用方不用自行拼状态。
- 异常口径：`VendorValidationException` 给用户可读消息（GUI `vendors/rejected`、TUI 命令展示）；`InvalidOperationException` 给配置服务/凭据写回失败，由 `DshWebHost.HandleRpcAsync` 兜底为 `rpc/exception`。

### D2 GUI Host 不得绕过共享写入口直接写用户配置文件

- `Verify-GuiHostConfigIo.py` 增第二类规则：Host 生产代码的写调用（`WriteAllText(Async)` / `WriteAllBytes(Async)` / `AppendAllText(Async)` / `EditFileAsync` / `File.WriteAll*|Create|Open|Replace`）与用户配置线索（`SettingsFilePath` / `AuthFilePath` / `GetVendorsFilePath` / `settings|auth|vendors` 的 `yml/json`）出现在同一语句窗口（±120 字符，覆盖跨行调用）即违规；`ci-architecture.yml` 与 `pre-commit` 共用该脚本。
- Host 的配置写入点收敛为 `JccChatSession.*`（设置）、`DshCredentialStore`（凭据）、`DshLoginGuideCatalog`（供应商档案），全部委托共享入口。

### D3 这是纵深防御，不是通用文件校验

只针对用户配置、只在写入口做、不加哈希/版本指纹、不校验非配置数据——重读走真实读路径，替代的是更贵的「用户重启后才发现配置丢了」的排查成本。

## 2. 替代方案

| 方案 | 放弃原因 |
|---|---|
| 每个新增 GUI 动作都写一条「独立重读」契约测试 | 依赖人记得写；只覆盖有测试的路径，TUI/Slash 走同入口却不被覆盖；漏写时仍是「接口成功、重启发现」 |
| 只做静态门禁禁止 Host 解析/写配置 | 门禁只能证明「走没走共享入口」，证明不了共享入口写出去的格式下次读得回来 |
| 写后在内存里再序列化/反序列化一次 | 绕过真实文件与编码/DPAPI/YAML 转换路径，不是独立重读，测不出落盘不兼容 |
| 给配置文件加校验和或版本指纹 | 过度防御：配置只有 KB 级，重读比对已足够且无额外格式负担 |

## 3. 后果

- 正面：三个共享写入口的「成功」承诺包含「重读读得回来」，TUI/GUI/Slash 同享；新增配置动作无需记测试；GUI 写入点固定为 3 个入口。
- 负面：每次配置写入多一次文件读取（低频、KB 级）；入口失败时调用方必须让动作失败，不能吞掉异常。
- 中性：正常路径行为不变（写后读得回即通过）；`dsh-settings.yml`（GUI 自有设置）与会话/附件/偏好等非配置数据不受此约束。
