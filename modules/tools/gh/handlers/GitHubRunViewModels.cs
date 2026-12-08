namespace McpToolDispatch;

/// <summary>仓库上下文 — API 客户端 + 仓库标识 + 取消令牌,所有 gh 命令通用,从 ExecuteGhAsync lambda 透传</summary>
internal sealed record GhRepoCtx {
    /// <summary>GitHub API 客户端</summary>
    public required IGitHubApiClient Client { get; init; }
    /// <summary>仓库所有者(owner)</summary>
    public required string Owner { get; init; }
    /// <summary>仓库名(repo)</summary>
    public required string Repo { get; init; }
    /// <summary>取消令牌</summary>
    public CancellationToken Ct { get; init; }
}

/// <summary>Run 目标标识 — Run ID + Job ID + 重试次数</summary>
internal sealed record GhRunTarget {
    /// <summary>Run ID(已解析为真实 ID)</summary>
    public required string RunId { get; init; }
    /// <summary>Job ID(可选,支持逗号分隔多个并行下载)</summary>
    public string? JobId { get; init; }
    /// <summary>重试次数(可选,查看指定 attempt 的详情)</summary>
    public int? Attempt { get; init; }
}

/// <summary>日志控制选项 — 拉日志/展开/过滤/分页/刷新/输出档位</summary>
internal sealed record GhLogOpts {
    /// <summary>是否拉取日志(默认 false,仅看详情)</summary>
    public bool? Log { get; init; }
    /// <summary>最大日志行数(默认 200)</summary>
    public int? MaxLines { get; init; }
    /// <summary>跳过前 N 行(分页续读,默认 0;等价 start_line=N+1)</summary>
    public int? SkipLines { get; init; }
    /// <summary>按步骤展开: jobs/steps/failed/step:Name</summary>
    public string? Expand { get; init; }
    /// <summary>日志过滤级别(error/warning/info/all/failed)</summary>
    public string? Filter { get; init; }
    /// <summary>强制刷新缓存(默认 false)</summary>
    public bool? Refresh { get; init; }
    /// <summary>输出档位(0=gh风格[默认] 1=精简JSON 2=完整JSON)</summary>
    public int? Verbosity { get; init; }
    /// <summary>错误行上下文行数(默认 5,--log_failed/--filter error 时控制错误行前后上下文行数)</summary>
    public int? Context { get; init; }
    /// <summary>跳转到第 N 行附近查看(输出该行前后各 context 行,默认 context=10)</summary>
    public int? Around { get; init; }
    /// <summary>显示全部 job/check(含全部 success,默认 false 时;success 最多显示 5 个)</summary>
    public bool? All { get; init; }
    /// <summary>每个失败 job 的最大日志行数(--expand failed 时控制每个 job 日志量)</summary>
    public int? MaxLinesPerJob { get; init; }
}
