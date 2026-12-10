# FIX007. gh 缓存目录不可写导致 jcc gh 整体不可用

> 📍 导航: [docs/README.md](../../README.md)（唯一入口）

- 状态：fixed（根因修复并真机验收，见 §3/§4）
- 日期：2026-12-11
- 关联：GhHost（modules/tools/gh）、PithosKvStore、CodeArts Agent 沙箱

## 1. 复现

在 CodeArts Agent 沙箱内（用户主目录写保护）执行任意 jcc gh 工具命令：

```
> jcc gh pr list
Unhandled exception. System.TypeInitializationException: The type initializer for 'JoinCode.Gh.GhDispatcher' threw an exception.
 ---> System.UnauthorizedAccessException: Access to the path 'C:\Users\54076\.jcc\gh_cache\kvstore\wal.log' is denied.
   at PithosDB.Core.WriteAheadLog.Open(String path, WalSyncMode syncMode, Int32 syncIntervalMs) in ...\WriteAheadLog.cs:line 56
   at PithosDB.Core.PithosDb.Open(String directory, PithosOptions options) in ...\PithosDb.cs:line 141
   at JoinCode.Persistence.KvStore.PithosKvStore..ctor(String dataDirectory, PithosOptions? options) in ...\PithosKvStore.cs:line 19
   at JoinCode.Gh.GhHost.BuildHandler() in ...\GhHost.cs:line 46
   at JoinCode.Gh.GhDispatcher..cctor() in ...\GhDispatcher.cs:line 5
```

同一环境下的取证结果：

- `C:\Users\54076\.jcc`、`C:\Users\54076\.codeartsdoer`、用户主目录根：新建文件均 `Access to the path is denied`
- `%TEMP%`、`D:\project\w3`：可写
- `icacls` 显示 `.jcc` ACL 为 Everyone 完全控制；Defender 受控文件夹访问为关闭
- 进程链：`powershell -> bash -> windows_sandbox.exe -> codearts.exe`，确认为 CodeArts Agent 沙箱对用户主目录的写保护

对照实验：设置 `JCC_APP_DATA_FOLDER` 指向可写目录后，同一份旧版 jcc gh 可正常工作（`EXIT=0`，缓存命中正常）。

## 2. 根因

两层问题叠加：

1. **触发条件（环境）**：CodeArts Agent 沙箱禁止写用户主目录，`~/.jcc/gh_cache/kvstore` 无法创建 WAL 文件，`WriteAheadLog.Open` 抛 `UnauthorizedAccessException`。
2. **放大缺陷（代码）**：`GhHost.BuildHandler()` 在创建 `PithosKvStore` 时无任何异常处理，而 `GhDispatcher` 的静态字段 `s_handler` 直接调用 `BuildHandler()`。类型初始化器一旦抛异常，整个 `GhDispatcher` 变为不可用——所有 gh 工具命令（包括 `jcc gh --help` 之后的任何调用）全部崩溃。

`GitHubToolHandlers` 的构造签名本就支持 `IKvStore? kvStore = null`（`GhCacheService` 的 NoOp 路径），说明「无缓存运行」是既有设计能力；本次缺陷是宿主层没有使用这个降级能力。

## 3. 修复

`modules/tools/gh/GhHost.cs`：缓存初始化包进 `try/catch`，失败时：

- `s_kvStore = null`，走既有 NoOp 缓存路径
- `JCC_GH_DEBUG=1` 时向 stderr 输出一行降级诊断（缓存目录 + 异常类型 + 消息）
- gh 主功能（API 调用、git 操作、日志下载）不受影响，仅失去跨进程缓存加速

## 4. 验收

编译：`dotnet build modules/tools/gh/gh.csproj -c Debug` 与 `dotnet build modules/apps/cli/JoinCode.csproj -c Debug` 均为 0 警告 0 错误。

真机验收 A（沙箱内，`.jcc` 不可写）：

```
[gh] 缓存目录不可用，已降级为无缓存运行: C:\Users\54076\.jcc\gh_cache\kvstore | UnauthorizedAccessException: Access to the path 'C:\Users\54076\.jcc\gh_cache\kvstore\wal.log' is denied.
[gh] gh 缓存未生效: IKvStore 为 null(path=repos/liuqihonggit/JoinCode/pulls) — 本次结果不会落盘,下次仍要重新请求
PR#	状态	标题	作者	分支
<gh-meta>⏱ 1028ms | 网络 817ms | LSM读 2ms | LSM写 9ms | 解析 0ms | 缓存 命中0 未命中1</gh-meta>
EXIT=0
```

真机验收 B（可写目录对照，`JCC_APP_DATA_FOLDER` 指向 %TEMP%）：

```
--- RUN1 ---
[gh] gh 缓存已写入 path=repos/liuqihonggit/JoinCode/pulls bytes=2
PR#	状态	标题	作者	分支
<gh-meta>⏱ 1053ms | 网络 831ms | LSM读 8ms | LSM写 12ms | 解析 0ms | 缓存 命中0 未命中1</gh-meta>
EXIT1=0
--- RUN2 ---
<gh-meta>⏱ 226ms | 网络 14ms | LSM读 12ms | LSM写 0ms | 解析 0ms | 缓存 命中1 未命中0</gh-meta>
PR#	状态	标题	作者	分支
EXIT2=0
```

覆盖路径：缓存不可用降级成功、缓存可用写入/命中均正常、失败路径不再抛类型初始化异常。

未验证：非沙箱的普通终端（预期与验收 B 一致，目录可写时走缓存）。

<!-- 🤖 Auto Decision: 缓存初始化失败仅降级不阻塞主功能 | 原因: GhDispatcher 静态构造强依赖 BuildHandler，任何缓存异常会让全部 gh 工具不可用；GitHubToolHandlers 已支持 kvStore=null 的 NoOp 设计 | 替代方案: OpenInMemory（进程退出即丢，价值低且掩盖问题）| 验证: 沙箱内降级 EXIT=0 + 可写目录缓存命中对照 -->
