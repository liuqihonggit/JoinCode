/// <summary>
/// TASK163 #136：crossProcess 标记已读必须在「读全量」之前拿租约。
/// 否则锁外读快照、锁内覆盖重写，中间窗口的跨进程追加会被抹掉。
/// </summary>
public sealed class MailboxActorLostUpdateTests {
    [Fact]
    public async Task MarkAsReadWithCrossProcess_KeepsMessageAppendedDuringRead() {
        var root = Path.Combine(Path.GetTempPath(), "jcc-mailbox-lostupdate-" + Guid.NewGuid().ToString("N"));
        var fs = new PhysicalFileSystem();
        fs.CreateDirectory(root);
        var path = Path.Combine(root, "agent.json");
        var first = NewMessage("first", "first");
        var late = NewMessage("late", "late");
        await fs.WriteAllTextAsync(path, Line(first));

        var (proxy, hook) = ReadHookFileSystem.Wrap(fs, path);
        var deferred = false;
        hook.OnBeforeReturningLines = async () => {
            try {
                // 真并发下这是另一个进程：拿不到租约就必须等，不能直接在锁外写。
                await using var lease = await NamedMutexMailboxLock
                    .AcquireAsync(path, TimeSpan.Zero, CancellationToken.None, null, fs);
                await fs.AppendAllTextAsync(path, Line(late));
            } catch (Exception ex) when (ex is TimeoutException or InvalidOperationException) {
                deferred = true;
            }
        };

        await using (var actor = new MailboxActor(proxy, path, crossProcess: true, logger: null)) {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            actor.Tell(new MarkAsReadCmd(new HashSet<MessageId> { first.MessageId }, tcs));
            await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        // 写者被租约挡住时，真实行为是等租约释放后再追加；测试在这里补上那一笔。
        if (deferred) {
            await fs.AppendAllTextAsync(path, Line(late));
        }

        var messages = (await fs.ReadAllLinesAsync(path))
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .Select(line => JsonSerializer.Deserialize(line, MailboxJsonContext.Default.CoordinatorMessage)
                ?? throw new InvalidOperationException("malformed mailbox line"))
            .ToList();

        Assert.True(deferred, "读-改-写窗口内必须有租约挡住并发写者");
        Assert.Equal(2, messages.Count);
        Assert.True(messages.Single(m => m.MessageId == first.MessageId).IsRead);
        Assert.Contains(messages, m => m.MessageId == late.MessageId);

        fs.DeleteDirectory(root, recursive: true);
    }

    private static CoordinatorMessage NewMessage(string id, string content) => new() {
        MessageId = MessageId.From(id),
        FromAgentId = AgentId.From("sender"),
        ToAgentId = AgentId.From("agent"),
        MessageType = "text",
        Content = content,
        SessionId = SessionId.From("session")
    };

    private static string Line(CoordinatorMessage message) =>
        JsonSerializer.Serialize(message, MailboxJsonContext.Default.CoordinatorMessage) + "\n";

    /// <summary>
    /// 只拦截目标邮箱的第一次 ReadAllLinesAsync：在返回旧快照前让「另一个进程」尝试追加。
    /// 用 DispatchProxy 避免为一次时序注入实现整张 IFileSystem 接口。
    /// </summary>
    private class ReadHookFileSystem : DispatchProxy {
        private IFileSystem? _inner;
        private string _path = string.Empty;
        private bool _fired;

        public Func<Task>? OnBeforeReturningLines { get; set; }

        public static (IFileSystem Proxy, ReadHookFileSystem Hook) Wrap(IFileSystem inner, string path) {
            var proxy = DispatchProxy.Create<IFileSystem, ReadHookFileSystem>();
            var hook = (ReadHookFileSystem)(object)proxy;
            hook._inner = inner;
            hook._path = path;
            return (proxy, hook);
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) {
            if (targetMethod is null) throw new ArgumentNullException(nameof(targetMethod));
            if (_inner is null) throw new InvalidOperationException("ReadHookFileSystem 尚未初始化");

            var parameters = targetMethod.GetParameters();
            var callArgs = new object?[parameters.Length];
            for (var i = 0; i < parameters.Length; i++) {
                callArgs[i] = args is not null && i < args.Length ? args[i] : parameters[i].DefaultValue;
            }

            var result = targetMethod.Invoke(_inner, callArgs);
            if (targetMethod.Name == nameof(IFileSystem.ReadAllLinesAsync)
                && callArgs.Length > 0
                && Equals(callArgs[0], _path)
                && !_fired
                && OnBeforeReturningLines is not null
                && result is not null) {
                _fired = true;
                return InterceptAsync((Task<string[]>)result);
            }
            return result;
        }

        private async Task<string[]> InterceptAsync(Task<string[]> readTask) {
            var lines = await readTask;
            var callback = OnBeforeReturningLines;
            if (callback is not null) await callback();
            return lines;
        }
    }
}
