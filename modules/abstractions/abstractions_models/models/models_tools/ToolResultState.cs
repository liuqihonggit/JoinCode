namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 工具调用结果的状态（ADR 0173 P5b）。
/// <para><see cref="Completed"/> 是既有语义：调用已经结束，<see cref="ToolResult.Content"/> 就是最终结果。
/// <see cref="Pending"/> 表示调用已被托管到后台：结果尚未产生，句柄见 <see cref="ToolResult.BackgroundTaskId"/>。
/// 二者的区别是结构化的，不靠文本约定 —— GUI/宿主需要可靠判定"这次调用是不是还在跑"。</para>
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ToolResultState>))]
public enum ToolResultState {
    /// <summary>调用已结束，内容即最终结果（默认）。</summary>
    Completed,

    /// <summary>调用已转后台执行，结果稍后经事件回灌。</summary>
    Pending
}
