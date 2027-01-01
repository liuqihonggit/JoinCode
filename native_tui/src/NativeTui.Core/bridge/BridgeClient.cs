namespace NativeTui.Core.Bridge;

/// <summary>
/// bridge 引擎客户端 — TUI 父进程封装（ADR 0141）：拉起引擎子进程（stdio 管道），
/// 请求写 stdin（Submit/Interrupt/SetPermissionMode/StopBackgroundTask），事件由 BridgeEventPump
/// 后台排空（DrainEvents）。Dispose：发 quit → 关 stdin → 等引擎退出（无超时 — 关闭即释放）→ 等泵收尾。
/// 引擎 stderr 直通终端（不重定向）：诊断可见且无管道缓冲填满死锁风险。
/// </summary>
public sealed class BridgeClient : IDisposable
{
    private readonly TextWriter _stdin;
    private readonly Process? _process;
    private readonly BridgeEventPump _pump;

    private BridgeClient(Process process, BridgeEventPump pump)
    {
        _process = process;
        _stdin = process.StandardInput;
        _pump = pump;
    }

    /// <summary>测试构造 — 注入 stdin 写面与 stdout 读面（internal — BridgeClientTests 单测协议行；
    /// 无子进程，Dispose 只收事件泵；对齐生产构造的泵启动形态）。</summary>
    internal BridgeClient(TextWriter stdin, TextReader stdout)
    {
        _process = null;
        _stdin = stdin;
        _pump = new BridgeEventPump(stdout);
        _pump.Start();
    }

    /// <summary>引擎进程是否仍存活（测试构造无子进程恒活 — 状态由事件泵 EOF 感知）。</summary>
    public bool IsEngineAlive => _process is null || !_process.HasExited;

    /// <summary>拉起引擎子进程并启动事件泵（exe 不存在 / 启动失败抛异常）。</summary>
    public static BridgeClient Start(string exePath, string arguments = "")
    {
        var psi = new ProcessStartInfo(exePath, arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };
        var process = Process.Start(psi) ?? throw new InvalidOperationException($"引擎进程启动失败：{exePath}");
        var pump = new BridgeEventPump(process.StandardOutput);
        pump.Start();
        return new BridgeClient(process, pump);
    }

    /// <summary>提交用户输入（开始查询，ADR 0165）。</summary>
    public QueryId Submit(string text) => Submit(text, images: null, queryId: null);

    /// <summary>提交用户输入（带图片附件 + queryId — ADR 0165 / TASK066 板块 G G4）：
    /// images 非空时数组随行写出；queryId 显式给出或新生成，写进请求行并同步返回给调用方。</summary>
    /// <param name="text">提交文本（图片占位 [Image #N] 已由 shell 剥离）。</param>
    /// <param name="images">图片附件快照（null/空 = 无附件 — 不带 images 字段）。</param>
    /// <param name="queryId">显式查询身份；null/空时生成。</param>
    /// <returns>生效 queryId。</returns>
    public QueryId Submit(string text, IReadOnlyList<BridgeImageAttachment>? images, QueryId? queryId = null) {
        var effective = queryId is null || queryId.IsEmpty ? QueryId.New() : queryId;
        BridgeProtocol.WriteRequest(_stdin,
            new BridgeRequest.Submit(text, NormalizeImages(images)) { QueryId = effective });
        return effective;
    }

    /// <summary>附件快照归一（G4）：null/空 → null（协议不带字段，旧行为字节等价）；
    /// 非空 → 拷贝为数组（快照隔离 — 外部可变列表不逃逸进协议行）。</summary>
    private static BridgeImageAttachment[]? NormalizeImages(IReadOnlyList<BridgeImageAttachment>? images) =>
        images is { Count: > 0 } ? [.. images] : null;

    /// <summary>打断指定查询（null = 让引擎按旧语义处理全部在途查询）。</summary>
    public void Interrupt(QueryId? queryId = null) =>
        BridgeProtocol.WriteRequest(_stdin, new BridgeRequest.Interrupt { QueryId = queryId });

    /// <summary>轮内注入（TASK412 — 写 stdin steer 请求；即发即返不等回执 — 引擎侧 ServeLoop
    /// 投递 ISteerInputMailbox，无邮箱时回 error 事件，TUI 侧已先行回显用户消息）。
    /// 与 Interrupt 同形态 fire-and-forget：返回 true 表示请求行已写出。</summary>
    /// <param name="text">注入文本（提交原文）。</param>
    public bool Steer(string text) {
        try {
            BridgeProtocol.WriteRequest(_stdin, new BridgeRequest.Steer(text));
            return true;
        } catch (Exception ex) when (ex is IOException or ObjectDisposedException) {
            return false;
        }
    }

    /// <summary>切换权限模式（mode 为协议值 plan/auto/ask/bypass/unattended；生效值以引擎回执事件为准）。</summary>
    public void SetPermissionMode(string mode) =>
        BridgeProtocol.WriteRequest(_stdin, new BridgeRequest.SetPermissionMode(mode));

    /// <summary>停止后台任务（M8-8 — kind: fork|teammate，写 stdin stop_task 请求；
    /// 即发即返不等回执 — 引擎侧 ServeLoop 分派 CancelFork/StopTeammate 后回推 cancelled 终态
    /// background_task 事件，面板即时反馈走事件链，对齐 Interrupt 的发送形态）。</summary>
    /// <param name="kind">任务类别（fork|teammate）</param>
    /// <param name="taskId">任务标识</param>
    public void StopBackgroundTask(string kind, string taskId) =>
        BridgeProtocol.WriteRequest(_stdin, new BridgeRequest.StopTask(kind, taskId));

    /// <summary>排空事件队列（返回本次取出的全部事件）。</summary>
    public IReadOnlyList<BridgeEvent> DrainEvents() => _pump.DrainEvents();

    /// <summary>排空诊断队列（未知 type / 坏 JSON / 流异常，调用方记 stderr）。</summary>
    public IReadOnlyList<string> DrainDiagnostics() => _pump.DrainDiagnostics();

    /// <summary>退出会话：quit → 关 stdin → 等引擎退出 → 等泵收尾 → 释放进程句柄。</summary>
    public void Dispose()
    {
        CloseEngineGracefully();
        _process?.WaitForExit();
        _pump.Dispose();
        _process?.Dispose();
    }

    /// <summary>优雅关闭：发 quit + 关 stdin（引擎已退出/管道断开时跳过 — 尽力而为）。</summary>
    private void CloseEngineGracefully()
    {
        try
        {
            BridgeProtocol.WriteRequest(_stdin, new BridgeRequest.Quit());
            _stdin.Close();
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
