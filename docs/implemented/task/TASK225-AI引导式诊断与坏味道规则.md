# TASK225. AI 引导式诊断与坏味道规则

> 📍 导航: [docs/README.md](../../../README.md)（唯一入口）
> 🔗 **依据**: [ADR 0207](../../implemented/adr/engineering_ci_test/0207-ai-guided-diagnostics-contract.md)（AI 引导式诊断契约）、[ADR 0205](../../implemented/adr/engineering_ci_test/0205-analyzer-feature-switches-and-ratchet.md)（开关与棘轮）

- 状态：done
- 日期：2026-12-13
- 目标：① 用纯语法规则拦截更多性能/坏味道样例；② 让每条阻止都带可执行引导（分析器为 AI 服务）；③ 全量编译验证；④ 顺带修掉审计暴露的规则质量问题。

## 1. 任务清单

1. [x] 审计现有 116 条规则的引导覆盖（脚本 `Verify-AnalyzerGuidance.py`）。
2. [x] 新增 `LinqIdioms` 功能组：JCC6020/6021/6022/6023（LINQ 冗余链，语义等价、替换机械）。
3. [x] 新增 JCC6031（循环内读时钟，归 Performance 组）。
4. [x] 修 JCC9305 重号（与局部泄漏规则冲突）→ 改 JCC9309，同步 pragma 与 3 个测试。
5. [x] 补 8 条高频规则的修复引导（9301/9302/9306/9307/9308/9108/9201/9202）。
6. [x] 全量编译 + 全量分析器测试。

## 2. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机） |
|---|---|---|---|
| `LinqRedundancyRule`（4 描述符，一次遍历） | `LinqIdiomsRules` 组入口 | ✅ | ✅ 四类模式全部命中，反向用例零误报 |
| 诊断携带**替换后完整表达式** | AI 直接照抄即可改对 | ✅ | ✅ 断言校验了 `items.Any(x => x > 0)` 等替换文本 |
| `ClockInLoopRule` | Performance 组 | ✅ | ✅ 循环内 `DateTime.Now` 命中，快照写法则静默 |
| 引导契约 + 审计脚本 | `Verify-AnalyzerGuidance.py` | ✅ | ✅ 0 条空描述；候选从 33 降到 15（含人工复核误判） |
| JCC9305 重号修复 | 9309 + pragma + 3 个测试 | ✅ | ✅ 全量编译 0 警告 0 错误，328/328 通过 |
| 8 条规则补引导 | 内存泄漏 / 幂等守卫 | ✅ | ✅ 描述含「修复：+ 代码写法 + 豁免出口」三件套 |

## 3. 真机验收记录（原样输出）

### 3.1 LINQ 与时钟规则（`-p:JccAnalyzerFeatures` 全开，fixture 显式提 warning）

```
LinqProbe.cs(9,56): warning JCC6020     items.Where(x => x > 0).Any()
LinqProbe.cs(11,57): warning JCC6020    items.Where(x => x > 0).Count()
LinqProbe.cs(13,57): warning JCC6020    items.Where(x => x > 0).First()
LinqProbe.cs(15,53): warning JCC6021    items.Count() > 0
LinqProbe.cs(17,52): warning JCC6021    items.Count() == 0
LinqProbe.cs(19,65): warning JCC6022    items.Select(x => x)
LinqProbe.cs(21,61): warning JCC6023    items.ToList().Count
LinqProbe.cs(25,37): warning JCC6031    DateTime.Now（foreach 内）
```

反向（`LinqGreenProbe`：Any(pred) / Any() / Select(投影) / ToList() / 循环外快照）：**零诊断**。

### 3.2 首次实现的两个真 bug（均已修复）

1. `Count() > 0` 漏报：三目写反（`isZero ? null : ...`），只有 `== 0` 命中。修为 `isZero ? Any() : null`。
2. 审计脚本把 `Id` 匹配到了 `AnalyzerId`，导致 33 条误判、Id 全显示成功能组名。修为标识符词边界 + 括号配对解析特性体。

### 3.3 全量编译（`build/sln/JoinCode.slnx`）

```
$ dotnet build build/sln/JoinCode.slnx -v:minimal
已成功生成。
    0 个警告
    0 个错误
已用时间 00:04:47.81
```

改号前后各跑一次，均 0 警告 0 错误。

### 3.4 分析器测试

```
已通过! - 失败: 0，通过: 328，已跳过: 0，总计: 328
```

（原 319 + 新增 9：LINQ 7 + 时钟 2）

## 4. 顺带修掉的规则质量问题

**JCC9305 重号**：`HandleFireAndForgetRule`（Actor Handle fire-and-forget）与 `LocalDisposableLeakRule`（局部 disposable 未释放）共用同一 Id。后果：`.editorconfig` 里一条 `JCC9305.severity` 会同时作用于两条毫不相关的规则；诊断消息无法按 Id 反查规则；`AnalyzerReleases` 只能登记其一。

修复：fire-and-forget 那条改为 **JCC9309**，同步 `AskDeadlockDemoTest.cs` 的 `#pragma warning disable`（否则抑制失效会把编译弄红）与 `HandleFireAndForgetRuleTests` 的 3 处断言。

**教训**：新增规则前必须 `grep` 全仓确认 Id 未被占用。当前仍有历史重号风险，建议后续补一个「Id 唯一性」门禁（脚本级，成本极低）。

## 5. 未验证路径

- **新规则存量的真实误报率未量化**：只在 fixture 上验证。`JCC6021` 对 `Count()` 比较的判定未覆盖自定义 `Count()` 扩展方法（非 LINQ 场景）；`JCC6023` 未判断物化结果是否被后续复用（已在 HelpLinkUri 声明）。五项均以 `suggestion` 上架，不阻塞构建。
- **审计脚本是粗筛**：15 条候选未逐条人工复核，其中含「模式写在括号里」的误判。未接入 CI 强制失败。
- **未跑全量测试套件**：只跑了分析器测试（328）与全量编译，未跑 TUI/Integration 等上千用例（与本次改动无调用关系）。
- **建议补的 Id 唯一性门禁尚未实现**（见 §4）。
