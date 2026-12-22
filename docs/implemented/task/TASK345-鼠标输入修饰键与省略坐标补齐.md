# TASK345 — 鼠标输入修饰键、省略坐标与当前位置按下松开

- 状态：已完成（MCP 宿主层真机二值验收通过；CLI 层编译/策略/帮助已验证，运行时受非交互 Policy.Ask 限制未独立真机执行）
- 日期：2026-12-23
- 关联：TASK343（Computer Use 补齐）、TASK344（键盘选区 select_text）、FIX018（坐标回读校验）

## 背景

对照 Anthropic `computer_toolset_20260801` 的 17 成员逐参数核查，鼠标动作还剩三处能力差异：

1. **点击/拖拽不带修饰键**：Claude 的 click/drag 系列支持 `text` 修饰键（shift/ctrl/alt/super 或组合）；jcc 的 `key_press`/`scroll`/`hold_key` 早有 `modifiers`，但 `mouse_click`、`triple_click`、`mouse_drag`、`drag_with_hover` 没有，Shift+点击扩选、Ctrl+点击多选等做不到。
2. **点击坐标不可省略**：Claude 省略 coordinate 时在当前光标处点击；jcc 必填 x/y，需额外 move。
3. **按下/松开语义**：Claude `left_mouse_down/up` 在当前光标处按下/释放；jcc 虽已有 `mouse_click action=left_down/left_up`，但强制先移动到 x/y。

## 改动

- **开关**：新增 `MouseInputExtended`（`JCC_MOUSE_INPUT_EXTENDED`，默认 true，`parent: ComputerUseExtended`，关闭拒绝修饰键且 x/y 必填，旧行为不变）；同步 `JccFeatureFlag` / `JccFeatureFlags` / `flags.yaml`。
- **规范层**：`IDesktopInputService.ClickAsync/DragAsync` 增加 `KeyModifier modifiers`；`Win32DesktopInputService` 在动作前按下修饰键、`finally` 逆序松开，并把修饰键写入 `DesktopOperation.Modifiers`。
- **MCP 工具**：
  - `mouse_click`：x/y 可选（省略=当前光标）、新增 `modifiers`；
  - `triple_click`：x/y 可选、新增 `modifiers`；
  - `mouse_drag`：新增 `modifiers`；
  - `drag_with_hover`：新增 `modifiers`。
  - `left_down/left_up` 不传坐标时在当前光标处按下/松开（与 `mouse_move` 组合可完成任意鼠标选区）。
- **media CLI 层**：`MediaCommands` 同步 `--modifiers`、`--x/--y` 可选与当前位置按下/松开；`help.txt` 与 `resources/tools/policies/media.yaml` 登记新参数并刷新 `policy_trust.yaml`。

## 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| ClickAsync/DragAsync 修饰键（按下→动作→finally 松开） | DesktopInputToolHandlers / CompoundOperationToolHandlers / media CLI | ✅ | ✅ 真机 ON：Shift+点击扩选「爱12345鸡」（截图高亮+剪贴板一致，.xxx/cu-mouse-accept/on_shift_click.png/.txt）；动作后输入 a 为小写证明修饰键无残留（on_shift_release.txt） |
| 省略坐标=当前光标 | mouse_click / triple_click / media CLI | ✅ | ✅ 真机 ON：光标移至行尾、Ctrl+Home 后在行尾无坐标点击再输入 Z，结果为「我爱12345鸡Z」（on_omit_coord.txt） |
| left_down/left_up 在当前光标处（当前位置按下松开） | mouse_click action / media CLI | ✅ | ✅ 真机 ON：mouse_move→left_down→mouse_move→left_up 选中「爱12345鸡」，截图高亮+剪贴板一致（on_down_up_selection.png/.txt） |
| mouse_drag/drag_with_hover 修饰键 | DesktopInputToolHandlers / CompoundOperationToolHandlers / media CLI | ✅ | ✅ 真机 ON：`mouse_drag +shift` 输出成功且动作后无修饰键残留（on_drag_modifiers.txt；记事本 Shift+拖拽会触发其原生 Shift+点击/拖动文本行为，文本内容不作断言） |
| 开关 `MouseInputExtended` 二值 | flags.yaml + handlers + media CLI | ✅ | ✅ 关闭（JCC_MOUSE_INPUT_EXTENDED=false）：修饰键点击/拖拽与省略坐标均报错，普通带坐标点击仍成功（off.txt）；父开关 JCC_COMPUTER_USE_EXTENDED=false 同样拒绝（子随父关） |
| media CLI 层参数/帮助/策略 | MediaCommands + help.txt + policies/media.yaml + policy_trust | ✅ | ⚠️ 编译 0 错 0 警、JCC13002 参数读取通过、`jcc-tool-media.exe -h mouse_click` 显示新参数；非交互入口调用被 Policy.Ask 拒绝（与 TASK343 同一边界），未独立真机执行 |

