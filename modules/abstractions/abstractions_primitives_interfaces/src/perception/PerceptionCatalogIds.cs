namespace JoinCode.Abstractions.Interfaces;

/// <summary>感知提供者目录 key（DSG078）— 与 resources/config/perception/providers.yaml 唯一对应，禁止散写字面量。</summary>
public static class PerceptionProviderIds {
    /// <summary>系统环境预检与 Git 工作区冲突源。</summary>
    public const string Environment = "environment";

    /// <summary>后台任务统一感知源（万物皆后台：shell/进程/工具任务/编译/子代理）。</summary>
    public const string Background = "background";

    /// <summary>独立进程实时感知源（jccperception watch 句柄/达标事件）。</summary>
    public const string Daemon = "daemon";

    /// <summary>显式流程感知源（意图/OS/项目/Git/会话环境）。</summary>
    public const string Situation = "situation";

    /// <summary>长任务漂移自检泵。</summary>
    public const string LongTaskPump = "long-task-pump";

    /// <summary>工具任务看门狗投影源。</summary>
    public const string ToolTaskWatchdog = "tool-task-watchdog";

    /// <summary>DI 中注册的独立 IPerceptionSource 集合。</summary>
    public const string DiSources = "di-sources";
}

/// <summary>感知规则目录 key（DSG078）— 与 resources/config/perception/rules.yaml 唯一对应。</summary>
public static class PerceptionRuleIds {
    /// <summary>Git 工作区与其他分支重叠冲突。</summary>
    public const string GitWorktreeOverlap = "git_worktree_overlap";

    /// <summary>第 0 轮环境工具/指令文件预检。</summary>
    public const string EnvironmentRoundZero = "environment_round_zero";

    /// <summary>人类意图感知条件评估。</summary>
    public const string SituationIntent = "situation.intent";

    /// <summary>操作系统/工具链感知条件评估。</summary>
    public const string SituationOs = "situation.os";

    /// <summary>项目类型/语言/工具链感知条件评估。</summary>
    public const string SituationProject = "situation.project";

    /// <summary>Git 版本/仓库/分支感知条件评估。</summary>
    public const string SituationGit = "situation.git";

    /// <summary>后台有运行中任务（可主动查看/等候/继续）。</summary>
    public const string BackgroundTasksActive = "background.tasks_active";

    /// <summary>后台任务失联（进程已退出但登记仍在）。</summary>
    public const string BackgroundTaskLost = "background.task_lost";

    /// <summary>同会话跨电脑/目录切换检测。</summary>
    public const string SituationEnvironmentSwitched = "situation.environment_switched";

    /// <summary>独立进程 watch 任务条件评估（未达标/已达标）。</summary>
    public const string DaemonWatchesActive = "daemon.watches_active";
}

/// <summary>感知实验目录 key（DSG078）— 与 resources/config/perception/experiments.yaml 唯一对应。</summary>
public static class PerceptionExperimentIds {
    /// <summary>冲突卡选项顺序对照实验。</summary>
    public const string ConflictOptionOrder = "conflict_option_order";
}

/// <summary>感知实验分组 key（DSG078）— 与 experiments.yaml variant id 唯一对应。</summary>
public static class PerceptionExperimentVariants {
    /// <summary>对照组。</summary>
    public const string Control = "A";

    /// <summary>实验组。</summary>
    public const string Treatment = "B";
}

/// <summary>感知选项目录 key（DSG078）— 与 resources/config/perception/options.yaml 唯一对应。</summary>
public static class PerceptionOptionIds {
    /// <summary>查看差异。</summary>
    public const string InspectDiff = "inspect_diff";

    /// <summary>定位冲突。</summary>
    public const string InspectConflict = "inspect_conflict";

    /// <summary>暂存本地修改。</summary>
    public const string StashLocal = "stash_local";

    /// <summary>带守卫继续。</summary>
    public const string ContinueGuarded = "continue_guarded";

    /// <summary>主动查看后台任务状态与输出。</summary>
    public const string BackgroundInspect = "background_inspect";

    /// <summary>等候后台任务完成。</summary>
    public const string BackgroundWait = "background_wait";

    /// <summary>不等待后台任务，继续当前工作。</summary>
    public const string BackgroundContinue = "background_continue";

    /// <summary>重新发起失联的后台任务。</summary>
    public const string BackgroundRestart = "background_restart";
}