namespace Core.Scheduling;

/// <summary>
/// 工具移植调度器 - 专门用于管理12个工具移植任务的并行执行
/// </summary>
public sealed partial class ToolPortingScheduler {
    private readonly ParallelTaskScheduler _scheduler;
    private readonly ILogger<ToolPortingScheduler>? _logger;
    private readonly IDisposable _taskStatusSubscription;

    /// <summary>
    /// 初始化工具移植调度器实例
    /// </summary>
    /// <param name="logger">日志记录器</param>
    public ToolPortingScheduler(ILogger<ToolPortingScheduler>? logger = null) {
        _logger = logger;
        _scheduler = new ParallelTaskScheduler();
        _taskStatusSubscription = _scheduler.SubscribeTaskStatusChanged(OnTaskStatusChanged);
    }

    /// <summary>
    /// 初始化所有12个工具移植任务
    /// </summary>
    public void InitializeTasks() {
        var (task01Id, task04Id) = RegisterFirstWaveTasks();
        RegisterSecondWaveTasks(task01Id, task04Id);
    }

    private (string Task01Id, string Task04Id) RegisterFirstWaveTasks() {
        var task01 = _scheduler.RegisterTask("Task-01-Agent-Core", L.T(StringKey.Task01Desc), requiredAgents: 2, priority: TodoPriority.Critical, dependencies: null);
        _scheduler.RegisterTask("Task-03-MCP-Interop", L.T(StringKey.Task03Desc), requiredAgents: 2, priority: TodoPriority.High, dependencies: null);
        var task04 = _scheduler.RegisterTask("Task-04-Task-Lifecycle", L.T(StringKey.Task04Desc), requiredAgents: 1, priority: TodoPriority.High, dependencies: null);
        _scheduler.RegisterTask("Task-05-Web-Features", L.T(StringKey.Task05Desc), requiredAgents: 1, priority: TodoPriority.Medium, dependencies: null);
        _scheduler.RegisterTask("Task-07-Bash-Security", L.T(StringKey.Task07Desc), requiredAgents: 1, priority: TodoPriority.Medium, dependencies: null);
        _scheduler.RegisterTask("Task-08-PowerShell-Security", L.T(StringKey.Task08Desc), requiredAgents: 1, priority: TodoPriority.Medium, dependencies: null);
        _scheduler.RegisterTask("Task-09-LSP-Support", L.T(StringKey.Task09Desc), requiredAgents: 2, priority: TodoPriority.High, dependencies: null);
        _scheduler.RegisterTask("Task-10-Config-Cron", L.T(StringKey.Task10Desc), requiredAgents: 1, priority: TodoPriority.Medium, dependencies: null);
        _scheduler.RegisterTask("Task-11-File-Operations", L.T(StringKey.Task11Desc), requiredAgents: 1, priority: TodoPriority.Low, dependencies: null);
        return (task01.Id, task04.Id);
    }

    private void RegisterSecondWaveTasks(string task01Id, string task04Id) {
        _scheduler.RegisterTask("Task-02-User-Interaction", L.T(StringKey.Task02Desc), requiredAgents: 2, priority: TodoPriority.High, dependencies: new List<TaskId> { TaskId.From(task01Id) });
        _scheduler.RegisterTask("Task-06-Todo-Search", L.T(StringKey.Task06Desc), requiredAgents: 1, priority: TodoPriority.Medium, dependencies: new List<TaskId> { TaskId.From(task04Id) });
        _scheduler.RegisterTask("Task-12-Skill-Messaging", L.T(StringKey.Task12Desc), requiredAgents: 2, priority: TodoPriority.High, dependencies: new List<TaskId> { TaskId.From(task01Id) });
    }

    /// <summary>
    /// 获取第一波可并行执行的任务
    /// </summary>
    public IEnumerable<ScheduledTask> GetFirstWaveTasks() {
        return _scheduler.GetFirstWaveTasks();
    }

    /// <summary>
    /// 获取当前可执行的任务（依赖已满足）
    /// </summary>
    public IEnumerable<ScheduledTask> GetExecutableTasks() {
        return _scheduler.GetExecutableTasks();
    }

    /// <summary>
    /// 启动任务
    /// </summary>
    public bool StartTask(TaskId taskId) {
        return _scheduler.UpdateTaskStatus(taskId, ScheduledTaskStatus.InProgress, L.T(StringKey.TaskStarted));
    }

