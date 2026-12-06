# TASK158 — TUI 选择器回调的进程级证据（顺带修掉 Attach 断链）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 由 [TASK151](TASK151-供应商切换运行期生效.md) 的「TUI 供应商选择器走同一条链」这条断言派生。
> 那条断言此前只有单测支撑，缺「在选择器里按回车后下一轮请求真的换了」的进程级证据。
> **状态：已实施（2026-11-30）** —— 补证据时发现选择器根本打不开，先修 bug。

## 1. 为什么单测不够

`ModelPickerAssembly.ApplyModel` / `VendorPickerAssembly.ApplyVendor` 的单测是这么写的：
构造 `CommandPickerEngine`，`Attach(shell)`，然后直接调 `Apply*`。它证明的是
「调了这个方法之后共享 `ProviderConfig` 变了」，证明不了：

- 用户在选择器里按回车时，这个方法**真的被调用**；
- 调用之后**下一轮请求真的换了**（而不是下下次、或者只有内存变了）。

生产里的调用链是：
`ReplShell` → `PromptTransparencyEngine` → `ClarifyModeEngine` → `CommandPickerEngine`
（vendor）→ `CommandPickerEngine`（model）→ 回调。中间任何一层不转发，回调就是死代码。

## 2. 真机现场：选择器根本没出来

按 ConPTY 起 TUI，键 `/vendor`（**无参**）再回车，屏幕上是：

```
> /vendor

● === 可用供应商 ===
    openai ← 当前
    anthropic
    deepseek
    ...
```

也就是说 `/vendor` 走了**命令链**打印清单，选择器模态没出现。带参的 `/vendor anthropic`
（TASK156 验的那条）能生效，所以「TUI 里能切供应商」一直看着是好的。

## 3. 根因：装饰链的 Attach 断在中间层

`ReplShell` 只拿到最外层，选择器靠 `Attach(shell)` 拿外壳引用，写回自己的 `_shell` 字段；
`Submit` 里的拦截条件是 `_shell is not null && text.Trim() == command`。

三个装饰器的传播条件都写成**具体类型**：

| 位置 | 原写法 | 后果 |
|------|--------|------|
| `PromptTransparencyEngine.Attach` | `if (inner is CommandPickerEngine nested)` | inner 实际是 `ClarifyModeEngine` → **不传播** |
| `ClarifyModeEngine.Attach` | 同上 | 从未被调用（上一层就没传） |
| `CommandPickerEngine.Attach` | 同上 | `_shell` 恒为 `null` → `Submit` 永不拦截 |

TASK078 插入澄清层之前，链是 `transparency → picker`，类型判断刚好成立；
插入之后中间多了一层，两处判断同时失效。**命令本身照常执行**，所以症状是「选择器不出来」
而不是报错 —— 这也是它活了这么久没被发现的原因。

## 4. 修法：按能力传播，不按具体类型

新增 `IShellAttachable`（`native_tui/src/NativeTui.Core/repl/`），三个装饰器都实现它，
传播条件统一成 `if (inner is IShellAttachable nested) nested.Attach(shell);`。

为什么不是「把 `ClarifyModeEngine` 也加进两个类型判断」：那只是把层数写死一次，
下次再插一层（比如提示词透明化之外再加个开关层）同样会断。按能力传播，插入多少层都不会漏。

## 5. 验收

### 单测（`PickerAttachChainTests`，3 条，先红后绿）

| 用例 | 判据 |
|------|------|
| `Submit_ThroughThreeLayerStack_Should_OpenVendorPicker` | 三层装饰时清单提供者被调用一次；被消费的输入不落到命令链 |
| `Submit_ThroughFourLayerStack_Should_ReachInnerModelPicker` | 四层（vendor 包 model）时 `/model` 仍打开内层选择器，且不触发 vendor 清单 |
| `Submit_OtherInput_Should_PassThroughToInnerEngine` | 非拦截输入原样透传（防止「修好拦截、坏掉透传」） |

修复前：前两条红（列表提供者调用 0 次），第三条绿。

### 进程级（`task158_tui_picker_probe.py`，两场景 11 条全 PASS）

探针只做四件事：ConPTY 起 TUI、敲一轮、`/vendor`（或 `/model`）无参回车、方向键把焦点挪到目标行再回车、再敲一轮。
焦点位置**每步都从屏幕复核**（选择器行渲染形如 `❯ 2. anthropic`），不靠「按几次↓」的假设。

```
===== 场景 model =====
服务端观测：[{chat/completions, gpt-4o-mini}, {chat/completions, gpt-4o}]
磁盘 current：{'profile': 'openai'} / vendor.openai.model=gpt-4o
PASS  选择器里焦点落在了下一项（MODEL-B）
PASS  选择器确认后下一轮换模型（判决性）  (#2 model=gpt-4o)
PASS  磁盘上的 current.model 与请求里的一致

===== 场景 vendor =====
服务端观测：[{/chat/completions, gpt-4o-mini}, {/v1/messages, claude-sonnet-probe, x-api-key}]
磁盘 current：{'profile': 'anthropic'}
PASS  选择器里焦点落在了目标供应商行  (focus=anthropic)
PASS  选择器确认后协议实现换成 Anthropic（判决性）  (#2=/v1/messages)
PASS  默认模型跟随新供应商  (#2 model=claude-sonnet-probe)
PASS  profile 已持久化到 settings.json
```

三处独立事实互相印证：**屏幕**（模态出现 + 焦点落在目标行）、**服务端**（协议路径 / 模型 / 认证头）、
**磁盘**（`current.profile`、`vendor.<供应商>.model`）。缺任一处都可能是「看着换了其实没换」。

## 6. 如实记录的边界

- 探针只覆盖「选择器确认」这一条路径，**没覆盖** Esc 取消、effort 区左右键调档
  （那些有单测，但没有进程级证据）。
- `JCC_ENDPOINT` 在探针里是钉住的（切供应商不改端点），所以 vendor 场景验的是协议/模型/认证头，
  端点跟随由 [TASK157](TASK157-切换时端点按用户配置解析.md) 的 `endpoint` 场景负责。
- 盘上 `model` 键落在 `vendor.{当前供应商}.model`（`ConfigKeyRegistry.Path` 含 `{profile}` 占位），
  不在 `current.model` —— 读错位置会得到「磁盘没写」的假红，探针里已注明。
