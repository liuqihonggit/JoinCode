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