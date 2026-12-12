namespace JoinCode.Abstractions.Utils;

/// <summary>
/// Team 工具名称枚举
/// </summary>
public enum TeamToolName {
    [EnumValue("team_create")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamCreate,

    [EnumValue("team_delete")]
    [SecurityClass("sensitive", AutoAllowed = false, PlanDenied = true, AskAllowed = true)]
    TeamDelete,

    [EnumValue("team_get")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    TeamGet,

    [EnumValue("team_list")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    TeamList,

    [EnumValue("team_add_member")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamAddMember,

    [EnumValue("team_remove_member")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamRemoveMember,

    [EnumValue("team_send_message")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamSendMessage,

    [EnumValue("team_send_direct_message")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamSendDirectMessage,

    [EnumValue("team_broadcast")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamBroadcast,

    [EnumValue("team_get_messages")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    TeamGetMessages,

    [EnumValue("team_set_speaking_mode")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamSetSpeakingMode,

    [EnumValue("team_get_speaking_mode")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    TeamGetSpeakingMode,

    [EnumValue("team_advance_round")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamAdvanceRound,

    [EnumValue("team_speech_choice")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamSpeechChoice,

    [EnumValue("team_get_budget")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    TeamGetBudget,

    [EnumValue("team_budget_check")]
    [SecurityClass("readonly", AutoAllowed = true, PlanAllowed = true, AskAllowed = true)]
    TeamBudgetCheck,

    [EnumValue("team_mark_offline")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamMarkOffline,

    /// <summary>
    /// 解除成员冻结让它重新入座（清离线记录 + 清连续错误 + 重新激活）。
    /// <para>可选同时充值成员额度；不自动重试，须显式调用（避免无限重试烧钱）。</para>
    /// </summary>
    [EnumValue("team_rejoin_member")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    TeamRejoinMember,

    /// <summary>
    /// 充值：给会议总池或某成员额度加钱；不改变在线状态。
    /// </summary>
    [EnumValue("team_top_up")]
    [SecurityClass("safe-write", AutoAllowed = false, PlanAllowed = false, AskAllowed = true)]
    TeamTopUp,

    /// <summary>
    /// 改成员模型画像（换模型 / 修端点 / 改密钥变量名 / 直接设额度），不重建团队。
    /// </summary>
    [EnumValue("team_set_member_model")]
    [SecurityClass("safe-write", AutoAllowed = false, PlanAllowed = false, AskAllowed = true)]
    TeamSetMemberModel,

    [EnumValue("meeting_apply")]
    [SecurityClass("safe-write", AutoAllowed = true, PlanAllowed = false, AskAllowed = true)]
    MeetingApply,

    /// <summary>
    /// 执行一次会议回合：点名 + 用该成员自己的模型真实发请求 + 按 token 结算。
    /// <para>会真实花钱（外部模型调用），故 AutoAllowed=false，须用户确认。</para>
    /// </summary>
    [EnumValue("team_run_turn")]
    [SecurityClass("safe-write", AutoAllowed = false, PlanAllowed = false, AskAllowed = true)]
    TeamRunTurn,
}