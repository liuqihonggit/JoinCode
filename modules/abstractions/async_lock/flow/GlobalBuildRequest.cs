namespace Core.Utils;

/// <summary>编译请求 — 全局编译队列的工作单元。</summary>
public sealed record GlobalBuildRequest {
    /// <summary>请求唯一标识。</summary>
    public required RequestId RequestId { get; init; }

    /// <summary>项目路径（csproj/sln/slnx）。</summary>
    public required string ProjectPath { get; init; }

    /// <summary>编译参数（如 --no-incremental、-c Release）。</summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>请求进程标识。</summary>
    public required ProcessId RequestingProcessId { get; init; }

    /// <summary>请求时间戳。</summary>
    public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
}
