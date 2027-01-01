namespace Core.Context;

/// <summary>
/// 聊天管理操作类型
/// </summary>
public enum ChatAdminOperation {
    /// <summary>初始化会话</summary>
    [EnumValue("initialize")] Initialize,
    /// <summary>清空聊天历史</summary>
    [EnumValue("clear_history")] ClearHistory,
    /// <summary>压缩对话历史</summary>
    [EnumValue("compact_history")] CompactHistory,
    /// <summary>上下文交接切窗（DSG082）</summary>
    [EnumValue("handoff_history")] HandoffHistory,
    /// <summary>上下文地图切窗（DSG084）</summary>
    [EnumValue("map_fold_history")] MapFoldHistory,
    /// <summary>概括到此（边界之前的对话压成摘要，边界之后的消息原样保留）</summary>
    [EnumValue("summarize_history_up_to")] SummarizeHistoryUpTo,
    /// <summary>撤回最后一轮对话</summary>
    [EnumValue("rewind_last_turn")] RewindLastTurn,
    /// <summary>撤回到指定消息索引</summary>
    [EnumValue("rewind_to_message_index")] RewindToMessageIndex,
    /// <summary>撤回到会话初始状态</summary>
    [EnumValue("rewind_to_start")] RewindToStart,
    /// <summary>添加系统提醒</summary>
    [EnumValue("add_system_reminder")] AddSystemReminder,
    /// <summary>移除系统提醒</summary>
    [EnumValue("remove_system_reminder")] RemoveSystemReminder,
    /// <summary>加载历史消息</summary>
    [EnumValue("load_session_messages")] LoadSessionMessages,
    /// <summary>设置系统提示词</summary>
    [EnumValue("set_system_prompt")] SetSystemPrompt,
    /// <summary>获取消息列表</summary>
    [EnumValue("get_message_list")] GetMessageList,
}