# TASK330. 属性测试推广到 MicrocompactService

> 🔗 ADR：[0235](../implemented/adr/engineering_ci_test/0235-invariant-registry-and-property-tests.md)
> 📅 2026-12-21

## 1. 目标

把 ADR 0235 的属性测试从 BoundedUUIDSet 推广到**曾出 bug 的纯函数域**：`MicrocompactService.ClearToolResults`。按土豆姐第③条「把修过的 bug 变成属性测试」，选域标准是「修过 + 可形式化」，不是「好写」。

## 2. 选域依据

| 候选 | 修过次数（近 40 fix） | 纯函数 | 判定 |
|------|----------------------|--------|------|
| `HelpFlagCommandTests` | 5 | 否（命令层带 DI） | 不选 |
| `SlashArgSplitTests` | 2 | 否（依赖 ChatCommandContext） | 不选 |
| `MicrocompactServicePureFunctionsTests` | 有幂等单点 | ✅ `internal static` | **选中** |

`ClearToolResults` 已有幂等保护代码（MicrocompactService.cs:243-248）但只靠 1 个单点用例守——属性测试把它从「一个用例」升级成「任意种子都成立」。

## 3. 改动清单

1. `MicrocompactServicePropertyTests.cs`：2 组属性（幂等 algebraic / 选择性+计数 reference_model），10 个显式种子 → 20 用例；
2. `resources/invariants.yaml`：+2 条 active（CMP-MICRO-001/002）+1 条 proposed（CMP-MICRO-003 边界待决）；
3. 本任务文档。

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| ADR 0235 属性测试模式 | MicrocompactService | ✅ | ✅ 见 §5 |
| 幂等属性 | ClearToolResults | ✅ | ✅ 注入反例变红 |
| 选择性+计数属性 | ClearToolResults | ✅ | ✅ 20 用例全过 |
| 不变量登记册扩展 | Verify-Invariants.py | ✅ | ✅ 6 条（5 active + 1 proposed），PROBLEMS 0 |

## 5. 验收记录

### 5.1 又一次 oracle 反例：发现真实边界差异

第一次运行，种子 `("c1", "", Tool)` + clearSet `["c1"]` 失败：

```
期望：空串内容不清除（我用了 string.IsNullOrEmpty）
实际：空串被清除并计 1 token
```

定位实现第 231 行：`if (msg.Role != MessageRole.Tool || msg.Content is null)` —— **只挡 null，不挡空串**。这不是我写错 oracle 那么简单：现有 8 个单点用例里只有 null 内容用例，没有空串用例，所以这是一个**此前未覆盖的边界**。

处理决策（不擅自改生产代码）：

- 属性测试 oracle 改为按**实现契约**建模（`content is not null`），让测试如实反映当前行为；
- 同时把边界差异登记为 `CMP-MICRO-003` 的 `proposed` 不变量：「空字符串内容的工具结果不应被清除（待产品决策）」——不阻断 CI，但留在可检索台账里。

> 这印证了土豆姐第④条的价值：属性测试不只是「守已知不变量」，它还会**主动挖出没人想到的边界**。

### 5.2 注入实现缺陷的反例验收

临时移除 `ClearToolResults` 的幂等保护（备份+恢复，不留痕）：

```
注入后：ClearIsIdempotent 与 ClearsOnlyMatchingAndCountsTokens 多个种子 [FAIL]
恢复后：50/50 通过
实现文件 git diff --stat：空
```

### 5.3 测试结果

```
MicrocompactServicePropertyTests：20/20 通过
MicrocompactService 全量（属性+单点）：50/50 通过
Verify-Invariants.py --strict：TOTAL 6 / ACTIVE 5 / PROBLEMS 0 / exit=0
```

### 5.4 未验证路径

- `CMP-MICRO-003` 的产品决策未做：空串工具结果是否应清除，需项目负责人确认后再转 active 并改实现。
- 未推广到 `SlashArgSplit` / `HelpFlagCommand`：它们带 DI 依赖，需要 harness，不属于「纯函数」范畴，留待后续。
