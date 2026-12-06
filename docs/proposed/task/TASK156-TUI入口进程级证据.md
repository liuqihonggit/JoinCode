# TASK156 — TUI 入口的进程级证据（`/model` 与 `/vendor` 真的影响下一轮请求）
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 承接 [TASK150](TASK150-运行时换模型与set_model接入.md) §7「未验：TUI 的选择器」与
> [TASK151](TASK151-供应商切换运行期生效.md) §8。
> 状态：已实施（2026-11-28），两个场景 PASS。

## 1. 为什么要单独验

`control_request/set_model`（SDK）与 `-p` 里的 `/model`（slash）都已有进程级证据，但 TUI 走的是另一条链路：
ConPTY 键入 → REPL 输入框 → 命令分派 → 同一份 `WorkflowConfig`。
「最终都调了 `IFastModeService.SetPrimaryModel`」是**同源推断**，不是证据 —— 输入框层完全可能吞掉、
排队或改写这条命令（本探针第一次跑就真的吞了）。

## 2. 探针

```bash
python non_deliverables_tools/scripts/task156_tui_entry_probe.py                 # /model
python non_deliverables_tools/scripts/task156_tui_entry_probe.py --scenario vendor # /vendor
```

构成：mock 服务端（记录每个请求的 `model` 与协议路径）+ `winpty.PtyProcess` 起 TUI（120×40）+ `pyte` 读屏。
步骤：发一条消息 → 等这一轮真跑完 → 敲命令 → 再发一条消息 → 比对服务端观测。

依赖：`pip install pywinpty pyte`（脚本缺依赖时退出码 2 并给安装命令）。

## 3. 结果

| 场景 | 观测 | 判据 |
|------|------|------|
| `/model gpt-4o` | `[{'model':'gpt-4o-mini'},{'model':'gpt-4o'}]` | 第二条请求就是新模型 |
| `/vendor anthropic` | `[{'path':'/chat/completions'}, {'path':'/v1/messages','x_api_key':True}]` | 协议实现换了，且带上 Anthropic 认证头 |

## 4. 三个坑（都是「不修就跑不出来」，不是环境噪声）

1. **起点模型必须显式给。** TUI 用 `settings.json` 里的 profile 模型，环境变量 `JCC_MODEL` 不生效；
   第一次跑起点是 `gpt-5.6-sol`，和要切的模型无关，判据直接失效。改成 `jcc --model gpt-4o-mini`。
2. **交互式主代理默认开轮次闸门（`JCC_ROUND_GATE=auto`）。** 它要求模型收尾前调 `round_gate` 工具，
   桩服务端不会调，于是每轮重试 6 次后强制结束（屏幕出现「轮次闸门连续 6 次未通过」），
   第二句话再也没机会发出去。探针里显式 `JCC_ROUND_GATE=off`。
3. **必须等这一轮真跑完再敲命令。** TUI 在「Composing…」期间会把键入排到下一轮，
   命令就变成「下一轮的第一句话」—— 屏幕上能看到命令回显，但它没有被执行。
   判定用「服务端请求数不再增长 + 屏幕无 Composing」，不是固定 sleep。

另一个观察：桩响应缺 `usage` 时，流式回退装饰器会判为不完整并重试（同一轮出现多条请求）。
这会让「第 N 条请求」的下标断言全部失准，因此断言改成「最后一条请求」。补上 `usage` 后一轮一条。

## 5. 仍未验

- **选择器回调路径**（`ModelPickerAssembly.ApplyModel` / `VendorPickerAssembly.ApplyVendor`）：
  `/vendor` 无参在 TUI 里是列表输出，不是选择器；选择器由 UI 快捷键进入，本探针没有驱动那一层。
  这一层目前由单测锁「委派给同一个切换服务」（`VendorPickerAssemblyTests`），进程级未验。
- **hub / bridge 入口**：未驱动。

## 6. 2026-11-30 复跑

同一脚本两个场景在本轮改动（供应商切换的协议前置拒绝 / effort 降级 / `/vendor` 输出端点）后仍全过：

```
/model 场景  ['gpt-4o-mini' → 'gpt-4o']
/vendor 场景 ['/chat/completions' → '/v1/messages' + x-api-key]
```

§5 的两项仍未变：选择器回调层（由单测锁「委派给同一个切换服务」）与 hub/bridge 入口没有进程级证据。
本轮新增的 `task151_vendor_switch_probe.py --scenario protocol` 走的是 `-p/stream-json` 入口，
不能替代 TUI 选择器那一层。
