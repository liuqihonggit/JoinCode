namespace Core.Utils;

/// <summary>
/// 传输拓扑接口 — 邮箱跨进程通信的抽象传输层，拓扑可插拔替换。
/// <para>实现：星型（<see cref="TransportTopology.Star"/>）、网状（<see cref="TransportTopology.Mesh"/>）、总线（<see cref="TransportTopology.Bus"/>）。</para>
/// <para>序列化由调用方（如 <c>NamedPipeMailbox</c>）负责，本接口只传输 <see cref="ReadOnlyMemory{T}"/> 字节。</para>
/// <para>主机角色由 <see cref="HostElectionService"/> 选举决定，本接口只负责按角色建立传输管道。</para>
/// </summary>
public interface ITransportTopology : IAsyncDisposable {
    /// <summary>拓扑类型。</summary>
    TransportTopology Kind { get; }

    /// <summary>当前进程角色（主机/从机），由选举决定。</summary>
    ProcessRole Role { get; }

    /// <summary>当前进程标识（PID 或句柄字符串）。</summary>
    ProcessId ProcessId { get; }

    /// <summary>主机进程标识；从机模式下为主机 PID，主机模式下为自身 PID。</summary>
    ProcessId HostProcessId { get; }

    /// <summary>传输层是否已启动。</summary>
    bool IsRunning { get; }

    /// <summary>
    /// 启动传输层 — 主机创建服务器管道，从机连接主机管道。
    /// <para>主机角色由 <see cref="HostElectionService"/> 探测决定。</para>
    /// </summary>
    /// <param name="ct">取消令牌</param>
    ValueTask StartAsync(CancellationToken ct = default);

    /// <summary>
    /// 跨进程发送数据到指定目标进程。
    /// <para>星型拓扑：从机→主机→目标进程；主机→直接转发到目标进程。</para>
    /// <para>目标进程不存在时静默丢弃（best-effort）。</para>
    /// </summary>
    /// <param name="targetProcessId">目标进程标识</param>
    /// <param name="data">负载数据</param>
    /// <param name="ct">取消令牌</param>
    ValueTask SendAsync(ProcessId targetProcessId, ReadOnlyMemory<byte> data, CancellationToken ct = default);

    /// <summary>
    /// 跨进程广播数据到所有已连接进程。
    /// </summary>
    /// <param name="data">负载数据</param>
    /// <param name="ct">取消令牌</param>
    ValueTask BroadcastAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default);

    /// <summary>
    /// 接收跨进程消息流 — 阻塞式 IAsyncEnumerable，传输层运行期间持续产出。
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>传输帧异步流</returns>
    IAsyncEnumerable<TransportFrame> ReceiveAsync(CancellationToken ct = default);

    /// <summary>获取所有已连接的远程进程标识。</summary>
    IReadOnlyCollection<string> GetConnectedProcesses();
}