    /// <summary>
    /// 完成任务
    /// </summary>
    public bool CompleteTask(TaskId taskId, string? message = null) {
        var result = _scheduler.UpdateTaskStatus(taskId, ScheduledTaskStatus.Completed, message ?? L.T(StringKey.TaskCompletedMsg));

        // 检查是否有依赖此任务的其他任务现在可以启动
        if (result) {
            var dependentTasks = _scheduler.GetDependentTasks(taskId);
            foreach (var dependentTask in dependentTasks) {
                if (_scheduler.AreDependenciesMet(TaskId.From(dependentTask.Id)) && dependentTask.Status == ScheduledTaskStatus.Pending) {
                    OnDependencyMet?.Invoke(this, new DependencyMetEventArgs(dependentTask, taskId.Value));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// 标记任务失败
    /// </summary>
    public bool FailTask(TaskId taskId, string errorMessage) {
        return _scheduler.UpdateTaskStatus(taskId, ScheduledTaskStatus.Failed, errorMessage);
    }

    /// <summary>
    /// 获取调度报告
    /// </summary>
    public SchedulerReport GetReport() {
        return _scheduler.GetReport();
    }

    /// <summary>
    /// 等待所有任务完成
    /// </summary>
    public Task WaitForAllAsync(CancellationToken cancellationToken = default) {
        return _scheduler.WaitForAllAsync(cancellationToken);
    }

    /// <summary>
    /// 依赖满足事件 - 当某个任务的依赖全部满足时触发
    /// </summary>
    public event EventHandler<DependencyMetEventArgs>? OnDependencyMet;

    /// <summary>订阅依赖满足事件 — 返回取消凭证（ADR 0219）。</summary>
    public IDisposable SubscribeOnDependencyMet(EventHandler<DependencyMetEventArgs> handler) {
        ArgumentNullException.ThrowIfNull(handler);
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件契约适配层：调度器对外事件暂保留，内部统一以 token 订阅
        OnDependencyMet += handler;
        return new Unsubscriber(() => OnDependencyMet -= handler);
#pragma warning restore JCC9313
    }

    /// <summary>
    /// 任务状态变更事件
    /// </summary>
    public event EventHandler<TaskStatusChangedEventArgs>? TaskStatusChanged {
// style-allow: pragma — 事件/资源装配层生命周期由宿主统一释放（既有 JCC9305/JCC9313 契约）
#pragma warning disable JCC9313 // 事件转发适配层：ToolPortingScheduler 仅是 ParallelTaskScheduler 的门面
        add => _scheduler.TaskStatusChanged += value;
        remove => _scheduler.TaskStatusChanged -= value;
#pragma warning restore JCC9313
    }

    /// <summary>订阅任务状态变更 — 返回取消凭证（ADR 0219）。</summary>
    public IDisposable SubscribeTaskStatusChanged(EventHandler<TaskStatusChangedEventArgs> handler)
        => _scheduler.SubscribeTaskStatusChanged(handler);

    private void OnTaskStatusChanged(object? sender, TaskStatusChangedEventArgs e) {
        _logger?.LogInformation("TaskStatusChanged: {TaskId} -> {Status}", e.Task.Id, e.Task.Status);
    }

    /// <summary>
    /// 获取所有任务
    /// </summary>
    public List<ScheduledTask> GetAllTasks() {
        return _scheduler.GetAllTasks().ToList();
    }

    /// <summary>
    /// 获取任务详情
    /// </summary>
    public ScheduledTask? GetTask(TaskId taskId) {
        return _scheduler.GetAllTasks().FirstOrDefault(t => t.Id == taskId.Value);
    }

    /// <summary>
    /// 获取任务ID映射表
    /// </summary>
    public Dictionary<string, string> GetTaskNameToIdMap() {
        return _scheduler.GetAllTasks()
            .ToDictionary(t => t.Name, t => t.Id);
    }
}

/// <summary>
/// 依赖满足事件参数 — 包含可启动的任务与刚完成的依赖任务 ID
/// </summary>
public sealed partial class DependencyMetEventArgs : EventArgs {
    /// <summary>
    /// 现在可启动的任务
    /// </summary>
    public ScheduledTask Task { get; }

    /// <summary>
    /// 刚完成的依赖任务 ID — 此任务完成解除了对 Task 的阻塞
    /// </summary>
    public string CompletedDependencyId { get; }

    /// <summary>
    /// 初始化依赖满足事件参数
    /// </summary>
    /// <param name="task">现在可启动的任务</param>
    /// <param name="completedDependencyId">刚完成的依赖任务 ID</param>
    public DependencyMetEventArgs(ScheduledTask task, string completedDependencyId) {
        Task = task;
        CompletedDependencyId = completedDependencyId;
    }
}

/// <summary>
/// 任务执行上下文 - 用于智能体执行任务
/// </summary>
public sealed partial class TaskExecutionContext {
    /// <summary>任务 ID</summary>
    public TaskId TaskId { get; }

    /// <summary>任务名称</summary>
    public string TaskName { get; }

    /// <summary>当前智能体索引(从 0 开始)</summary>
    public int AgentIndex { get; }

    /// <summary>参与该任务的智能体总数</summary>
    public int TotalAgents { get; }

    /// <summary>取消令牌</summary>
    public CancellationToken CancellationToken { get; }

    /// <summary>
    /// 初始化任务执行上下文实例
    /// </summary>
    /// <param name="taskId">任务 ID</param>
    /// <param name="taskName">任务名称</param>
    /// <param name="agentIndex">当前智能体索引</param>
    /// <param name="totalAgents">智能体总数</param>
    /// <param name="cancellationToken">取消令牌</param>
    public TaskExecutionContext(
        TaskId taskId,
        string taskName,
        int agentIndex,
        int totalAgents,
        CancellationToken cancellationToken) {
        TaskId = taskId;
        TaskName = taskName;
        AgentIndex = agentIndex;
        TotalAgents = totalAgents;
        CancellationToken = cancellationToken;
    }
}
