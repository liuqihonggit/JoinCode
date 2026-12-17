namespace JoinCode.Gui.WebHost;


/// <summary>
/// 工作区文件树服务（TASK058 P2-B1）：DSH 前端 sidebar-files 的 list/read/readBytes/stat 四一元方法后端。
/// 根目录 = 会话 cwd（SessionInfo.ProjectPath）；path 接受相对路径或根内绝对路径（前端文件树发绝对路径），
/// 解析后必须落在根内（防 ../ 穿越）；version 用「size-mtimeTicks」合成（前端仅透传比较失效，无需内容哈希）。
/// </summary>
internal sealed class DshWorkspaceFilesService(DshSessionStore sessions, IFileSystem fs) {
    /// <summary>列出目录条目（目录在前、名称不区分大小写排序），截断阈值 500</summary>
    internal async Task<DshRpcResult> ListAsync(string sessionId, string path, CancellationToken cancellationToken) {
        var (error, absolutePath) = await ResolveRootedAsync(sessionId, path, cancellationToken);
        if (error is not null || absolutePath is null) {
            return error ?? AsInternalError();
        }
        if (!fs.DirectoryExists(absolutePath)) {
            return DshRpcResults.Fail("workspaceFiles/not-found", $"目录不存在：{path}；在文件树里刷新后重试");
        }
        var directories = fs.GetDirectories(absolutePath, "*", SearchOption.TopDirectoryOnly)
            .Select(name => Path.GetFileName(name))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase);
        var files = fs.GetFiles(absolutePath, "*", SearchOption.TopDirectoryOnly)
            .Select(fullPath => new { Name = Path.GetFileName(fullPath), Size = TryGetLength(fullPath) })
            .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase);
        var entries = new List<DshWorkspaceFileEntry>();
        foreach (var name in directories) {
            entries.Add(new DshWorkspaceFileEntry { Name = name, Type = "directory" });
        }
        foreach (var file in files) {
            entries.Add(new DshWorkspaceFileEntry { Name = file.Name, Type = "file", Size = file.Size });
        }
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(
            new DshWorkspaceFilesListResult { Path = path, Entries = entries, Truncated = entries.Count > 500 },
            DshJsonContext.Default.DshWorkspaceFilesListResult));
    }

    /// <summary>读文本（v1 全量读 + 行数统计 + eof；range 分页属深化项，offset 恒 0）</summary>
    internal async Task<DshRpcResult> ReadAsync(string sessionId, string path, CancellationToken cancellationToken) {
        var (error, absolutePath) = await ResolveRootedAsync(sessionId, path, cancellationToken);
        if (error is not null || absolutePath is null) {
            return error ?? AsInternalError();
        }
        if (!fs.FileExists(absolutePath)) {
            return DshRpcResults.Fail("workspaceFiles/not-found", $"文件不存在：{path}；在文件树里刷新后重试");
        }
        var text = await fs.ReadAllTextAsync(absolutePath, cancellationToken);
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(
            new DshWorkspaceFilesReadResult {
                Offset = 0, Text = text, Lines = 1 + text.Count('\n'), Eof = true,
                AbsolutePath = absolutePath, Version = VersionFor(absolutePath),
            },
            DshJsonContext.Default.DshWorkspaceFilesReadResult));
    }

    /// <summary>
    /// 读字节：原始字节走 multipart 二进制附件（前端 readBytes 契约 data 为 Uint8Array，
    /// JSON 里只能给 null 占位，base64 字符串会被 zod 判 invalid_type）；
    /// v1 全量读，大文件分页属深化项。
    /// </summary>
    internal async Task<DshRpcResult> ReadBytesAsync(string sessionId, string path, CancellationToken cancellationToken) {
        var (error, absolutePath) = await ResolveRootedAsync(sessionId, path, cancellationToken);
        if (error is not null || absolutePath is null) {
            return error ?? AsInternalError();
        }
        if (!fs.FileExists(absolutePath)) {
            return DshRpcResults.Fail("workspaceFiles/not-found", $"文件不存在：{path}；在文件树里刷新后重试");
        }
        var bytes = await fs.ReadAllBytesAsync(absolutePath, cancellationToken);
        var value = JsonSerializer.SerializeToElement(
            new DshWorkspaceFilesReadBytesResult {
                Offset = 0, Data = null, Eof = true,
                AbsolutePath = absolutePath, Version = VersionFor(absolutePath),
            },
            DshJsonContext.Default.DshWorkspaceFilesReadBytesResult);
        return DshRpcResults.Ok(value, new DshRpcBinaryAttachment(["data"], bytes));
    }

    /// <summary>文件元数据（绝对路径 + version）</summary>
    internal async Task<DshRpcResult> StatAsync(string sessionId, string path, CancellationToken cancellationToken) {
        var (error, absolutePath) = await ResolveRootedAsync(sessionId, path, cancellationToken);
        if (error is not null || absolutePath is null) {
            return error ?? AsInternalError();
        }
        if (!fs.FileExists(absolutePath)) {
            return DshRpcResults.Fail("workspaceFiles/not-found", $"文件不存在：{path}；在文件树里刷新后重试");
        }
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(
            new DshWorkspaceFilesStatResult { AbsolutePath = absolutePath, Version = VersionFor(absolutePath) },
            DshJsonContext.Default.DshWorkspaceFilesStatResult));
    }

    /// <summary>
    /// 把「会话 cwd + 相对路径」或「工作区内绝对路径」解析为根内绝对路径。
    /// DSH 前端文件树会把 state.root（绝对路径）原样作为 path 发送，因此绝对形态必须支持；
    /// 两种形态都做弹栈式 .. 解析，越界返回引导错误（非异常）。
    /// </summary>
    private async Task<(DshRpcResult? Error, string? AbsolutePath)> ResolveRootedAsync(string sessionId, string path, CancellationToken cancellationToken) {
        var cwd = await sessions.GetSessionCwdAsync(sessionId, cancellationToken);
        if (string.IsNullOrWhiteSpace(cwd)) {
            return (DshRpcResults.Fail("workspaceFiles/rejected",
                $"会话 {sessionId} 无工作目录（meta.json 缺 ProjectPath）；用 workspace/create 建会话或重开会话后重试"), null);
        }
        // 手工段解析（弹栈式防穿越）：不用 Path.GetFullPath —— 它会给「/x/y」补盘符，
        // 与 InMemoryFileSystem 的字面量路径键不匹配；弹栈法同时杜绝「根前缀碰撞」误判
        var root = cwd.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var rootSegments = SplitSegments(root);
        if (Path.IsPathRooted(path)) {
            var absoluteSegments = NormalizeAbsolutePath(path);
            if (absoluteSegments is null
                || absoluteSegments.Count < rootSegments.Count
                || !rootSegments.SequenceEqual(absoluteSegments.Take(rootSegments.Count), StringComparer.OrdinalIgnoreCase)) {
                return (DshRpcResults.Fail("workspaceFiles/rejected",
                    $"路径 {path} 解析到工作区外（根={root}）；请使用工作区内路径或 workspaceFiles/* 返回的绝对路径"), null);
            }
            var tail = absoluteSegments.Skip(rootSegments.Count).ToArray();
            return (null, tail.Length == 0 ? root : root + Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, tail));
        }
        var segments = new List<string>(rootSegments);
        foreach (var part in SplitSegments(path)) {
            if (part == "..") {
                if (segments.Count <= rootSegments.Count) {
                    return (DshRpcResults.Fail("workspaceFiles/rejected",
                        $"路径 {path} 解析到工作区外（根={root}）；请使用工作区内的相对路径"), null);
                }
                segments.RemoveAt(segments.Count - 1);
                continue;
            }
            segments.Add(part);
        }
        return (null, segments.Count == rootSegments.Count
            ? root
            : root + Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, segments.Skip(rootSegments.Count)));
    }

    /// <summary>按两种分隔符切段，丢弃空段与「.」</summary>
    private static List<string> SplitSegments(string path) =>
        [.. path.Split('/', '\\').Where(part => part is not ("" or "."))];

    /// <summary>绝对路径弹栈归一（处理 . 与 ..）；越过根（如 /..）返回 null</summary>
    private static List<string>? NormalizeAbsolutePath(string path) {
        var stack = new List<string>();
        foreach (var part in SplitSegments(path)) {
            if (part == "..") {
                if (stack.Count == 0) {
                    return null;
                }
                stack.RemoveAt(stack.Count - 1);
                continue;
            }
            stack.Add(part);
        }
        return stack.Count == 0 ? null : stack;
    }

    /// <summary>version 合成：size-mtimeTicks（前端透传比较失效即可，无需内容哈希）</summary>
    private string VersionFor(string absolutePath) {
        var length = TryGetLength(absolutePath) ?? 0;
        var mtime = fs.GetLastWriteTimeUtc(absolutePath).Ticks;
        return $"{length}-{mtime}";
    }

    private long? TryGetLength(string absolutePath) {
        try {
            return new FileInfo(absolutePath).Length;
        } catch (Exception) {
            return null;
        }
    }

    private static DshRpcResult AsInternalError() => DshRpcResults.Fail(
        "workspaceFiles/rejected", "路径解析失败（内部错误）；请刷新文件树后重试");

    /// <summary>变更帧通道产物（Lease 释放 = 解绑 watcher + 完成通道；宿主发 ready 帧后消费 Frames）</summary>
    internal sealed record ChangeFeed(DshRpcResult? Error, Channel<JsonElement>? Frames, IDisposable? Lease);

    /// <summary>
    /// 创建目录变更帧流（workspaceFiles/changes，TASK058 P2-B4）：
    /// IFileSystem.Watch 统一工厂（内存实现自带写联动，物理实现包装 FileSystemWatcher 内置防抖）；
    /// 事件 → 帧：Created/Changed → <c>{kind:"change", change:{absolutePath, version}}</c>（version 复用
    /// size-mtime 合成），Deleted → <c>change.absent=true</c>。lease 释放即解绑并完成通道（幂等）。
    /// </summary>
    /// <param name="sessionId">会话 ID（根 = 会话 cwd）</param>
    /// <param name="path">相对目录路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    internal async Task<ChangeFeed> CreateChangeFeedAsync(string sessionId, string path, CancellationToken cancellationToken) {
        var (error, absolutePath) = await ResolveRootedAsync(sessionId, path, cancellationToken);
        if (error is not null || absolutePath is null) {
            return new ChangeFeed(error ?? AsInternalError(), null, null);
        }
        if (!fs.DirectoryExists(absolutePath)) {
            return new ChangeFeed(DshRpcResults.Fail("workspaceFiles/not-found",
                $"目录不存在：{path}；在文件树里刷新后重试"), null, null);
        }
        var watcher = fs.Watch(absolutePath);
        watcher.IncludeSubdirectories = false;
        watcher.EnableRaisingEvents = true;
        // 帧携带文件最新版本,容量有界 + 丢最旧:编辑器重连拿到最新版本即可收敛
        var frames = Channel.CreateBounded<JsonElement>(new BoundedChannelOptions(512) {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        void OnChange(object? sender, FileChangedEventArgs e) {
            if (e.ChangeType == WatcherChangeTypes.Deleted) {
                frames.Writer.TryWrite(JsonSerializer.SerializeToElement(
                    new DshFileChangeFrame { Change = new DshFileChange { AbsolutePath = e.FullPath, Absent = true } },
                    DshJsonContext.Default.DshFileChangeFrame));
                return;
            }
            var version = fs.FileExists(e.FullPath) ? VersionFor(e.FullPath) : "0";
            frames.Writer.TryWrite(JsonSerializer.SerializeToElement(
                new DshFileChangeFrame { Change = new DshFileChange { AbsolutePath = e.FullPath, Version = version } },
                DshJsonContext.Default.DshFileChangeFrame));
        }
        var changedSubscription = watcher.SubscribeChanged(OnChange);
        var createdSubscription = watcher.SubscribeCreated(OnChange);
        var deletedSubscription = watcher.SubscribeDeleted(OnChange);
        var lease = new ChangeFeedLease(watcher, changedSubscription, createdSubscription, deletedSubscription, frames);
        return new ChangeFeed(null, frames, lease);
    }

    /// <summary>变更流租约 — 释放订阅凭证 + 完成通道 + 异步释放 watcher（幂等）</summary>
    private sealed class ChangeFeedLease(
        IFileSystemWatcher watcher,
        IDisposable changedSubscription,
        IDisposable createdSubscription,
        IDisposable deletedSubscription,
        Channel<JsonElement> frames) : IDisposable {
        private int _disposed;

        /// <summary>释放订阅 + 完成通道 + 后台释放 watcher（幂等）</summary>
        [SuppressMessage("AotSafety", "JCC9200", Justification = "AGENTS 资源规范允许的 fire-and-forget 后台释放：同步 Dispose 内不能 await 自己；异常经 ContinueWith 记日志不吞")]
        public void Dispose() {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) {
                return;
            }
            changedSubscription.Dispose();
            createdSubscription.Dispose();
            deletedSubscription.Dispose();
            frames.Writer.TryComplete();
            _ = watcher.DisposeAsync().AsTask().ContinueWith(
                static t => GuiDiag.Log($"[DSH-FILES] watcher dispose failed: {t.Exception?.Message}"),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
    }
}
