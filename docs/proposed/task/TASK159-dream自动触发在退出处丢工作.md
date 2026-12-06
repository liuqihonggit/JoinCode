# TASK159 — dream 自动触发在进程退出处丢工作：锁体两义 + 缺排空 + 持久化自锁
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


> 状态：**已施工** · 日期 2026-11-30 · 承 [TASK126](TASK126-dream自动触发-三问决策与接线.md) §5.3「回合级真机探针本轮没做」
> 关联：TASK107（#40 裁决）、TASK071（锁文件语义）

---

## 0. 结论（先看这里）

TASK126 把「回合结束 → 自动整合」接上了，但当时无供应商 key，**回合级真机探针没跑**。本轮用假服务端补上
（`task159_dream_auto_probe.py`），四个阶段跑下来**三处 FAIL**，暴露的是三个真 bug，都不是探针写错：

```
A 无历史会话      → [DREAM-AUTO] skip: session-gate 1 < 2          PASS
B 造 3 个会话     → [DREAM-AUTO] fire sessions=6 prior=0          PASS（触发了）
                    之后既没有 done 也没有 fail                    FAIL
                    锁体 = 34340:1796047772520（占锁时刻，被读成「刚合并完」）
C 紧接着再跑      → [DREAM-AUTO] skip: time-gate 0.0h < 24h      「PASS」但是假的
D 锁改 25 小时前  → [DREAM-AUTO] fire                             PASS
```

| # | 缺什么 | 后果 | 本轮 |
|---|---|---|---|
| ① | 进程退出时不等后台整合 | `-p` 单回合（CLI 最常见用法）里 dream 永远跑不完，每回合点火即熄 | 修 |
| ② | 锁体一个字段两种语义 | 「占锁时刻」与「合并完成时刻」都写成 `{pid}:{tsMs}`，掐断留下的半成品锁被时间门读成「刚合并完」→ 挡 24 小时 | 修 |
| ③ | **持久化层自己锁自己**（跑探针时才发现） | LLM 已经返回、写进度文件卡到 30s 超时 → 整个整合仍然跑不完。单测用 `InMemoryFileOperationService` 看不见这一层 | 修 |

③ 是 ① 的下游：加了排空后探针仍然失败，日志才露出
`FileWriter.WriteFileWithLockAsync → AcquireBatchAsync → TaskCanceledException` 的堆栈 ——
`JsonFileDreamTaskPersistence.SaveAsync` 先 `FileLock.AcquireAsync` 拿锁，再调
`IFileOperationService.WriteFileAsync`，而后者**内部又对同一文件加锁**。同进程租约排他 → 自己等自己。

> 教训：三个 bug 里只有 ② 能靠单测发现（而且必须用真文件锁）。①③ 都必须**真进程 + 真回合**才现形。
> 这正是 TASK126 §5.3 那条「没做的验收」的价值 —— 它不是补流程，是唯一能抓到 ①③ 的手段。
> 而 ② 的回归测试自己在 CI 上翻车过一轮（用了不可写的盘根路径），根因与修法见 §4.4。

---

## 1. 为什么 .NET 侧必须显式排空

基准 `query/stopHooks.ts:155` 是 `void executeAutoDream(...)`，看起来是 fire-and-forget。但 Node 的
event loop 在有 pending Promise / socket 时**不会退出**，所以 `claude -p` 实际会等整合的 HTTP 请求回来
才结束进程 ——「不 await」只表示「不阻塞回合返回」，不表示「进程不等」。

.NET 没有这个性质：前台线程跑完、没有非后台线程就退出，线程池里的异步续体直接丢。于是同一份
fire-and-forget 代码在 `-p` 里语义变了：回合返回即进程结束，整合刚发起的 HTTP 请求被掐断。

> 这不是 dream 独有的坑，任何「回合结束后还要干活」的后台动作都会踩到。所以排空入口做成**通用契约**
> （`IStopHookBackgroundWork`），而不是 dream 私有开关。

---

## 2. 方案

### 2.1 锁体加状态位（修 ②）

格式 `{pid}:{tsMs}:{state}`，`state ∈ {pending, done}`：

| 写入者 | 内容 | 语义 |
|---|---|---|
| `TryAcquireAsync` | `{pid}:{now}:pending` | 「我在跑，别抢」 |
| `WriteNowAsync`（整合成功） | `{pid}:{now}:done` | 「上次合并在这时刻完成」← 时间门只认这个 |
| `RollbackAsync(prior)` | `0:{prior}:done` / 删除（prior≤0） | 回到旧值，无持有者 |

读取侧 `ReadLastConsolidatedAtAsync` **只把 `done` 的 ts 当上次合并时刻**，`pending` 返回 `0`（视为从未合并）。

