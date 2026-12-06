# TASK161 文件原子写入收口与单源门禁
<!-- TASK-STATUS
status: in_progress
evidence: 
updated: 2026-12-06
-->


- 状态: done
- 日期: 2026-12-01
- 关联: TASK160、ADR 0158 D6

## 背景

TASK160 修掉的 Delete 自锁，根因不是锁本身，而是同一套「取租约 → 写临时文件 → rename」
在 `FileWriter`、`FileEditor`、`ThrottledFileService`、`FileOperationService` 里各写了一份，
共 9 处租约获取点，每处自带 `IsTestEnvironment() ? 5s : 30s` 与错误处理。
改一处、漏一处就会重新长出自锁；流追踪只能事后兜住，不能阻止新增副本。

## 决策

1. 新增 `AtomicFile`（`io/services/file_ops/AtomicFile.cs`）作为唯一实现，提供
   `ReadSnapshotAsync / WriteAsync / DeleteAsync / CopyAsync / MoveAsync`，
   租约超时策略只在 `AtomicFile.LeaseTimeout` 一处。
2. 四个文件服务改为调用 `AtomicFile`，删除各自私有的 lock+temp+rename 与超时嗅探。
   `ThrottledFileService.WriteFileWithEncodingAsync`、`FileOperationService.WriteFileWithEncodingAsync`
   原本**完全没有加租约**（只做 temp+rename），收口后与普通写入一致。
3. 读路径仍持租约。原本设想「读者不加锁，靠原子替换保证快照一致」，实测不成立：
   Windows 上 `MoveFile` 覆盖一个被打开的读句柄返回 `UnauthorizedAccessException`
   （即使读句柄声明了 `FileShare.Delete`，删除目录项可以、rename 覆盖不行）。
   该方案已否决，理由留在 `AtomicFile` 的类型注释里，避免后人再试一遍。
4. 新增门禁 `non_deliverables_tools/scripts/Verify-AtomicFileSingleWriter.py` 并接入 CI：
   `file_ops` 下除 `AtomicFile.cs` 外不得出现 `FileLockService.Acquire*`，
   也不得同时出现 `".tmp"` 与 `MoveFile(`；同时校验 `AtomicFile.cs` 自身未被架空。

## 改动

| 文件 | 变化 |
|------|------|
| `AtomicFile.cs` | 新增 121 行，唯一租约/临时文件/rename 实现 |
| `FileWriter.cs` | 255 → 176 行，删 5 个私有加锁写入方法 |
| `FileEditor.cs` | 762 → 712 行，3 个私有方法改为委托 |
| `ThrottledFileService.cs` | 551 → 533 行，两处写入改为委托，去掉固定 30s 与手写 temp |
| `FileOperationService.cs` | 330 → 323 行，`WriteFileWithEncodingAsync` 改为委托（原先无租约） |
| `ci-unit-tests.yml` | 新增一条原子写入门禁步骤 |

文件服务内租约获取点：9 处（分散 4 文件）→ 5 处（全在 `AtomicFile.cs`）。

## 验收

先写测试后改实现，测试在改动前对旧实现同样成立，改动后仍全绿：

- 新增 `AtomicFileAcceptanceTests`（3 例）：
  - 8 写者 × 3 轮并发写同一路径 → 全部成功，最终内容完整等于某一载荷（无拼接/截断）；
  - 40 次写与 200 次读并发 → 读者每次看到完整内容，写者零失败；
  - 写与删并发 15+15 → 无异常，终态要么完整要么不存在。
- 回归（全绿，用例数与改动前一致或 +3）：
  - `Infra.IO.Tests` 334（原 331 + 新增 3）
  - `Infra.Utils.Tests` 563
  - `Dream.Tests` 221
  - `Agents.Tests` 646
- 门禁：`Verify-AtomicFileSingleWriter.py` 通过（5 处全在 AtomicFile）；
  `Verify-NoLockPrimitives.py` 通过（28 文件 64 处，与基线一致）；
  `Verify-StyleGate.py` 总计 1822，与基线一致。

