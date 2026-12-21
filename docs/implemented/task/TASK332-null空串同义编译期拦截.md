# TASK332 — null/空串同义字段的编译期拦截（ADR 0236）

## 1. 目标

把 TASK331 的「事后清理」升级为「编译期硬阻断」：新增标记特性 + JCC12014 规则，severity=error，防止 AI 未来再写出 `is null` 漏空串的守卫。

## 2. 改动清单

| 文件 | 改动 |
|------|------|
| `NullAndEmptyEquivalentAttribute.cs`（新增） | 标记 null 与空串同义的 string 属性 |
| `ApiMessage.cs` / `StreamEvent.cs` / `HookResult.cs` | 三处属性打标记 |
| `NullEmptyEquivalenceRule.cs`（新增） | JCC12014 规则，检测标记属性上的 `is null` / `== null` |
| `.editorconfig` | `dotnet_diagnostic.JCC12014.severity = error` |
| 分析器测试 | 正例/反例/不误伤三组 |

## 3. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| 标记特性 | 三处 Content/Message 属性 | ✅ | ✅ 全项目编译 0 错误 |
| JCC12014 规则 | 标记属性 `is null` 守卫 | ✅ | ✅ 注入反例编译失败 |
| 不误伤 | 未标记属性 `is null` | ✅ | ✅ 2889 处存量放行 |
| 引导三要素 | 诊断 Description | ✅ | ✅ 审计脚本 PASS |

## 4. 验收记录

### 4.1 正例 — 全量构建零命中

```
dotnet build build/sln/JoinCode.slnx -c Debug
exit=0
JCC12014 命中数: 0
已成功生成。 0 个警告 0 个错误（274 工程，3m07s）
```

### 4.2 规则自动扫出的存量遗漏（grep 曾漏掉）

全量构建按**符号**识别，比正则更准，抓出 4 处 `Content is null/!= null`（均在标记属性上）：

| 位置 | 原写法 | 处理 |
|------|--------|------|
| `ContextFoldDecider.cs:95` | `msg.Content != null` → token 计数 | 改 `!string.IsNullOrEmpty` |
| `ContextFoldDecider.cs:335` | `msg.Content != null && StartsWith` | 改 `!string.IsNullOrEmpty` |
| `TelemetryRecorder.cs:36` | `msg.Content != null && Length > max` | 改 `!string.IsNullOrEmpty` |
| `BufferedStreamingDecorator.cs:50` | `evt.Content != null` → Append | 改 `!string.IsNullOrEmpty` |

四处理论上空串行为等价，但违反「同义字段统一写法」契约——防御未来有人在这些分支里加逻辑。

### 4.3 测试项目豁免（重要边界）

第二轮构建报 21 处，**全在测试项目**：测试用 `x.Content is null` 做精确断言（验证字段确实是 null），改成 `IsNullOrEmpty` 会弱化断言。按项目既有 `ProjectContext.IsTest` 机制，规则在测试项目不注册。这是分层设计，不是新开例外。

### 4.4 反例 — 注入违规写法

```
注入 MicrocompactService.cs: 改回 msg.Content is null
dotnet build Brain.ContextCompact.csproj → exit=1
error JCC12014: ... 根因: 空串穿过守卫... 修复: 改用 string.IsNullOrEmpty... 豁免: 测试项目...
恢复后 → 0 错误，实现文件零残留
```

### 4.5 规则单元测试

```
NullEmptyEquivalenceRuleTests: 5/5 通过
  - MarkedProperty_IsNull_Reports ✅
  - MarkedProperty_EqualsNull_Reports ✅
  - MarkedProperty_IsNullOrEmpty_NoDiagnostic ✅
  - UnmarkedProperty_IsNull_NoDiagnostic ✅
  - TestProject_MarkedPropertyIsNull_NoDiagnostic ✅
AotSafety.Tests 全量: 346/346 通过
```

### 4.6 引导审计

```
Verify-AnalyzerGuidance.py --strict: TOTAL_RULES 120 / NO_GUIDANCE 0 / RESULT: PASS
```

## 5. 决策记录

<!-- 🤖 Auto Decision: 用显式标记驱动而非通用规则 | 原因: 全项目 2889 处 is null，YAML 标量/语法树/Test 断言中 null 与空串不同义，通用规则会误伤 | 替代方案: 拦所有 string is null（否，误伤）；只修 3 处不加分析器（否，无法防复发） | 验证: 全量构建 274 工程 0 错误，注入反例 exit=1，规则测试 5/5 -->

<!-- 🤖 Auto Decision: 测试项目豁免 | 原因: is null 在测试中是精确断言，改 IsNullOrEmpty 会弱化 | 替代方案: 测试也拦（否，21 处断言语义正确） | 验证: 第二轮 21 处全在测试项目，加 IsTest 判断后全量构建 exit=0 -->
