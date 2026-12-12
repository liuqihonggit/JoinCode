# TASK217 真实用户走查第十三批（启动错误面板可执行恢复）

- 状态：已完成（2026-12-12）
- 走查面：启动配置错误面板的修复建议是否可直接执行。
- 起点基线：`9f6f54c7e`（TASK216 合并后）。
- 规矩继承 [ADR 0201](../adr/architecture/0201-real-user-experience-priority-and-evidence.md)。

## 1. 问题台账

| # | 真实输入 / 预期 | 修复前实际 | 级别 | 处置 |
|---|-----------------|-----------|------|------|
| 1 | 启动失败后用户应看到可直接执行的恢复动作 | 面板只让用户编辑 `settings.yml` / `auth.yml`；用户不知道在 jcc 内可以 `/login` / `/vendor` | P2（可操作性） | 已修 §2-1 |

## 2. 修复明细

### 2-1 启动错误面板补充 TUI 内恢复命令

`StartupErrorPrinter.Format` 在原有文件修改建议后追加：

`D. 也可在 jcc 内直接输入 /login {vendor} 补 key；或用 /vendor 切换供应商（无需手动改文件）`

保留原有 A/B/C 诊断路径（面向非交互/配置文件场景），新增 TUI 内可执行路径，避免「只能手改 YAML」的错觉。

## 3. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收 |
|----------|--------|--------|--------|
| 启动错误面板 D 建议 | `jcc` 启动失败输出 | ✅ | ✅ `StartupErrorPrinterTests` 9 项通过，新增 `Format_ContainsInAppRecoveryCommands` 断言 `/login openai` 与 `/vendor` |
| 编译 | NativeTui.Host | ✅ | ✅ 0 警告 0 错误 |

## 4. 残余

- 启动失败时 TUI 尚未进入，D 建议需要在用户重新运行 jcc 后执行；面板保留 A/B/C 文件路径作为兜底。