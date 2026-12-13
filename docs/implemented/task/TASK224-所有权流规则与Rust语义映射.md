# TASK224. 所有权流规则与 Rust 语义映射

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 🔗 **依据**: [ADR 0206](../../implemented/adr/engineering_ci_test/0206-rust-ownership-semantics-subset-in-csharp.md)、[ADR 0205](../../implemented/adr/engineering_ci_test/0205-analyzer-feature-switches-and-ratchet.md)

- 状态：done
- 日期：2026-12-13
- 目标：把 Rust 所有权语义中「编译期可判定」的那一半映射到 C# 分析器，补齐「资源实例所有者基数」这一维，且不增加 IDE 卡顿。

## 1. 任务清单

1. [x] 真机复现：确认现有 20 条资源规则对四类所有权错误零诊断。
2. [x] 新增 `OwnershipFacts` 语法事实层（转移点定位、容器捕获、拥有者键归一化）。
3. [x] 新增 `OwnershipFlow` 功能组：JCC9401 / JCC9402 / JCC9403。
4. [x] `.editorconfig` 三条规则以 `suggestion` 观察档上架。
5. [x] `AnalyzerReleases.Unshipped.md` 登记三条规则。
6. [x] 正/反例测试；全量测试回归；功能开关真机验收。

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|---|---|---|---|
| `OwnershipFacts.TryGetTransferOwner`（字段/返回/容器捕获三类转移点，`this.` 归一化） | JCC9401/9402/9403 共用 | ✅ | ✅ 裸字段名 `_owner = stream` 命中（首次漏报后修正） |
| `OwnershipFacts.CarriesDropResponsibility`（IDisposable / IAsyncDisposable） | 三条规则的类型闸 | ✅ | ✅ MemoryStream 命中，工厂返回值不误判 |
| `OwnershipFacts.IsOwnershipRelinquish`（`x = null` 豁免） | JCC9403 降噪 | ✅ | ✅ G3 用例零诊断 |
| JCC9401 using 逃逸检测 | `UsingOwnershipEscapeRule` | ✅ | ✅ 字段外泄 + return 两例均命中 |
| JCC9402 拥有者基数检测 | `MultipleOwnerRule`（与 9403 共用一次遍历） | ✅ | ✅ `_a = s; _b = s;` 命中，诊断落在第二个拥有者处 |
| JCC9403 use-after-move | `MultipleOwnerRule` | ✅ | ✅ 转移后 `WriteByte` 命中 |
| 功能组开关 `-OwnershipFlow` | `OwnershipFlowRules.Initialize` 闸 | ✅ | ✅ 关闭后 940x 归零、其他组正常；白名单只剩 940x |
| 正/反例测试 7 条 | `aot_safety_tests/OwnershipFlowRulesTests.cs` | ✅ | ✅ 7/7 通过；全量 319/319 |

## 3. 真机验收记录（原样输出）

### 3.1 复现：修复前四类错误零诊断

```
$ dotnet build SwitchFixture.csproj -t:Rebuild      # 探针含 P1~P4 四个所有权错误
（grep JCC93xx / JCC91xx 结果为空）
```

### 3.2 首次实现后：仅 P4 命中（暴露 bug）

```
OwnershipProbe.cs(37,16): warning JCC9401: ... 变量 'stream' 的引用又被交给 'return' ...
```

根因：`_owner` 单独出现时是 `IdentifierNameSyntax` 而非 `MemberAccessExpressionSyntax`，
语法层把它误判为局部别名。修正为「赋裸标识符时查一次符号，确认是否字段/属性」。

### 3.3 修正后：四条全部命中

```
OwnershipProbe.cs(16,18): warning JCC9401: ... 'stream' ... 'field:_owner' ...
OwnershipProbe.cs(24,19): warning JCC9402: ... 'stream' 被交给多个所有者（field:_owner / field:_second）...
OwnershipProbe.cs(31,9):  warning JCC9403: ... 'stream' 的所有权已转移给 'field:_owner' ...
OwnershipProbe.cs(37,16): warning JCC9401: ... 'stream' ... 'return' ...
```

### 3.4 反向验收：合规写法零诊断

```
$ dotnet build SwitchFixture.csproj -t:Rebuild      # 探针对准 OwnershipGreenProbe.cs
（grep OwnershipGreenProbe.cs JCC940x 结果为空）
```

覆盖 G1 using 只借用、G2 单一所有者转移、G3 转移后置 null、G4 字段别名借用。

### 3.5 功能开关

```
# -OwnershipFlow 关闭整组：940x 归零，其他组仍在
     22 warning JCC10004 / 14 warning JCC1005 / 2 warning JCC3021
      2 warning JCC6801 / 2 warning JCC6802 / 2 warning JCC6803

# 白名单只开 OwnershipFlow：只剩本组
      4 warning JCC9401 / 2 warning JCC9402 / 2 warning JCC9403
```

### 3.6 测试

```
$ dotnet test ... --filter "FullyQualifiedName~OwnershipFlowRulesTests"
已通过! - 失败: 0，通过: 7，已跳过: 0，总计: 7

$ dotnet test ...        # 全量
已通过! - 失败: 0，通过: 319，已跳过: 0，总计: 319
```

分析器工程与测试工程编译均 0 警告 0 错误。

## 4. 未验证路径

- **分支敏感误报率未量化**：9402/9403 按「顺序 + 拥有者键去重」判定，`if` 分支内条件性转移可能误报。升 `warning` 前必须跑一轮全仓扫描（当前仅用 fixture 验证）。
- **工厂方法获取的资源不覆盖**：`File.OpenRead` / `ArrayPool.Rent` / DI 注入均不视为所有权获取，属刻意漏报（ADR 0206 §2.5）。
- **属性访问器与字段初始化器内的局部变量**未挂载（无外层方法体），不检查。
- **IDE 内实际耗时未采样**：只验证了候选短路路径（无 `new` disposable 局部变量时零语义调用），未测 Visual Studio 输入延迟。
- **未跑全仓 259 个项目构建**：只编译分析器、测试工程与 fixture。

## 5. 踩坑记录

**语法层判定「赋值给字段」不能只看 `MemberAccessExpressionSyntax`。** C# 里 `this._f = x` 是 MemberAccess，但裸写 `_f = x` 是 `IdentifierNameSyntax`。只处理前者会导致真实代码（绝大多数裸写字段名）全部漏报，而单元测试如果用 `this._f` 写法会假绿。正确做法：裸标识符左值必须查一次 `GetSymbolInfo` 确认 `IFieldSymbol`/`IPropertySymbol`，这是不可省略的语义调用点。
