namespace Core.Utils;

/// <summary>
/// 传输帧 — 跨进程传输的数据单元，含源进程标识和负载数据。
/// </summary>
/// <param name="SourceProcessId">源进程标识</param>
/// <param name="Data">负载数据（已序列化的字节）</param>
public sealed record TransportFrame(ProcessId SourceProcessId, ReadOnlyMemory<byte> Data);
