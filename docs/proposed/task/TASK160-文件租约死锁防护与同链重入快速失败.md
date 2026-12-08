# TASK160 文件租约死锁防护与同链重入快速失败
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


- 状态: implemented（2026-11-30，本批测试与门禁已绿）
- 决策依据: [ADR 0158 全仓无锁化与业务级并发规约](../adr/security_concurrency/0158-lock-free-business-concurrency.md) D6/D8
- 前序: [TASK159](TASK159-dream自动触发在退出处丢工作.md)（修掉 SaveAsync 自锁）

## 1. 用户诉求的真实边界

用户澄清：**去锁化是防止死锁的手段，不是形式目标**。因此：

- 能用无锁/原子方式化解的共享状态，继续按 ADR 0158 用不可变快照 + CAS / 单写者 / Channel 化解；
- 跨进程文件所有权无法无锁表达，保留 `FileLock` 的原子文件租约（`CreateNew` + token + TTL + 接管），
  但必须保证它**不会把自锁伪装成慢调用**；
- 不新增任何锁原语，也不恢复已被归档的锁生态。

## 2. 缺陷：同链重入 = 自己等自己

TASK159 修掉了 `JsonFileDreamTaskPersistence.SaveAsync` 的外层锁，但同一文件里还留着两处同类问题：

| 位置 | 旧行为 | 后果 |
|------|--------|------|
| `LoadAsync` | 外层 `FileLock.AcquireAsync` → `IFileOperationService.ReadFileAsync` | 读侧本来就走 `FileShare.ReadWrite` 原子替换快照，外层锁只有自锁风险、没有收益 |
| `DeleteAsync` | 外层 `FileLock.AcquireAsync` → `IFileOperationService.DeleteFileAsync` → `FileWriter.DeleteFileWithLockAsync` 再抢同一把锁 | 同进程租约排他：测试环境等满 5s 超时并把异常吞成 `false`，真机 30s；表现为「删不掉/清理卡住」 |

基础设施自身也有语义偏差：`LinkVerificationTests.LINK_006` 把「外层持锁时同一 async 流再次拿同一把锁、等满 2s 超时」
当成正常的跨任务争用 —— 这正是自锁被当成慢调用的典型形态。

## 3. 改法

### 3.1 同链重入快速失败（基础设施）

- 新增 `LeaseFlowNode` / `LeaseFlowContext`：每次 `FileLock.AcquireAsync` /
  `FileLockService.AcquireBatchAsync` 在**调用方 ExecutionContext 上同步**压入一个链节点，
  子调用继承整条链；`AsyncFlowControl` 式跨线程续体仍能识别同一调用链。
  `Task.Run` 等派生任务复制父链，只要父节点仍活动就按同一条链快速失败（保守防环）；
  真正的跨流争用需显式 `ExecutionContext.SuppressFlow`（见 LINK-006 / LINK-012）。
- `InProcessLeaseRegistry` 的占位记录获取时的活动节点 ID：
  - 再次抢同一 key 且 ID 集合有交集 → 立即抛 `InvalidOperationException`（错误信息含「重入」），
    不做任何等待；
  - 无链上下文的直连调用（`PithosKvStoreLeaseFactory` 等）行为完全不变；
  - 真正的跨流争用仍按原退避轮询 + 超时执行。
- `NamedMutexMailboxLock.AcquireAsync` 增加重载接收链 ID；原 5 参数签名保留，避免二进制不兼容。
- `BatchLock` 释放时一并使链节点失效，防止重复获取被误判。

### 3.2 消费点去掉多余外层锁（业务层）

`JsonFileDreamTaskPersistence.LoadAsync` / `DeleteAsync` 不再自己拿文件锁：

- 写入是「临时文件 + `MoveFile(overwrite)`」原子替换，读侧无需互斥；
- 删除锁由 `IFileOperationService.DeleteFileAsync` 内部唯一持有；
- 这样同一路径在一条调用链上只有一个持锁者，符合 ADR 0158 D3「状态有唯一所有者」。

## 4. 测试与证据

红→绿反证（先写测试，确认原实现失败后再改实现）：

| 测试 | 红阶段现象 | 绿阶段 |
|------|-----------|--------|
| `LINK_008_FileLockService_SameFlowReentrancy_FailsFast` | 等满 10s 后报 `Timeout acquiring lock`，错误信息不含「重入」 | <1s 返回 `ErrorMessage` 含「重入」，释放后可再次获取 |
| `DreamTaskPersistenceRealLockTests.DeleteAsync_WithRealFileOperationService_CompletesWithoutSelfDeadlock` | `WaitAsync(2s)` 抛 `TimeoutException`（内层 5s 自锁） | <2s 完成且文件确实被删除 |
| `LINK_006`（原「同流等 2s 超时」） | — | 改为用 `ExecutionContext.SuppressFlow` 构造真正的跨流争用，仍验证 >1s 的超时等待语义 |

回归：Infra.Utils 563/563、Infra.IO 331/331、Dream 221/221、Agents 646/646；
`Verify-StyleGate.py` 总计 1822（与基线逐项相同）、`Verify-NoLockPrimitives.py` 通过（28 文件/64 处存量）。

## 5. 口径说明

本批**没有**删除 `FileLock` / `CrossProcessLock`：它们表达的是跨进程所有权，删除会把互斥问题推给
「最后写者赢」的数据损坏。真正消除的是**同链自锁**这一类确定会死锁的路径，并把必要的锁约束成
「唯一持有者 + 快速失败 + TTL 接管」。后续若某业务可以整体改为单写者 Actor / 不可变快照，
按 ADR 0158 继续去掉那一层的锁，不为了保留锁而制造兼容层。

未覆盖（TASK159 §5.3 已记录）：`FileWriter` 使用注入的 `IFileSystem` 写内容，但 `FileLockService` 的租约仍走
默认物理文件系统，出现「内容写内存、租约落磁盘」的不一致。要贯通 `FileLockService → FileLock →
NamedMutexMailboxLock` 的 `IFileSystem` 传递，属于数据一致性议题，不在本批死锁防护范围。
