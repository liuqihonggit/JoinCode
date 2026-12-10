namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// 子代理活动类型 — 对应 ChatStreamEvent 的子代理活动事件分类
/// </summary>
public enum AgentActivityType {
    /// <summary>代理启动</summary>
    [EnumValue("started")] Started = 0,
    /// <summary>内容输出</summary>
    [EnumValue("content")] Content = 1,
    /// <summary>思考</summary>
    [EnumValue("thinking")] Thinking = 2,
    /// <summary>工具调用开始</summary>
    [EnumValue("toolCallStart")] ToolCallStart = 3,
    /// <summary>工具调用结束</summary>
    [EnumValue("toolCallEnd")] ToolCallEnd = 4,
    /// <summary>工具进度</summary>
    [EnumValue("toolProgress")] ToolProgress = 5,
    /// <summary>代理完成</summary>
    [EnumValue("finished")] Finished = 6,
}
