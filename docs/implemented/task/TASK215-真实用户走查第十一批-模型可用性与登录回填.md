# TASK215 真实用户走查第十一批（模型可用性与登录回填）

- 状态：已完成（2026-12-12）
- 走查面：Hub `/v1/models` 的凭据可用性标注、TUI 模型选择器描述、未登录提交的输入保护。
- 起点基线：`5369488f6`（TASK214 合并后）。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)：只认真实入口、无复现不修、P0→P3 排序。

## 1. 环境真值

| 项 | 真机状态 |
|----|----------|
| `~/.jcc/auth.yml` | 五个供应商键均为空值 |
| 唯一凭据 | 环境变量 `DEEPSEEK_API_KEY`（User + Process），上游 401 invalid |
| Hub `/config/default` | `loggedIn=false`，`credentialShortHint` 已下发 |
| Hub `/v1/models` 修复前 | 56 个模型全部没有可用性字段，客户端无法区分「有 Key」与「Key 被拒」 |

## 2. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|-----------|------|------|
| 1 | 模型目录应告诉客户端哪些供应商当前不可用 | `/v1/models` 只有 name/provider/context_window，56 个模型看起来完全一样 | P2（继续骗人） | 已修 §3-1 |
| 2 | 模型选择器应能看到「无可用凭据」描述 | `ModelCatalog` 只读内置 `AvailableModels`，丢弃了 `IModelConfigLoader` 的 Description | P2（选错模型） | 已修 §3-1 |
| 3 | 未登录提交被拦截后，用户修好凭据应能直接重发 | 输入框已清空，只能从历史找回原文 | P2（丢失输入） | 已修 §3-2 |

## 3. 修复明细

### 3-1 Hub `/v1/models` 增加 `available`

- `HubModelInfo` 新增 `available`（旧 Hub 缺省 `true`，保持兼容）；`HandleModelsAsync` 用 `UsableProviderNames()` 按供应商标注。
- 客户端 `HubModelInfo` 同步字段；`ApplyHubModelsToConfigLoader` 给不可用模型的 `Description` 写「无可用凭据（Key 未配置或已被上游拒绝）」。
- `ModelCatalog.GetModelsForProvider` 合并 `IModelConfigLoader` 的 Description，TUI 模型选择器能够展示该说明（内置目录不再完全覆盖配置描述）。

### 3-2 未登录提交回填输入

`SubmitController` 在登录门拦截时，把原文本 `FillInput` 回输入框并刷新建议：用户修好凭据后可直接按 Enter 重发，不用从历史翻回。

## 4. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| Hub `/v1/models` 的 `available` | Hub API / 客户端 | ✅ | ✅ `Hub.Tests`：新增 `Models_MarksProvidersWithoutUsableCredential`，provider-a 无 Key = false、provider-b 有 Key = true |
| 模型描述合并 | TUI 模型选择器 | ✅ | ✅ `NativeTui.Host.Tests` 191 passed；目录描述合并链路编译通过 |
| 登录门输入回填 | TUI 提交 | ✅ | ✅ `NativeTui.Tests` 78 项相关测试通过，新增 `NotLoggedInSubmit_RestoresInputForRetry` |
| 编译 | Hub / Engine / JoinCode / NativeTui.Host | ✅ | ✅ 0 警告 0 错误 |

## 5. 未验证与残余风险

- TUI 模型选择器的真实可视化需要最新 Hub + TUI 同时启动；本批用单元测试覆盖数据链路，最终真机截图待补。
- `/model` 未登录仍被登录门拦截（TASK214 §5 遗留）。
- `/v1/models` 的 `available` 只按会话内 `_rejectedKeys` 判定；Hub 重启后需重新拉模型触发 401 才能得到拒绝状态。