## CI 红修复：租约锚点必须跟随内容所在的文件系统（2026-12-01）

首批 PR 的 `Unit - abstractions` 红了 4 例，全在 `FileOperationServiceMetadataTests`。
根因不是锁，是 **TASK159 §5.3 那个遗留被我扩散了**：`AtomicFile` 用默认物理文件系统加租约，
内容却写进注入的 `IFileSystem`。测试用内存文件系统 + `/test/x.txt`，Linux 上 `/test` 不可写
→ 加租约抛异常 → 被 `FileOperationService` 吞成 `FailureResult` → 断言只看得到「没写成」。
Windows 本地跑不出来（`/test` 映射到盘根，普通用户可建目录），所以上一批漏掉，因为
本地只跑了 4 个项目、没跑 `Infra.Services.Tests`。

修法（不是把测试期望改掉）：

1. `IFileSystem` 新增 `IsProcessShared`：真实磁盘/网络盘 `true`，内存实现 `false`。
   它回答的是「跨进程租约在这里有没有意义」——另一个进程看不到的字节，加跨进程锁是自欺欺人。
2. `FileLockService` / `FileLock` 新增携带 `IFileSystem` 的重载（保留原签名，避免未重编程序集
   `MissingMethodException`），`AtomicFile` 把注入的 `fs` 一路传下去。
3. `NamedMutexMailboxLock`：`fs` 非共享时只保留进程内占位，跳过 `CrossProcessLock`。
   一处判断，同时解决两个方向的问题——物理盘仍有跨进程互斥，内存 fs 不再去建不存在的目录
   （两者都实测过：内存 fs 的 `CreateStream` 返回不可追加的 `MemoryStream`，
   租约心跳 `Memory stream is not expandable`，会把写入整条拖挂）。
4. 新增反证测试 `AtomicFileAcceptanceTests.LeaseFollowsInjectedFileSystem_LeavesNoPhysicalArtifacts`：
   唯一的虚拟目录名下写文件，断言磁盘上不出现该目录。**已确认对旧实现变红**
   （`Expected Directory.Exists(physicalDir) to be False, but found True`），修复后转绿。

回归（`Unit - abstractions` job 的全部 9 个项目）：

| 项目 | 结果 |
|------|------|
| `Infra.IO.Tests` | 335（原 334 + 新增 1） |
| `Infra.Services.Tests` | 437（原先红 4 例） |
| `Infra.Utils.Tests` | 563 |
| `Abs.Core / Abs.Ai / Abs.Guard / Abs.Hands` | 467 / 104 / 107 / 65 |
| `BclBridge.Tests` | 41 |
| `AsyncLock.Tests` | 546 |

另跑 `Dream.Tests` 221、`Agents.Tests` 646，全绿；三道门禁与基线一致（StyleGate 1822、
锁原语 28 文件 64 处、原子写入 5 处全在 `AtomicFile`）。

教训（写进门禁口径之外的操作纪律）：**改了 `IFileSystem` / 锁设施，回归要按 CI job 的项目清单跑，
不能凭「我记得相关的都跑了」**——这次就是漏了 `Infra.Services.Tests` 这一份。

## 后续进展

本节原列「5 个公开类型合并为 `FileLease`」为下一步可选项，已由 TASK162 完成：
`FileLock` / `BatchLock` / `BatchLockResult` / `FileLockService` 归档，公开类型收敛为
`NamedMutexMailboxLock` 一个；多路径租约由 internal `MultiLease` 统一排序并共享超时预算。
TASK162 §5 记录了当时未做的命名重命名与 `CrossProcessLock` 简化，本轮决定不做（命名纯债务、租约重写风险大于收益）。
后续批次又收紧了三处租约语义：`MultiLease` 按操作系统选路径比较器（Linux 上不再折叠大小写不同的路径）、
进程内占位与跨进程租约共享单一超时预算（不再 2×timeout）、继承流兄弟任务按保守同链重入处理并补测试。
`MailboxActor` 的跨进程标记已读也改为从读取开始持租约，消除读-改-写窗口丢追加。
