namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 感知独立进程（jccperception）HTTP 路由与端点推导 — 契约唯一来源，服务端/查询端/CLI 共用。
/// </summary>
public static class PerceptionDaemonRoutes {
    /// <summary>健康检查。</summary>
    public const string Health = "/health";

    /// <summary>获取会话可见的 watch 句柄/事件/评估快照。</summary>
    public const string Snapshot = "/v1/snapshot";

    /// <summary>投递一条 watch 任务（POST）。</summary>
    public const string Watch = "/v1/watch";

    /// <summary>列出 watch 任务（GET）。</summary>
    public const string Watches = "/v1/watches";

    /// <summary>用于覆盖自动推导端点的环境变量（测试/手工启动）。</summary>
    public const string EndpointEnvironmentVariable = "JCC_PERCEPTION_DAEMON_URL";

    /// <summary>默认监听地址（HttpListener localhost 前缀，客户端用同主机名访问）。</summary>
    public const string LoopbackHost = "localhost";

    /// <summary>按端口构造基础 URL。</summary>
    /// <param name="port">监听端口。</param>
    /// <returns>形如 <c>http://localhost:43000</c> 的基地址。</returns>
    public static string BuildBaseUrl(int port) => $"http://{LoopbackHost}:{port}";

    /// <summary>
    /// 按基础端口与用户数据目录推导稳定端口 — 不同 appdata/测试环境使用不同端口，避免共享固定端口串台。
    /// </summary>
    /// <param name="basePort">参数目录中的基础端口。</param>
    /// <param name="jccDirectory">当前 appdata 的 JccDirectory。</param>
    /// <returns>43000 起的确定性端口。</returns>
    public static int ComputePort(int basePort, string jccDirectory) =>
        basePort + (int)(StableHash(jccDirectory) % 4000u);

    /// <summary>计算用户数据目录的稳定短哈希 — 健康响应携带，供客户端校验连接的是同一 appdata 的 daemon。</summary>
    /// <param name="jccDirectory">当前 appdata 的 JccDirectory。</param>
    /// <returns>8 位小写十六进制哈希。</returns>
    public static string ComputeAppDataHash(string jccDirectory) =>
        StableHash(jccDirectory).ToString("x8", System.Globalization.CultureInfo.InvariantCulture);

    private static uint StableHash(string value) {
        var normalized = (value ?? string.Empty).Trim()
            .Replace('\\', '/')
            .TrimEnd('/')
            .ToLowerInvariant();
        unchecked {
            var hash = 2166136261u;
            foreach (var ch in normalized) {
                hash ^= ch;
                hash *= 16777619u;
            }
            return hash;
        }
    }
}

/// <summary>感知 watch 支持的条件类型 — 只读探测，禁止任意 shell 命令。</summary>
public static class PerceptionDaemonWatchKinds {
    /// <summary>目标文件出现。</summary>
    public const string FileExists = "file_exists";

    /// <summary>目标文件大小/修改时间相对投递时刻发生变化。</summary>
    public const string FileChanged = "file_changed";

    /// <summary>目标文件包含指定文本（忽略大小写）。</summary>
    public const string FileContains = "file_contains";

    /// <summary>指定 PID 或进程名仍在运行。</summary>
    public const string ProcessAlive = "process_alive";

    /// <summary>Git 仓库 HEAD 提交相对投递时刻发生变化。</summary>
    public const string GitHead = "git_head";

    /// <summary>Git 仓库工作区变脏（有未提交改动）。</summary>
    public const string GitDirty = "git_dirty";

    /// <summary>心跳文件停滞超时（卡死看门狗）：目标心跳文件缺失或最近写入距今超过 Value 毫秒（Value 必填，ADR 0269 二期）。</summary>
    public const string HeartbeatStale = "heartbeat_stale";