## 真机记录（JCC_MOUSE_INPUT_EXTENDED 默认 ON，记事本位于 (200,120) 900x500）

```text
# ON Shift+点击扩选：Ctrl+Home→Right（光标在“我|”后）→ mouse_click x=450 y=182 modifiers=shift
鼠标click (450,182)+shift: 成功
截图: 蓝色高亮覆盖「爱12345鸡」；Ctrl+C 后剪贴板: 爱12345鸡
# 释放校验：Right 收束选区→输入 a→Ctrl+A/C 剪贴板: 我爱12345鸡a（小写，修饰键无残留）

# ON 省略坐标：光标移至 (450,182)，Ctrl+Home 后在行尾点击（无 x/y）→输入 Z
移动到 (450,182): 成功
鼠标click (450,182): 成功
剪贴板: 我爱12345鸡Z

# ON 当前位置按下/松开：mouse_move (228,182)→left_down（无坐标）→mouse_move (450,182)→left_up（无坐标）
鼠标left_down (228,182): 成功
鼠标left_up (450,182): 成功
截图: 蓝色高亮覆盖「爱12345鸡」；剪贴板: 爱12345鸡

# ON mouse_drag +shift / triple_click +shift
拖拽 (228,182)→(450,182)+shift: 成功
鼠标三击 (228,182)+shift: 成功

# OFF（JCC_MOUSE_INPUT_EXTENDED=false）
mouse_click x=450 y=182 modifiers=shift -> 鼠标修饰键已关闭（JCC_MOUSE_INPUT_EXTENDED=false）
mouse_click 无 x/y -> mouse_click 缺少坐标（x/y 必填；JCC_MOUSE_INPUT_EXTENDED=false）
mouse_click x=450 y=182（无修饰键）-> 鼠标click (450,182): 成功
triple_click 无坐标 -> triple_click 缺少坐标（x/y 必填；JCC_MOUSE_INPUT_EXTENDED=false）
mouse_drag modifiers=shift -> 鼠标修饰键已关闭（JCC_MOUSE_INPUT_EXTENDED=false）
drag_with_hover modifiers=shift -> 鼠标修饰键已关闭（JCC_MOUSE_INPUT_EXTENDED=false）

# 父开关 OFF（JCC_COMPUTER_USE_EXTENDED=false）
mouse_click x=450 y=182 modifiers=shift -> 鼠标修饰键已关闭（JCC_MOUSE_INPUT_EXTENDED=false）
mouse_click 无 x/y -> mouse_click 缺少坐标（x/y 必填；JCC_MOUSE_INPUT_EXTENDED=false）
```

## 局限

- 修饰键只在动作期间生效；若进程在 `finally` 前被强杀，系统修饰键状态可能残留（与 `key_press`/`scroll` 同）。
- `drag_with_hover` 的修饰键仅作用于拖拽阶段，弹出项点击为普通左键。
- CLI 层运行时真机执行受非交互入口 Policy.Ask 限制，与 TASK343 相同；本次以编译、分析器、帮助与策略门禁作为该层验证。
