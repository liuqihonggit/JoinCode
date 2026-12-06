# TASK162 锁设施公开面收口：流追踪下沉与去结果对象
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


## 1. 背景

TASK161 把「取租约 → 临时文件 → rename」收口到 `AtomicFile`，文件服务内租约获取点从 9 处降到 2 处。
但锁设施本身仍是 6 个文件 902 行、5 个公开类型（`FileLock`、`BatchLock`、`BatchLockResult`、
`FileLockService`、`NamedMutexMailboxLock`），存在两处结构问题：

1. **重入守卫挂在包装层，直连调用者拿不到。** 同链重入检测（TASK160）实现在 `FileLock` 里，
   而 `AgentDiscoveryService`、`MailboxActor`、`PithosKvStoreLeaseFactory` 都直接调
   `NamedMutexMailboxLock.AcquireAsync`（5 参重载，`flowIds = null`）。这些调用点一旦自锁，
   仍然要等满 10s/30s 超时——正是 TASK160 判定为「把自锁伪装成慢调用」的形态。
2. **单路径也要穿过整套批量机制。** `FileLockService.AcquireAsync` 只是
   「单元素批量」→ 排序去重 → `FileLock` → `NamedMutexMailboxLock`。
   调用方还要处理 `BatchLockResult.Success` 与 `GetLock()`，忘记检查就静默跳过写入。

另外发现 TASK160 引入的一个副作用：`LeaseFlowContext.Enter()` 把父节点设为
`s_current` 上一个节点，但释放时只置失效、不摘链。链长因此等于「本 async 流累计取过多少次租约」，
而每次获取都要 `ActiveIds()` 遍历整条链 —— 长生命周期流（一次任务顺序写上千个文件）退化成 O(n²)。

## 2. 改动

| 文件 | 变化 |
|---|---|
| `NamedMutexMailboxLock.cs` | 链身份下沉到本类型：`AcquireAsync` 内 `LeaseFlowContext.Enter()`，占位传 `ActiveIds()`，`Release()` 失效节点；删掉 6 参重载 |
| `LeaseFlowContext.cs` | `Enter()` 跳过已失效祖先（链长 = 嵌套层数）；删掉无用的 `CurrentIds()` |
| `MultiLease.cs` | 新增（85 行）：多路径租约唯一入口，排序 + 共享超时预算 + 逆序回滚 + 抛异常 |
| `FileLock.cs` | 删除（归档 `.xxx/deleted/20261201T122504/`） |
| `BatchLock.cs` | 删除（同上，含 `BatchLock` / `BatchLockResult` / `FileLockService`） |
| `AtomicFile.cs` | 5 处调用改为 `LeaseAsync` / `LeasePairAsync`；错误码 `[INF016]`–`[INF020]` 文案保持不变 |
| `Verify-AtomicFileSingleWriter.py` | 匹配 `NamedMutexMailboxLock\|MultiLease\|FileLockService`.Acquire*，防止换个类型名绕过 |
| `LinkVerificationTests.cs` | LINK-004/006/008 改新 API；新增 LINK-009 链长用例 |

行数与公开面：

- 锁设施 `async_file_lock/`：**902 → 701 行**（`CrossProcessLock` 368 行原样保留，它是 TTL/接管/心跳的实际实现）。
- 公开类型：**5 → 1**（只剩 `NamedMutexMailboxLock`；`MultiLease` 为 internal）。
- 文件服务内取租约入口：**2 处**（单路径 / 双路径），都不再有 `Success` 需要检查。

## 3. 保留不动的部分

`CrossProcessLock`（368 行，token + TTL + 心跳 + 接管）、`InProcessLeaseRegistry`（64 行，进程内占位与重入判定）
按其职责保留：它们对应「进程被杀」「时钟偏差」「自己等自己」三个真实故障场景，重写才是风险。

## 4. 验收

先改实现再改测试不成立，因此先写测试、用旧实现确认红，再改实现：

- **LINK-008（重入快速失败）** 改为直接打 `NamedMutexMailboxLock`（等价于 Agent 发现 / 邮箱 Actor 的调用形态）。
  改动前这些调用方拿不到守卫；改动后 < 1s 抛 `InvalidOperationException`，消息含「重入」。
- **LINK-009（链长）** 20000 轮取放：未剪枝实测 **1531 ms**，剪枝后 **34 ms**，上限设 400 ms。
  两次实测都记录了具体数字，不是凭估计设阈值。
- **LINK-006（跨流超时）** 仍用 `ExecutionContext.SuppressFlow` 造真正的另一个 async 流，等待 > 1s 后超时。
- **LINK-004（不同顺序双租约）** 经 `MultiLease` 排序，两任务都完成且终态一致。

回归（串行跑，避免产物竞争）：

| 套件 | 结果 |
|---|---|
| Infra.Utils | 564（原 563 + LINK-009） |
| Infra.IO | 335 |
| Infra.Services | 437 |
| Dream | 221 |
| Agents | 646 |
| Abs.Core / Abs.Ai / Abs.Guard / Abs.Hands | 467 / 104 / 107 / 65 |
| BclBridge / AsyncLock | 41 / 546 |

门禁：`Verify-StyleGate` 总计 1825，与改动前（`git stash push -u` 后实测）逐项一致；
`Verify-NoLockPrimitives` 28 文件 64 处，与基线一致；`Verify-AtomicFileSingleWriter` 通过（租约点仅 2 处，都在 AtomicFile）。

## 5. 未做与后续裁决

- `NamedMutexMailboxLock` 这个名字已不准确（没有 mailbox），改名要动 7 个调用点与 4 处文档。
  **本轮裁决：不做**。只在类型 XML 注释里说明历史名，避免为命名债扩大防死锁改动的回归面。
- `CrossProcessLock` 368 行未简化；若将来要削，需要真实多进程矩阵验收（两 exe 抢同一文件、kill 后立即重抢、跨卷 move）。
  **本轮裁决：不重写**，只重跑 `--selftest-crossproc` 确认 TASK162 未破坏 B5 验收。
- `MailboxActor.MarkAsReadCoreAsync` 锁外读全量、锁内覆盖重写、中间窗口的追加会丢：已在后续批次 #136 修复。
  `crossProcess=true` 时租约提前到 `FileExists` 与读全量之前，读-改-写全程同一把租约；
  租约同时跟随注入的 `IFileSystem`。红测试 `MailboxActorLostUpdateTests` 先复现丢消息，修后转绿。
