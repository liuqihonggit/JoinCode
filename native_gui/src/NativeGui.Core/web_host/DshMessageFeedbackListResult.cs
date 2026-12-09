namespace JoinCode.Gui.WebHost;

/// <summary>消息反馈列表结果（DSH 契约：{ok:true,value}|{ok:false,error}）</summary>
internal sealed class DshMessageFeedbackListResult {
    /// <summary>是否成功</summary>
    public bool Ok { get; set; } = true;
    /// <summary>成功值</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshMessageFeedbackListValue? Value { get; set; }
    /// <summary>失败体（成功时省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Error { get; set; }
}
