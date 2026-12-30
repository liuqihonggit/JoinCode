namespace Core.Bridge;

/// <summary>
/// Bridge 环境注册请求 — 对齐 TS 端 POST /v1/environments/bridge
/// </summary>
public sealed partial class BridgeEnvironmentRegistration {
    /// <summary>Bridge ID — 对齐 TS 端 bridge_id</summary>
    [JsonPropertyName("bridge_id")]
    public required BridgeId BridgeId { get; init; }

    /// <summary>机器名 — 对齐 TS 端 machine_name</summary>
    [JsonPropertyName("machine_name")]
    public string? MachineName { get; init; }

    /// <summary>工作目录 — 对齐 TS 端 dir</summary>
    [JsonPropertyName("dir")]
    public string? Dir { get; init; }

    /// <summary>Git 分支 — 对齐 TS 端 branch</summary>
    [JsonPropertyName("branch")]
    public string? Branch { get; init; }

    /// <summary>Git 仓库 URL — 对齐 TS 端 git_repo_url</summary>
    [JsonPropertyName("git_repo_url")]
    public string? GitRepoUrl { get; init; }

    /// <summary>最大会话数 — 对齐 TS 端 max_sessions</summary>
    [JsonPropertyName("max_sessions")]
    public int MaxSessions { get; init; }

    /// <summary>派生模式 — 对齐 TS 端 spawn_mode</summary>
    [JsonPropertyName("spawn_mode")]
    public string? SpawnMode { get; init; }

    /// <summary>工作者类型 — 对齐 TS 端 worker_type</summary>
    [JsonPropertyName("worker_type")]
    public string? WorkerType { get; init; }

    /// <summary>
    /// 重用已有环境 ID — 对齐 TS 端 reuseEnvironmentId
    /// 重连时传递，让服务器尝试复活同一环境
    /// </summary>
    [JsonPropertyName("reuse_environment_id")]
    public EnvironmentId? ReuseEnvironmentId { get; init; }
}