- `pending` 且 pid 活着：时间门放行 → 走到占锁 → 让出（`lock-held`）。与现在行为一致，且占锁才是真正的互斥点。
- `pending` 且 pid 已死：同上，占锁时按现有 `isProcessAlive` 回收 —— 这正是「上次被掐断」的恢复路径。
- 旧格式（`{pid}:{ts}` 两段 / TASK071 纯数字）：按 `done` 处理，避免升级后把一个已完成的合并当成没做过。
- 未知状态位：保守按 `pending`（宁可多整合一次，也不要把没跑完的当成品）。

`TryAcquireAsync` 回收一把 pending 锁时返回的 prior 必须是 **0** 而不是它的占锁时刻 ——
否则整合再失败一次，回滚反而把占锁时刻落成「完成时刻」，把假值变成真值。

### 2.2 退出前排空（修 ①）

新增通用契约（`Core.Query.StopHooks`）：

```csharp
public interface IStopHookBackgroundWork {
    Task DrainAsync(TimeSpan timeout, CancellationToken ct = default);
}
```

- `AutoDreamStopHook` 实现它：保存 `FireAsync` 的 Task 与自己的 `CancellationTokenSource`；
  `DrainAsync` 先 `WhenAny(pending, delay(timeout))`，超时则 `Cancel()` 再等一小段 —— 取消会走
  `AutoDreamTrigger.ExecuteAsync` 的 catch 分支 → **回滚锁**，不留假值。
- `OnStopAsync` 仍然不 await（回合不被拖慢），只是把 Task 记下来。
- 注册改成「同一实例两个身份」：`AddSingleton<AutoDreamStopHook>` +
  `AddSingleton<IQueryStopHook / IStopHookBackgroundWork>(sp => sp.GetRequiredService<AutoDreamStopHook>())`。
  原来的写法是工厂里 `new`，两个契约会各自 new 一个实例，排空时看到的是另一个没有在途任务的对象。
- CLI `-p` 收尾（`Program.cs` 里 `NonInteractiveModeRunner.RunAsync` **之后**）解析
  `IEnumerable<IStopHookBackgroundWork>` 逐个排空，总预算 30s（`JCC_BACKGROUND_DRAIN_MS` 覆盖，0 = 不等）。
  放在 `RunAsync` 外面而不是里面：内部有 stream-json 的早退分支，只包一处才不会漏。

### 2.3 去掉持久化的双重加锁（修 ③）

`JsonFileDreamTaskPersistence.SaveAsync` 不再自己 `FileLock.AcquireAsync` ——
`IFileOperationService.WriteFileAsync` 内部已经对同一文件加锁（`FileWriter.WriteFileWithLockAsync`）。
外层持着再让内层抢同一个 key，同进程租约排他 → 自锁，直到 30s 超时或 ct 取消。

`LoadAsync` 的外层锁保留：`ReadFileAsync` 只走 `_fs`，不加锁，外层锁提供读取一致性。

---

## 3. 验收

| # | 判据 | 手段 | 结果 |
|---|---|---|---|
| 1 | `pending` 锁不驱动时间门；`done` 锁驱动；两段/纯数字旧格式按 `done`；未知状态位按 `pending` | `ConsolidationLockBehaviorTests` +5 条 | 17/17 通过 |
| 2 | 占锁 → 完成往返：占锁后时间门仍视为未合并，完成后才闭 | 同上（`AcquireThenComplete_*`） | 通过 |
| 3 | 回收死进程的 pending 锁时 prior=0 | 同上（`TryAcquire_ReclaimsPendingLockFromDeadProcess_WithZeroPrior`） | 通过 |
| 4 | `DrainAsync` 等到完成任务；超时取消并回滚锁 | `AutoDreamStopHookTests` +2 条 | 12/12 通过 |
| 5 | 两个契约解析到**同一实例** | `AutoDreamStopHookTests` +1 条 | 通过 |
| 6 | 真文件锁下 `SaveAsync` 5 秒内完成（自锁回归锁） | `DreamTaskPersistenceRealLockTests` 2 条 | 通过（注入外层锁 → 两条 `TimeoutException`，见 §4.2） |
| 7 | `-p` 四阶段：A 拦 / B fire+done / C time-gate / D 重新放行 | `task159_dream_auto_probe.py` | 11/11 通过 |

判定 7 的 C 阶段是**判决性**的：B 的锁如果不是 `done`，C 会再 fire（= 每回合一次 LLM 调用），
而 TASK126 最担心的就是这条。

---

## 4. 实测

### 4.1 修复后（11/11 通过）