    private static readonly FrozenSet<string> Known = new[] {
        FileExists, FileChanged, FileContains, ProcessAlive, GitHead, GitDirty, HeartbeatStale,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>判断类型是否合法。</summary>
    /// <param name="kind">类型名。</param>
    /// <returns>合法返回 true。</returns>
    public static bool IsKnown(string? kind) => !string.IsNullOrWhiteSpace(kind) && Known.Contains(kind);

    /// <summary>遍历全部合法类型（用于错误提示与测试）。</summary>
    public static IReadOnlyList<string> All => [FileExists, FileChanged, FileContains, ProcessAlive, GitHead, GitDirty, HeartbeatStale];

    /// <summary>requireValue 校验：file_contains 必须带匹配文本；heartbeat_stale 必须带停滞阈值毫秒。</summary>
    /// <param name="kind">类型名。</param>
    /// <returns>该类型是否需要 Value。</returns>
    public static bool RequiresValue(string? kind) =>
        string.Equals(kind, FileContains, StringComparison.Ordinal)
        || string.Equals(kind, HeartbeatStale, StringComparison.Ordinal);
}

/// <summary>心跳停滞评估结果 — 是否达标与原因码。</summary>
public readonly record struct PerceptionHeartbeatEvaluation(bool Met, string Reason);

/// <summary>
/// 心跳看门狗规则（ADR 0269 二期）— heartbeat_stale 评估与正常退出终态判定的唯一来源。
/// 写侧（客户端心跳）与读侧（daemon 看门狗）共用同一判定，避免两侧语义漂移。
/// </summary>
public static class PerceptionHeartbeatRules {
    /// <summary>心跳文件正常退出终态标记（客户端卸载时写入，JSON 无空格）。</summary>
    public const string ExitingMarker = "\"state\":\"exiting\"";

    /// <summary>判定心跳文件文本是否含正常退出终态标记。</summary>
    /// <param name="content">心跳文件文本。</param>
    /// <returns>含标记返回 true。</returns>
    public static bool HasCleanExitMarker(string content) =>
        content.Contains(ExitingMarker, StringComparison.Ordinal);

    /// <summary>判定心跳文件是否为正常退出终态（文件缺失或读取异常 = 非正常退出，仍需上报）。</summary>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="target">心跳文件路径。</param>
    /// <returns>正常退出返回 true，上报应跳过。</returns>
    public static bool IsCleanExit(IFileSystem fs, string target) {
        ArgumentNullException.ThrowIfNull(fs);
        try {
            if (!fs.FileExists(target)) return false;
            return HasCleanExitMarker(string.Join("\n", fs.ReadAllLines(target)));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            return false;
        }
    }

    /// <summary>
    /// 评估心跳停滞 — 文件缺失或最近写入距今超过阈值毫秒即达标。
    /// 注意与 file_changed 语义相反：file_changed 等待「变化发生」，heartbeat_stale 等待「变化停止」。
    /// </summary>
    /// <param name="fs">文件系统抽象。</param>
    /// <param name="target">心跳文件路径。</param>
    /// <param name="value">停滞阈值毫秒文本（watch 请求 Value 字段）。</param>
    /// <returns>评估结果与原因码。</returns>
    public static PerceptionHeartbeatEvaluation EvaluateStale(IFileSystem fs, string target, string value) {
        ArgumentNullException.ThrowIfNull(fs);
        if (!int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var thresholdMs) || thresholdMs <= 0)
            return new PerceptionHeartbeatEvaluation(false, "invalid-threshold");
        if (!fs.FileExists(target)) return new PerceptionHeartbeatEvaluation(true, "heartbeat-missing");
        try {
            var lastWrite = fs.GetLastWriteTimeUtc(target);
            var staleMs = (long)(DateTime.UtcNow - lastWrite).TotalMilliseconds;
            return staleMs > thresholdMs
                ? new PerceptionHeartbeatEvaluation(true, $"stale:{staleMs}ms-threshold:{thresholdMs}ms")
                : new PerceptionHeartbeatEvaluation(false, "fresh");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            return new PerceptionHeartbeatEvaluation(false, $"probe-error:{ex.GetType().Name}");
        }
    }
}

/// <summary>watch 生命周期状态（Armed → Triggered；TTL 到期/取消直接清理）。</summary>
public static class PerceptionDaemonWatchStatuses {
    /// <summary>持续观察中。</summary>
    public const string Armed = "armed";

    /// <summary>条件已达标。</summary>
    public const string Triggered = "triggered";
}

/// <summary>感知独立进程健康响应。</summary>
public sealed class PerceptionDaemonHealthResponse {
    /// <summary>ok/degraded。</summary>
    public string Status { get; set; } = "ok";

    /// <summary>daemon 进程 PID。</summary>
    public int Pid { get; set; }

    /// <summary>所属 appdata 的稳定哈希。</summary>
    public string AppDataHash { get; set; } = string.Empty;

    /// <summary>启动时刻。</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>评估循环 tick 次数。</summary>
    public long Ticks { get; set; }

