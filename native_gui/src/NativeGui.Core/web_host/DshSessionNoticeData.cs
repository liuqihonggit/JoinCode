namespace JoinCode.Gui.WebHost;

/// <summary>
/// session/notice 载荷 — 宿主主动告知用户的运行时旁白（ADR 0177 需求⑤）
/// <para>
/// 不是对话消息：不进模型上下文、不占轮次，只用于把"AI 已感知系统事件"这件事说给用户听。
/// 目前唯一来源是睡眠/挂起恢复（<c>source=runtime-clock</c>）。
/// </para>
/// </summary>
internal sealed class DshSessionNoticeData {
    /// <summary>级别（info / warning）— 前端据此决定用常规还是警示样式</summary>
    public string Level { get; set; } = "info";
    /// <summary>来源标识（runtime-clock / tool-runtime）</summary>
    public string Source { get; set; } = "";
    /// <summary>给用户看的完整文本</summary>
    public string Text { get; set; } = "";
    /// <summary>被剔除的睡眠缺口秒数（0 表示与时间无关的旁白）</summary>
    public int GapSeconds { get; set; }
}
