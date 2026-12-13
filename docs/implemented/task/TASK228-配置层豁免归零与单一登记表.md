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

## 8. 补充：CI 抓到一次假绿（同日）

PR 建好后 CI 红了：`unit-tests / Unit - gui-core` 与 `gui-host` 失败，`NativeGui.Core` 报 6 个 `CS8604` + 60 个分析器错误 —— 而本地「全量」是 0 警告 0 错误。

### 8.1 根因是漏验，不是漏删

「全量」一直指的是 `build/sln/JoinCode.slnx` 一个解决方案（**226** 个工程）。仓库实际有 **274** 个，差集 48 个：`cli_nodes/groups/**` 13、生成器 5、`native_gui` 4、`native_tui` 10、探针/基准 6 等，各自走自己的 `.slnx`。23 个 `.slnx` 的并集覆盖 **268** 个。

教训：**删除豁免只在项目被编译时才有验证价值**。工程不进构建，删掉它的豁免等于写一条永不执行的断言，而且表格看起来很干净。

### 8.2 补做的工作

| 项 | 内容 |
|---|---|
| 构建覆盖门禁 | 新增 `Verify-BuildCoverage.py`：274 个工程必须属于某个 `.slnx` 或进白名单（带理由 / 防僵尸 / 防冗余）；反向检查 `.slnx` 幽灵条目。两个反证均生效 |
| 第二种逃逸口 | `TreatWarningsAsErrors=false` 共 8 处 → 7 处是僵尸（删掉 0 错误），1 处改 `WarningsNotAsErrors` 精确降级 |
| 真实缺陷 | 22 处 `CS8600/8601/8602/8603/8604/8619`，全在 `cli_nodes/groups/*/private` 与 `simd_vector_verify` |
| 序列化上下文 | `DshJsonContext.Default.GetTypeInfo` 的 4 处调用收敛为 `TypeInfoOf`，未注册类型显式失败并指名 |
| 既存缺陷 | `modules/async_primitives/module.slnx` 有重复条目，**整个文件无法解析** —— 该模块此前从未被构建 |
| 门禁自身缺陷 | 「理由注释」原看 `PropertyGroup` 前 10 行，可借用邻居注释；改为检查块内 |
| 门禁在 CI 全红 | 接入 gate job 后 16 条登记**全被判成僵尸** —— 登记表路径强制全小写（MSBuild 不支持 `OrdinalIgnoreCase`），而 `os.path.exists(小写路径)` 在 Windows 通过、Linux 不通过；改为先建全仓小写路径索引再比对 |
| CI 接入 | `ci-architecture.yml` 的 gate job 增加两个静态门禁；`pre-commit` 钩子同步（1s） |

### 8.3 修正后的验收

- **23 个 `.slnx` 全部 0 警告 0 错误**（这才是「全量」的定义，本地约 5 分钟）
- 项目级 `NoWarn` **118 → 0**；`TreatWarningsAsErrors=false` **8 → 0**
- 登记表 **16 条**（10 结构性接受 + 6 欠账）
- 构建覆盖：274 个工程 / 23 个 `.slnx` 覆盖 268 / 白名单 6 个
- 分析器测试 333/333

### 8.4 新增欠账

- `NativeGui.Core.Tests` / `NativeGui.Host.Tests`：365 处 `xUnit1051`（测试未传 `TestContext.Current.CancellationToken`），此前被 csproj 的 `NoWarn` 压着。
- `NativeGui.Core` 的 `web_host/` 平铺 342 个文件，超 40 上限 8 倍，待按 dsh / terminal / agent / session 拆目录。