    /// <summary>watch 总数（未过期/未取消）。</summary>
    public int Watches { get; set; }

    /// <summary>Armed 状态数量。</summary>
    public int Armed { get; set; }

    /// <summary>Triggered 状态数量。</summary>
    public int Triggered { get; set; }

    /// <summary>当前事件游标。</summary>
    public long Cursor { get; set; }

    /// <summary>契约版本。</summary>
    public string Version { get; set; } = "1";
}

/// <summary>感知独立进程快照响应 — 查询端映射为感知句柄/事件/评估。</summary>
public sealed class PerceptionDaemonSnapshotResponse {
    /// <summary>生成时刻。</summary>
    public DateTimeOffset ServedAt { get; set; }

    /// <summary>daemon 进程 PID。</summary>
    public int Pid { get; set; }

    /// <summary>ok/degraded。</summary>
    public string Status { get; set; } = "ok";

    /// <summary>所属 appdata 的稳定哈希。</summary>
    public string AppDataHash { get; set; } = string.Empty;

    /// <summary>本次快照的事件游标。</summary>
    public long Cursor { get; set; }

    /// <summary>会话可见的 watch 句柄。</summary>
    public List<PerceptionDaemonHandle> Handles { get; set; } = [];

    /// <summary>游标之后的达标事件。</summary>
    public List<PerceptionDaemonEvent> Events { get; set; } = [];

    /// <summary>条件评估结果。</summary>
    public List<PerceptionDaemonEvaluation> Evaluations { get; set; } = [];
}

/// <summary>watch 句柄投影。</summary>
public sealed class PerceptionDaemonHandle {
    /// <summary>稳定句柄 ID（watch:&lt;id&gt;）。</summary>
    public HandleId HandleId { get; set; } = HandleId.Empty;

    /// <summary>人读主题。</summary>
    public string Subject { get; set; } = string.Empty;

    /// <summary>感知源类别（PerceptionSourceKind 名称）。</summary>
    public string Kind { get; set; } = nameof(PerceptionSourceKind.Remote);

    /// <summary>已格式化时长文本。</summary>
    public string ElapsedText { get; set; } = string.Empty;

    /// <summary>活跃时长毫秒。</summary>
    public long ActiveElapsedMs { get; set; }

    /// <summary>开始时刻。</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>查看提示。</summary>
    public string InspectHint { get; set; } = "jcc perception watch list";

    /// <summary>同目标并行数。</summary>
    public int SameTargetCount { get; set; } = 1;
}

/// <summary>watch 达标事件投影。</summary>
public sealed class PerceptionDaemonEvent {
    /// <summary>稳定事件 ID。</summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>感知源类别。</summary>
    public string Kind { get; set; } = nameof(PerceptionSourceKind.Remote);

    /// <summary>优先级（MustDeliver/MustNotify/Advisory）。</summary>
    public string Severity { get; set; } = nameof(PerceptionEventSeverity.MustDeliver);

    /// <summary>注入文本。</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>可选稳定标记。</summary>
    public string? Marker { get; set; }

    /// <summary>达标时刻。</summary>
    public DateTimeOffset CapturedAt { get; set; }
}

/// <summary>watch 条件评估投影。</summary>
public sealed class PerceptionDaemonEvaluation {
    /// <summary>规则 ID（daemon.watches_active）。</summary>
    public string RuleId { get; set; } = PerceptionRuleIds.DaemonWatchesActive;

    /// <summary>规则版本。</summary>
    public string RuleVersion { get; set; } = "1";

    /// <summary>评估对象键（watchId 或 global）。</summary>
    public string SubjectKey { get; set; } = string.Empty;

    /// <summary>met / not-met。</summary>
    public string Status { get; set; } = "not-met";

    /// <summary>原因码。</summary>
    public string ReasonCode { get; set; } = "no-watches";

    /// <summary>是否具备推荐资格。</summary>
    public bool Eligible { get; set; }

    /// <summary>具备资格但未投递的抑制原因。</summary>
    public string SuppressedReason { get; set; } = string.Empty;
}

/// <summary>AI 投递 watch 请求体。</summary>
public sealed class PerceptionDaemonWatchRequest {
    /// <summary>所属会话；<c>*</c> 表示全局可见。</summary>
    public SessionId SessionId { get; set; } = SessionId.From("*");

    /// <summary>条件类型（PerceptionDaemonWatchKinds）。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>目标（文件路径 / PID / 进程名 / 仓库目录）。</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>file_contains 的匹配文本。</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>人读主题。</summary>
    public string Subject { get; set; } = string.Empty;

