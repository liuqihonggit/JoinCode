# TASK161 文件原子写入收口与单源门禁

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

## 未做（下一步可选）

锁设施本身（`FileLock` / `BatchLock` / `FileLockService` / `NamedMutexMailboxLock`，
849 行、5 个公开类型）未删。第二步可把 5 个类型合并为一个 `FileLease`，
并让 copy/move 只锁目标路径（源码里不再有「同时持两把锁」，锁序死锁结构性消失）。
它影响 6 个模块与 10 处测试，需单独一批回归，不与本次收口混在一起。
