namespace JoinCode.Cli.Display;

/// <summary>
/// Console I/O Actor — 将所有 Console 读写操作封装为命令，通过 Channel FIFO 串行化执行。
/// <para>消除后台异步输出（如 ILogger→AddConsole→Console.Out）与主线程 Console.ReadLine 的竞态。</para>
/// <para>架构决策见 ADR 0100。复用 ActorBase&lt;TCommand, TOut&gt;（foundation/AsyncLock）。</para>
/// </summary>
public sealed class ConsoleActor : ActorBase<ConsoleCommand, Unit> {
    private readonly TextWriter _realOut;

    /// <summary>
    /// 创建 ConsoleActor — realOut 为 Init 时捕获的原始 Console.Out，Actor 内部输出走此实例
    /// </summary>
    public ConsoleActor(TextWriter realOut) : base() {
        _realOut = realOut;
    }

    /// <summary>处理 Console 命令 — 按 Command 类型分派到对应 Console I/O 操作并串行化执行</summary>
    /// <param name="command">要处理的 Console 命令</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>表示异步处理操作的任务</returns>
    protected override void Handle(ConsoleCommand command, CancellationToken ct) {
        switch (command) {
            case WriteLineCmd(var text):
            if (text is null) _realOut.WriteLine();
            else _realOut.WriteLine(text);
            _realOut.Flush();
            break;

            case WriteRawCmd(var text):
            _realOut.Write(text);
            _realOut.Flush();
            break;

            case ReadLineCmd(var reply):
            reply.TrySetResult(System.Console.IsInputRedirected
                ? System.Console.In.ReadLine() ?? string.Empty
                : System.Console.ReadLine() ?? string.Empty);
            break;

            case ReadLineRawCmd(var reply):
            reply.TrySetResult(System.Console.IsInputRedirected
                ? System.Console.In.ReadLine()
                : System.Console.ReadLine());
            break;

            case ReadKeyCmd(var intercept, var reply):
            reply.TrySetResult(System.Console.IsInputRedirected
                ? default
                : System.Console.ReadKey(intercept));
            break;

            case ClearScreenCmd:
            if (!System.Console.IsOutputRedirected)
                System.Console.Clear();
            break;

            case SetCursorPositionCmd(var left, var top):
            System.Console.SetCursorPosition(left, top);
            break;

            case SetColorCmd(var color, var reply):
            var prev = System.Console.ForegroundColor;
            System.Console.ForegroundColor = color;
            reply.TrySetResult(prev);
            break;

            case ResetColorCmd:
            System.Console.ResetColor();
            break;

            case FlushCmd:
            _realOut.Flush();
            break;

            case BarrierCmd(var reply):
            reply.TrySetResult(true);
            break;
        }
    }

    /// <summary>
    /// 退出前同步排空 — 入队屏障并等待其被处理（FIFO 保证此前的写入都已落到终端）。
    /// <para>WriteLine 等是发完即走：进程在 Consumer 处理完之前退出，排队的输出就丢了。真机实测：
    /// 真实终端里 jcc --version 与 jcc -h 退出码 0 却一个字都不打印（重定向路径是同步写，CI 永远发现不了）。</para>
    /// <para>必须带短超时：Consumer 可能正阻塞在 ReadLine，无限等待会把退出拖住。</para>
    /// </summary>
    /// <param name="timeout">最长等待时间</param>
    /// <returns>排空成功为 true；超时或通道已关闭为 false</returns>
    public bool TryDrain(TimeSpan timeout) {
        if (IsDisposed) return false;  // Consumer 已停止：没有可排空的东西，也不能干等满超时
        var reply = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        return TrySend(new BarrierCmd(reply)) && reply.Task.Wait(timeout);
    }

    /// <summary>写入一行（经过 Actor 串行化）</summary>
    public void WriteLine(string? text = null) => TrySend(new WriteLineCmd(text));

    /// <summary>写入原始文本（经过 Actor 串行化）</summary>
    public void WriteRaw(string text) => TrySend(new WriteRawCmd(text));

    /// <summary>
    /// 读取一行 — 经过 Actor 串行化，确保 ReadLine 期间无后台输出交错。
    /// <para>同步阻塞等待 Actor 处理完成（CLI 场景无 SynchronizationContext，不会死锁）。</para>
    /// </summary>
    public string ReadLine() {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        TrySend(new ReadLineCmd(tcs));
        return tcs.Task.GetAwaiter().GetResult();  // style-allow: sync-block — Actor 同步门面: CLI 无 SynchronizationContext, 公共契约同步返回
    }