    /// <summary>评估间隔毫秒（0 使用 daemon 默认值）。</summary>
    public int IntervalMs { get; set; }

    /// <summary>存活时间毫秒（0 使用 daemon 默认值）。</summary>
    public int TtlMs { get; set; }
}

/// <summary>watch 任务视图。</summary>
public sealed class PerceptionDaemonWatchView {
    /// <summary>稳定 ID。</summary>
    public WatchId WatchId { get; set; } = WatchId.Empty;

    /// <summary>所属会话。</summary>
    public SessionId SessionId { get; set; } = SessionId.From("*");

    /// <summary>条件类型。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>目标。</summary>
    public string Target { get; set; } = string.Empty;

    /// <summary>匹配文本。</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>人读主题。</summary>
    public string Subject { get; set; } = string.Empty;

    /// <summary>当前状态。</summary>
    public string Status { get; set; } = PerceptionDaemonWatchStatuses.Armed;

    /// <summary>投递时刻。</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>最近更新时刻。</summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>过期时刻。</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>下次评估时刻。</summary>
    public DateTimeOffset NextCheckAt { get; set; }

    /// <summary>达标时刻。</summary>
    public DateTimeOffset? TriggeredAt { get; set; }

    /// <summary>达标事件游标。</summary>
    public long TriggeredSeq { get; set; }

    /// <summary>已评估次数。</summary>
    public long Checks { get; set; }

    /// <summary>投递时基线（文件戳/Git HEAD）。</summary>
    public string Baseline { get; set; } = string.Empty;

    /// <summary>评估间隔毫秒（已按最小/最大值夹取）。</summary>
    public int IntervalMs { get; set; }

    /// <summary>达标/最近错误原因。</summary>
    public string Reason { get; set; } = string.Empty;
}

/// <summary>通用错误响应。</summary>
public sealed class PerceptionDaemonErrorResponse {
    /// <summary>错误描述。</summary>
    public string Error { get; set; } = string.Empty;
}

/// <summary>投递 watch 响应。</summary>
public sealed class PerceptionDaemonWatchResponse {
    /// <summary>创建成功的任务视图。</summary>
    public PerceptionDaemonWatchView? Watch { get; set; }

    /// <summary>失败原因。</summary>
    public string? Error { get; set; }
}

/// <summary>watch 列表响应。</summary>
public sealed class PerceptionDaemonWatchListResponse {
    /// <summary>任务列表（按创建时刻升序）。</summary>
    public List<PerceptionDaemonWatchView> Watches { get; set; } = [];
}

/// <summary>删除 watch 响应。</summary>
public sealed class PerceptionDaemonWatchRemoveResponse {
    /// <summary>被删除的 watch ID。</summary>
    public WatchId WatchId { get; set; } = WatchId.Empty;

    /// <summary>是否已移除。</summary>
    public bool Removed { get; set; }

    /// <summary>失败原因。</summary>
    public string? Error { get; set; }
}

/// <summary>持久化状态文件（daemon 重启恢复未到期 watch）。</summary>
public sealed class PerceptionDaemonStateFile {
    /// <summary>状态版本。</summary>
    public int Version { get; set; } = 1;

    /// <summary>下一个 watch 序号。</summary>
    public int NextWatchNumber { get; set; } = 1;

    /// <summary>下一次事件游标。</summary>
    public long NextSequence { get; set; } = 1;

    /// <summary>任务列表。</summary>
    public List<PerceptionDaemonWatchView> Watches { get; set; } = [];
}

/// <summary>感知独立进程 JSON 上下文（NativeAOT 源生成）。</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PerceptionDaemonHealthResponse))]
[JsonSerializable(typeof(PerceptionDaemonSnapshotResponse))]
[JsonSerializable(typeof(PerceptionDaemonWatchRequest))]
[JsonSerializable(typeof(PerceptionDaemonWatchResponse))]
[JsonSerializable(typeof(PerceptionDaemonWatchListResponse))]
[JsonSerializable(typeof(PerceptionDaemonWatchRemoveResponse))]
[JsonSerializable(typeof(PerceptionDaemonStateFile))]
[JsonSerializable(typeof(PerceptionDaemonWatchView))]
[JsonSerializable(typeof(PerceptionDaemonErrorResponse))]
public sealed partial class PerceptionDaemonJsonContext : JsonSerializerContext;