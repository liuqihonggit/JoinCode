# TASK228 — 配置层豁免归零与单一登记表

- 状态：已完成
- 日期：2026-12-13
- 关联：ADR 0210、ADR 0209（代码层豁免归零）、TASK227
- 触发：用户「代码变得严格，不要有东一块西一块的豁免和例外，我最讨厌就是例外」之后的自查

## 1. 起点：上一轮的漏账

ADR 0209 曾声称把 58 个 csproj 的 CS1591 字符串手术收敛完毕。自查发现 `modules/llm/**` 下**19 个项目仍在用三连变体**：

```xml
<NoWarn>$(NoWarn.Replace(';CS1591', '').Replace('CS1591;', '').Replace('CS1591', ''))</NoWarn>
```

上一轮的迁移脚本只匹配单次 `.Replace`，静默跳过。**这一条必须先修，不能带进 PR。**

## 2. 归零实验

不再逐个判断「这条豁免还有没有用」，而是把 118 处 `NoWarn` 全部删除，清理所有 `obj/`，重新全量构建。

### 2.1 结果

| 类别 | 数量 | 结论 |
|---|---|---|
| `NU5104` 僵尸 | 41 | 清 obj 重建后一次都没出现，全仓也无显式预发布引用 |
| `RS2007` 僵尸 | 6 | 对应项目根本不报该错 |
| 三连字符串手术 | 19 | 转 `<RequireXmlDocs>true</RequireXmlDocs>` |
| 真实缺失（暴露后修复） | 8 类 52 处 | 见下表 |

### 2.2 暴露并修复的真实问题

| 错误 | 数量 | 修法 |
|---|---|---|
| `CS8603` | 18 | `VisitClassDeclaration` 返回类型改 `SyntaxNode?`（Roslyn 重写器允许返回 null 表示删除节点） |
| `IL2026/IL3050` | 10 | ① Minimal API 端点显式转 `RequestDelegate`；② 启用 `EnableConfigurationBindingGenerator`；③ `JsonArray.Add` 用非泛型重载 |
| `CS8604` | 2 | `?? string.Empty` / `?? "命令行参数解析失败"` |
| `CS1573` | 5 | 补 `<param>` |
| `NU1510` | 4 | 中央注入策略与传递依赖重叠，全局声明 |
| `JCC10002` | 2 | 16 个测试文件移入 `services/` 子目录 |
| `RS1038/RS1041` | 44 | 分析器测试宿主的固有限制，登记 |

## 3. 三个机制性坑（写进 ADR，勿重犯）

1. **restore 不导入 `Directory.Build.targets`** → `NU*` 码写登记表等于没写。
2. **属性值里的 `@(Item)` 在求值阶段不展开** → 会变成字面量字符串，必须用逐条 `Condition`。
3. **属性函数不支持枚举参数** → `StartsWith(x, OrdinalIgnoreCase)` 报 MSB4185，只能两侧小写。

## 4. 反证记录

`Mcp.csproj` 删除 `NU5104` 后编译仍绿，一度误判机制生效。**把登记的码改成不存在的码再编译，也是绿的** —— 才确认 NU5104 本来就不产生。

最终用 `IDE0007` 做反证：从登记表移除后立刻出现 88 个错误，恢复后归零，机制确认生效。

## 5. 交付物

**新增**

- `build/Suppressions.props` — 唯一登记表，11 条（9 结构性 + 2 欠账）
- `non_deliverables_tools/scripts/Verify-NoWarnCentralized.py` — 门禁（散落 / 僵尸 / restore 码 / 重复前缀 / 缺理由）
- `non_deliverables_tools/scripts/Audit-NoWarnInventory.py` — 全量盘点（迁移用）
- `non_deliverables_tools/scripts/Migrate-DropProjectNoWarn.py` — 归零迁移（保留「一处管一层」）
- ADR 0210

**修改**

- `Directory.Build.targets` — 导入登记表
- `Directory.Build.props` — `NU1510` 全局策略 + 原因
- `modules/generators/Directory.Build.props` — 显式关闭 Roslyn 发布跟踪（RS2000/2001/2002/2007/2008），删除 18 个 `AnalyzerReleases.*.md`
- 99 个 csproj — 删除 118 处 `NoWarn`
- 8 个源文件 — 修复归零后暴露的真实缺陷
- `modules/storage/vault_memdir_tests/` — 16 个测试文件移入 `services/`，同步 `lock-primitive-baseline.txt`
- `non_deliverables_tools/scripts/_fix_release_tracking.py` — 发布跟踪格式转换（表格不带首尾竖线、修历史 `\r` 截断）

## 6. 验收

- 全量 `dotnet build build/sln/JoinCode.slnx -t:Rebuild` → **0 警告 0 错误**（严格模式）
- 关闭 `TreatWarningsAsErrors` 的完整诊断扫描 → **0 警告 0 错误**（确认没有靠「失败中断」隐藏的诊断）
- 分析器测试 **333/333**
- `Verify-NoWarnCentralized.py` → 通过（11 条，均有理由、路径有效、无 restore 码）
- `Verify-NullForgivingBudget.py` → 生产 0 处，测试 1909 处 / 529 文件（基线同步）
- `Verify-AnalyzerRuleIds.py` → 116 条规则、零重号

## 7. 遗留

- `NativeTui.Host` 的 `CS0436`：需改生成器类型命名（影响全部消费项目），记为欠账。
- CLI 的 140 处 `JCC9001`：其中约半数来自命令实现未下沉到 Engine，记为欠账。
- `Verify-WarningSuppression.py` 的 DEBT 从 55 降到 25，剩余为层级策略（测试工程 `Task.Delay` 类）。
