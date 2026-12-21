# TASK331 — null 守卫漏空串清理（全项目扫描）

## 1. 目标

落实用户指令「抓到问题就一直清，不要例外，要遵循」：把 TASK330 发现并以 `proposed` 搁置的空串边界转为直接修复，并扫描全项目同类「`is null` 守卫但空串同义」的内容型字段，一次性清干净。

## 2. 扫描与判定

全项目扫描 `\b(Content|Text|Message|Body|Value|Name|Id|Input|Query)\s+is\s+null`，命中 15 处，逐条判定：

| 类别 | 处数 | 判定 |
|------|------|------|
| YAML 标量 / 语法树 Body / 对象引用 | 11 | null 与空串**不同义**，不改 |
| `RgSubCommand` 的 `Query` | 1 | `RgOptions?` 对象，空串不适用 |
| `MicrocompactService.Content` | 1 | TASK330 已发现，本次修 |
| `ChatStreamChunkProcessor.Content` | 1 | 空串 delta 产生噪音事件，本次修 |
| `AgentWorktreeManager.Message` | 1 | 空串中断 hook 流，本次修 |

## 3. 改动清单

| 文件 | 改动 |
|------|------|
| `MicrocompactService.cs` | `msg.Content is null` → `string.IsNullOrEmpty(msg.Content)` |
| `MicrocompactServicePropertyTests.cs` | oracle 改按「有内容才清除」建模，删除「按实现契约」注释 |
| `MicrocompactServicePureFunctionsTests.cs` | 新增空串回归用例 |
| `ChatStreamChunkProcessor.cs` | `chunk.Content is null` → `string.IsNullOrEmpty(chunk.Content)` |
| `ChatStreamChunkProcessorEmptyContentTests.cs`（新增） | 空串文本/thinking 两条回归 |
| `AgentWorktreeManager.cs` | `result.Message is null` → `string.IsNullOrEmpty(result.Message)` |
| `AgentWorktreeManagerTests.cs` | 新增「空串后紧跟有效结果」回归 |
| `resources/invariants.yaml` | `CMP-MICRO-003` proposed → active；新增 `CTX-CHUNK-001` / `AGT-HOOK-001` |

## 4. 四列验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机记录） |
|----------|--------|--------|--------------------|
| 空串守卫统一 | MicrocompactService | ✅ | ✅ 51/51 全过；回退守卫后 2 条红 |
| 空串守卫统一 | ChatStreamChunkProcessor | ✅ | ✅ 4/4 全过；回退守卫后 2 条红 |
| 空串守卫统一 | AgentWorktreeManager | ✅ | ✅ 768/768 全过；回退守卫后 1 条红 |
| 不变量登记册 | Verify-Invariants.py | ✅ | ✅ 8 条 active，PROBLEMS 0 |

## 5. 验收记录

### 5.1 正例（修复后）

```
Brain.Context.Tests / MicrocompactService:
已通过! - 失败: 0，通过: 51，已跳过: 0，总计: 51

Brain.Context.Tests / ChatStreamChunkProcessor:
已通过! - 失败: 0，通过: 4，已跳过: 0，总计: 4

Agents.Tests 全量:
已通过! - 失败: 0，通过: 768，已跳过: 0，总计: 768

Verify-Invariants.py --strict:
TOTAL_INVARIANTS 8 / ACTIVE 8 / PROBLEMS 0 / exit=0
```

### 5.2 反例（注入旧守卫）

```
回退 MicrocompactService 守卫:
  [FAIL] ...ClearToolResults_ToolMessageWithEmptyContent_PreservedAsIs
  [FAIL] ...ClearsOnlyMatchingAndCountsTokens(seed: [Tuple ("c1", "", Tool)], clearSet: ["c1"])
  失败: 2 / 通过: 49

回退 ChatStreamChunkProcessor 守卫:
  [FAIL] ...ProcessChunk_EmptyTextContent_EmitsNoEvents
  [FAIL] ...ProcessChunk_EmptyThinkingContent_EmitsNoEvents
  失败: 2 / 通过: 0

回退 AgentWorktreeManager 守卫:
  [FAIL] ...CreateWorktreeAsync_EmptyHookMessage_DoesNotDropFollowingValidResult
  失败: 1 / 通过: 0
```

恢复后全部重跑为绿，三个生产文件 diff 仅含本次修复，零注入残留。

### 5.3 规则自身生效的证据

写 AgentWorktreeManager 回归时曾用 `$$"""{"worktree_path":"{{hookPath}}"}"""`，被 JCC1017 拦下（禁止插值造 JSON）。按引导改用 `WorktreePathJson` DTO + `LifecycleJsonContext` 序列化后通过——分析器规则在测试代码上同样生效，且引导信息足以直接找到正确写法。

## 6. 决策记录

<!-- 🤖 Auto Decision: 把 proposed 空串边界直接修复而非留待产品决策 | 原因: 空串与 null 同义属无内容，用户明确「抓到问题就清，不要例外」 | 替代方案: 维持 proposed 留痕（否，等于给已复现 bug 开例外出口） | 验证: 三处注入反例均变红，恢复后全绿 -->
