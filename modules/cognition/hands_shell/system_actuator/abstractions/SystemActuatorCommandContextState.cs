namespace Services.SystemActuator;

/// <summary>进程完成源 — 前台结果与真实退出两个 TCS 的单一持有者。</summary>
internal sealed class ProcessCompletion {
    /// <summary>前台等待结果（后台化时提前完成）。</summary>
    public TaskCompletionSource<SystemActuatorExecutionResult> Result { get; } = new();

    /// <summary>真实退出结果（进程真正退出或被杀死时完成）。</summary>
    public TaskCompletionSource<SystemActuatorExecutionResult> Exit { get; } = new();
}

/// <summary>进程定时器组 — 超时 / Assistant 自动后台化 / 输出尺寸看门狗。</summary>
internal sealed class ProcessTimers {
    /// <summary>超时定时器。</summary>
    public Timer? Timeout { get; set; }

    /// <summary>Assistant 阻塞预算定时器。</summary>
    public Timer? Assistant { get; set; }

    /// <summary>输出尺寸看门狗。</summary>
    public Timer? SizeWatchdog { get; set; }

    /// <summary>释放超时与 Assistant 定时器（转后台时调用，看门狗继续运行）。</summary>
    public void DisposeTimeoutAndAssistant() {
        Timeout?.Dispose();
        Timeout = null;
        Assistant?.Dispose();
        Assistant = null;
    }

    /// <summary>释放全部定时器。</summary>
    public void DisposeAll() {
        Timeout?.Dispose();
        Assistant?.Dispose();
        SizeWatchdog?.Dispose();
        Timeout = null;
        Assistant = null;
        SizeWatchdog = null;
    }
}
/// <summary>进程执行配置 — 命令、工作目录、超时、日志、文件系统与工具映射。</summary>
internal sealed class SystemActuatorConfig {
    /// <summary>命令字符串。</summary>
    public required CommandLine Command { get; init; }
    /// <summary>工作目录。</summary>
    public required DirectoryPath WorkingDirectory { get; init; }
    /// <summary>超时时长（null/零/非正数表示不超时）。</summary>
    public required Duration? Timeout { get; init; }
    /// <summary>日志记录器。</summary>
    public required ILogger? Logger { get; init; }
    /// <summary>文件系统抽象。</summary>
    public required IFileSystem Fs { get; init; }
    /// <summary>是否脱离终端运行。</summary>
    public required bool Detached { get; init; }
    /// <summary>会话工具生命周期映射。</summary>
    public required SessionToolMap? ToolMap { get; init; }
    /// <summary>实例键。</summary>
    public required string? InstanceKey { get; init; }
    /// <summary>活跃时钟。</summary>
    public required IActiveRuntimeClock? Clock { get; init; }
    /// <summary>超时起点的活跃毫秒。</summary>
    public required long TimeoutStartActiveMs { get; init; }
}

/// <summary>进程运行态 — 状态、后台任务标识、前台标记与释放标记（字段以支持 Interlocked）。</summary>
internal sealed class SystemActuatorRunState {
    /// <summary>是否已释放（Interlocked 使用）。</summary>
    public int IsDisposed;
    /// <summary>命令当前状态。</summary>
    public SystemActuatorCommandStatus Status = SystemActuatorCommandStatus.Running;
    /// <summary>后台任务标识。</summary>
    public TaskId? BackgroundTaskId;
    /// <summary>是否前台运行。</summary>
    public bool IsForeground = true;
}