```
A  skip: session-gate 1 < 2                                    服务端 1 个请求（只有回合）
B  fire sessions=6 prior=0 → done task=… sessions=6 80ms        锁体 = 13848:1796048964512:done
   服务端第 3 个请求是 DREAM（system prompt 带 "# Dream: Memory Consolidation"）
C  skip: time-gate 0.0h < 24h                                   服务端整合请求数 1 → 1（没再烧）
D  锁改 25 小时前 → fire → done task=… 46ms                      整合请求 1 → 2
```

### 4.2 判据 6 的红/绿证据

把外层 `FileLock.AcquireAsync` 临时注入回 `SaveAsync`，同一组测试：

```
失败!  - 失败: 2，通过: 0
  System.TimeoutException : The operation has timed out.
    at DreamTaskPersistenceRealLockTests.SaveAsync_WithRealFileOperationService_CompletesWithoutSelfDeadlock()
```

撤销注入后 2/2 通过 —— 说明这条测试真的锁住了那个死锁，不是摆设。

### 4.3 修复前的对照（第一次跑，3 项 FAIL）

```
B  [DREAM-AUTO] fire sessions=5 prior=0
   [DREAM-AUTO] drain timeout 30s — cancel in-flight consolidation（锁会回滚）
   [DREAM-AUTO] fail OperationCanceledException
   done=False 锁体=34340:1796047772520      ← 占锁时刻被当成完成时刻
   服务端整合请求 0 → 0                      ← LLM 请求根本没发出去（③ 卡在写文件）
C  阶段 B 没留下锁，阶段 C 无法证明时间门 —— 直接判 FAIL
```

### 4.4 CI（Linux）首个红灯：测试自身的路径假设

PR 首轮 CI 只有 `unit-tests / Unit - services` 红，正是判据 6 这两条：

```
Failed SaveAsync_WithRealFileOperationService_CompletesWithoutSelfDeadlock [3 ms]
  Expected fs.FileExists(Path.Combine(dir, "tasks", task.Id + ".json")) to be True ... but found False
Failed SaveAsync_TwiceInARow_DoesNotHoldLockAcrossCalls [32 ms]
```

本机（Windows）全绿、CI（Linux）两条红，**不是持久化坏了，是测试路径假设坏了**：

- 跨进程租约文件是 `{目标路径}.jcclease`，由 `CrossProcessLock.TryCreate` 在目标同目录
  `CreateDirectory` + `FileMode.CreateNew` 创建，走的是**物理**文件系统
  （`FileLock.AcquireAsync` 没有 fs 参数，默认 `PhysicalFileSystem`）。
- 测试原来用 `/dream-{guid}`：Windows 上 `Path.GetFullPath` 落到当前盘根（`D:\dream-…`），
  普通用户默认可在盘根建目录 → 租约建成、测试绿，但顺手在盘根留了 10 个空目录（已清）；
  Linux 上 `/` 只有 root 可写 → 租约创建失败 → `FileWriter` 把异常吞成 `FailureResult`
  （`SaveAsync` 只记日志不抛）→ 断言只看得到「文件没落盘」，3 ms 就结束。
- 修法：目录换成 `Path.GetTempPath()` 下唯一子目录，`finally` 里删掉，并给测试类加
  JCC9001 豁免（理由：跨进程租约必须落真实磁盘，内存 fs 下拿不到真锁）。
  改完本地 2/2 绿、盘根与临时目录都无残留；重新注入外层锁仍是两条 `TimeoutException`（§4.2），
  说明换目录没有把回归锁变成摆设。

---

## 5. 施工中发现的旁支（不在本轮修）

1. **一次 `-p` 会建两个会话目录**（`…-parent-1` 与 `…-parent-2`）。两个 `SessionIdFactory.CreateParent()`
   调用点各生成一个，`DefaultSessionId` 缓存的是其中一个。后果是会话门把另一个当成「别的会话」少数一个 ——
   与 TASK126 §1 问② 里「排除当前会话」的意图有偏差，但不会误触（只是更晚触发）。探针的
   `sessions=6`（3 假 + 2 个上一轮的 + 2 个本轮的 − 1 个当前）就是这个现象的账。
2. **`session-gate` 的计数口径**依赖上面那条，等①修好后 `pending` 的语义才与文档一致。
3. **`FileWriter` 拿着注入的 fs，锁却走默认物理 fs**（§4.4 的根因）。`I*FileOperationService` 的
   写/读/删/拷都先对目标路径取 `FileLock`，而 `FileLockService.AcquireAsync` 没有 `IFileSystem` 参数，
   于是「内容写进内存 fs、租约落到真实磁盘」，两者根本不指向同一处 —— 锁保护不到它要保护的写。
   修复要把 `FileLockService → FileLock → NamedMutexMailboxLock`（后者已有 `fs` 参数）贯通一层，
   再让 `FileWriter`/`FileReader`/`FileEditor` 传 `_fs`。波及面比本单大，单独开单做。

