# TASK344 — 键盘精确文本选区 select_text（字体宽度无关）

- 状态：已完成（真机二值验收通过）
- 日期：2026-12-23
- 关联：TASK343（Computer Use 补齐）、FIX018（坐标回读校验）

## 背景

真机验证「记事本输入文字 → 选中局部子串 → 截图/剪贴板核对」暴露两类问题：

1. **坐标拖拽选区的宽度陷阱**：`type_text` 输入「我爱炒鸡 / 我爱12345鸡」后用 `mouse_drag` 按实测字形边界拖动可准确选中「爱炒」「23」；但按统一等宽假设计算坐标时，中文 16px、数字约 8–9px 的宽度差异导致选错——实测期望「23」却选中「123」。
2. **键盘选区组合键失效**：`key_press`/`hold_key` 发送方向键、Home/End 等扩展键未带 `KEYEVENTF_EXTENDEDKEY`，Shift+方向键只移动光标不建立选区（`Shift+End` 后截图无高亮，复制不更新剪贴板）；带该标志的独立 SendInput 对照可正常选中。

## 改动

- **扩展键标志修复（规范层 + CLI 层）**：`Win32DesktopInputService.BuildKeyInput` 与 media CLI `MediaCommands.SendKey` 对扩展虚拟键（0x21–0x28 方向/Home/End/PgUp/PgDn、Insert、Delete、PrintScreen、Win/Apps、小键盘除号、NumLock、右 Alt/右 Ctrl）置 `KEYEVENTF_EXTENDEDKEY`；新增 `IsExtendedVirtualKey` 纯方法。
- **一步选区工具 `select_text`**：`DesktopInputToolHandlers.SelectTextAsync` → Ctrl+Home 回文本头 → 右移 `start` → 按住 Shift 右移 `length`；`length` 必填、`start` 可选默认 0；非法区间直接报错不发键；受 `ComputerUseExtended` 总开关门控（关闭返回「select_text 已关闭」）。纯逻辑 `BuildSelectTextSteps` 单测覆盖。
- 仅 MCP host 层（同 clipboard_read/write 先例）；`ComputerUseExtended` 描述同步补 select_text。

## 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|---|---|---|---|
| `select_text(start,length)` + `BuildSelectTextSteps` | DesktopInputToolHandlers（MCP host） | ✅ | ✅ 真机 ON：任务1 `[1,3)` 高亮「爱炒」且剪贴板=爱炒；任务2 `[3,5)` 高亮「23」且剪贴板=23（.xxx/cu-select-accept/task1_aichao.png、task2_23.png、on_task1/2.txt）；OFF 返回「select_text 已关闭」 |
| 扩展键 `KEYEVENTF_EXTENDEDKEY` | Win32DesktopInputService.BuildKeyInput + MediaCommands.SendKey | ✅ | ✅ 修复前 Shift+End/Shift+Right 仅移光标无选区；修复后高亮+剪贴板一致（独立 SendInput 无/带标志对照复现同一差异） |
| 单测 | Hands.Tests | ✅ | ✅ IsExtendedVirtualKey 分类 / BuildKeyInput 扩展标志 / BuildSelectTextSteps / SelectTextAsync 非法区间与按键序列 |

## 真机记录

```text
# 任务1（select_text）
select_text start=1 length=2 -> 已选中字符区间 [1,3)（2 字符）
截图: 蓝色高亮仅覆盖「爱炒」；Ctrl+C 后剪贴板: 爱炒

# 任务2（select_text）
select_text start=3 length=2 -> 已选中字符区间 [3,5)（2 字符）
截图: 蓝色高亮仅覆盖「23」；Ctrl+C 后剪贴板: 23

# 开关关闭（JCC_COMPUTER_USE_EXTENDED=false）
select_text -> execution_failed: select_text 已关闭（JCC_COMPUTER_USE_EXTENDED=false）

# 拖拽选区对照（修复前已完成）
任务1 mouse_drag (551,371)->(583,371) 高亮爱炒，剪贴板=爱炒
任务2 mouse_drag (577,371)->(594,371) 高亮23，剪贴板=23；按统一宽度坐标 (567->599) 误选成 123
```

## 局限

- `start`/`length` 按文本头起的 UTF-16 码元计，对应右方向键步数；BMP 中文/英文/数字一致，代理对字符（emoji 等）不适用。
- 键盘导航依赖目标控件支持标准编辑键；非编辑控件行为由应用决定。