    /// <summary>
    /// 读取一行（保留 null EOF 语义）— 经过 Actor 串行化。
    /// <para>返回 null 表示 EOF（管道关闭），与 Console.ReadLine() 语义一致。</para>
    /// </summary>
    public string? ReadLineOrNull() {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        TrySend(new ReadLineRawCmd(tcs));
        return tcs.Task.GetAwaiter().GetResult();  // style-allow: sync-block — Actor 同步门面: CLI 无 SynchronizationContext, 公共契约同步返回
    }

    /// <summary>
    /// 读取一个按键 — 经过 Actor 串行化。
    /// </summary>
    public ConsoleKeyInfo ReadKey(bool intercept = false) {
        var tcs = new TaskCompletionSource<ConsoleKeyInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        TrySend(new ReadKeyCmd(intercept, tcs));
        return tcs.Task.GetAwaiter().GetResult();  // style-allow: sync-block — Actor 同步门面: CLI 无 SynchronizationContext, 公共契约同步返回
    }

    /// <summary>清屏（经过 Actor 串行化）</summary>
    public void ClearScreen() => TrySend(new ClearScreenCmd());

    /// <summary>设置光标位置（经过 Actor 串行化）</summary>
    public void SetCursorPosition(int left, int top) => TrySend(new SetCursorPositionCmd(left, top));

    /// <summary>
    /// 设置前景色 — 返回之前的颜色（经过 Actor 串行化）
    /// </summary>
    public ConsoleColor SetColor(ConsoleColor color) {
        var tcs = new TaskCompletionSource<ConsoleColor>(TaskCreationOptions.RunContinuationsAsynchronously);
        TrySend(new SetColorCmd(color, tcs));
        return tcs.Task.GetAwaiter().GetResult();  // style-allow: sync-block — Actor 同步门面: CLI 无 SynchronizationContext, 公共契约同步返回
    }

    /// <summary>重置颜色（经过 Actor 串行化）</summary>
    public void ResetColor() => TrySend(new ResetColorCmd());

    /// <summary>刷新输出缓冲（经过 Actor 串行化）</summary>
    public void Flush() => TrySend(new FlushCmd());
}

/// <summary>Console I/O 命令基类 — 所有命令通过 Channel FIFO 串行执行</summary>
public abstract record ConsoleCommand;

/// <summary>写入一行</summary>
public sealed record WriteLineCmd(string? Text) : ConsoleCommand;

/// <summary>写入原始文本（不换行）</summary>
public sealed record WriteRawCmd(string Text) : ConsoleCommand;

/// <summary>读取一行 — Reply 在 Actor 处理时完成</summary>
public sealed record ReadLineCmd(TaskCompletionSource<string> Reply) : ConsoleCommand;

/// <summary>读取一行（保留 null EOF 语义）— Reply 在 Actor 处理时完成</summary>
public sealed record ReadLineRawCmd(TaskCompletionSource<string?> Reply) : ConsoleCommand;

/// <summary>读取一个按键 — Reply 在 Actor 处理时完成</summary>
public sealed record ReadKeyCmd(bool Intercept, TaskCompletionSource<ConsoleKeyInfo> Reply) : ConsoleCommand;

/// <summary>清屏</summary>
public sealed record ClearScreenCmd : ConsoleCommand;

/// <summary>设置光标位置</summary>
public sealed record SetCursorPositionCmd(int Left, int Top) : ConsoleCommand;

/// <summary>设置前景色 — Reply 返回之前的颜色</summary>
public sealed record SetColorCmd(ConsoleColor Color, TaskCompletionSource<ConsoleColor> Reply) : ConsoleCommand;

/// <summary>重置颜色</summary>
public sealed record ResetColorCmd : ConsoleCommand;

/// <summary>刷新输出缓冲</summary>
public sealed record FlushCmd : ConsoleCommand;

/// <summary>排空屏障 — 被处理即说明此前的命令全部完成；用于进程退出前的同步排空</summary>
public sealed record BarrierCmd(TaskCompletionSource<bool> Reply) : ConsoleCommand;