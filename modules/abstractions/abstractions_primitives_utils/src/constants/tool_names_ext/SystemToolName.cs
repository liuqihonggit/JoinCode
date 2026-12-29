namespace JoinCode.Abstractions.Utils;

/// <summary>
/// Brief/System/其他小工具名称枚举
/// </summary>
public enum SystemToolName {
    [EnumValue("brief_mode")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    BriefMode,

    [EnumValue("brief_status")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    BriefStatus,

    [EnumValue("brief")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    Brief,

    [EnumValue("send_user_message")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    SendUserMessage,

    [EnumValue("sleep")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    Sleep,

    [EnumValue("sleep_until")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    SleepUntil,

    [EnumValue("task_output")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    TaskOutput,

    [EnumValue("tool_search")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    ToolSearch,

    [EnumValue("verify_plan_execution")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    VerifyPlanExecution,

    [EnumValue("ctx_inspect")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    CtxInspect,

    [EnumValue("terminal_capture")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    TerminalCapture,

    [EnumValue("snip")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    Snip,

    [EnumValue("structured_output")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    SyntheticOutput,

    [EnumValue("remote_trigger")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    RemoteTrigger,

    [EnumValue("monitor")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    Monitor,

    [EnumValue("send_user_file")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    SendUserFile,

    [EnumValue("push_notification")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    PushNotification,

    [EnumValue("voice_start_recording")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    VoiceStartRecording,

    [EnumValue("voice_stop_recording")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    VoiceStopRecording,

    [EnumValue("voice_transcribe")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    VoiceTranscribe,

    [EnumValue("voice_status")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    VoiceStatus,

    [EnumValue("vcr_record")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    VcrRecord,

    [EnumValue("vcr_playback")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    VcrPlayback,

    [EnumValue("vcr_status")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    VcrStatus,

    [EnumValue("subscribe_pr")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    SubscribePR,

    [EnumValue("list_peers")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    ListPeers,

    [EnumValue("repl")]
    [SecurityClass("sensitive", AutoAllowed = false, PlanDenied = true, AskAllowed = true)]
    Repl,

    [EnumValue("goal_get")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    GoalGet,

    [EnumValue("goal_update")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    GoalUpdate,

    [EnumValue("swarm_spawn")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    SwarmSpawn,

    [EnumValue("swarm_batch")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    SwarmBatch,

    [EnumValue("swarm_list")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    SwarmList,

    [EnumValue("swarm_status")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    SwarmStatus,

    [EnumValue("swarm_wait")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    SwarmWait,

    [EnumValue("swarm_control")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    SwarmControl,

    [EnumValue("swarm_delete")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    SwarmDelete,

    [EnumValue("resume_timed_out_task")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    ResumeTimedOutTask,

    [EnumValue("build_output")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    BuildOutput,

    /// <summary>
    /// 模型查找工具 — 按功能→型号渐进式展开模型表，模态不匹配报错时动态暴露。
    /// 语法对齐 ToolSearch：list_groups / map[功能Key] / map[功能Key][vendor] / 关键词
    /// </summary>
    [EnumValue("model_search")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    ModelSearch,

    [EnumValue("recall_list")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    RecallList,

    [EnumValue("recall_read")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    RecallRead,

    [EnumValue("recall_search")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    RecallSearch,

    /// <summary>
    /// 上下文交接档案检索（DSG082）— 仅在 ContextHandoff 正式模式且 ContextHandoffHistorySearch=1 时注册；
    /// 按关键词或 fold_id 读取被硬切窗口移出的旧消息，默认 4K token 上限。
    /// </summary>
    [EnumValue("recall_history")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    RecallHistory,

    /// <summary>
    /// AI 主动斜杠命令通用入口（DSG084）— 仅在 AiSlashInvoke 开启时注册；
    /// 白名单命令入队到回合末由活会话 SlashCommandRunner 执行；首个白名单命令为 compact。
    /// </summary>
    [EnumValue("slash_call")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    AiSlashCall,

    /// <summary>
    /// 上下文地图按需检索（DSG084）— 默认不可见；压缩窗口注入 map 指针后才进入模型工具面，
    /// 按 map_id 下钻摘要/子节点并可按 id 读原文片段（默认 4K token 上限）。
    /// </summary>
    [EnumValue("recall_map")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    RecallMap,

    /// <summary>
    /// 轮次闸门 — 收尾前必须调用并选择下一步（0 阻塞 / 1 直接继续 / 2 TODO 继续 / 3 自验 / 4 用户验收 /
    /// 5 完成 / 6 等候后台 / 7 重新规划 / 8 回退修正 / 9 降级交付 / 10 求助升级）。
    /// 只注入工作流提示词，不写文件、不等待用户，无人值守可用。
    /// </summary>
    [EnumValue("round_gate")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    RoundGate,
}