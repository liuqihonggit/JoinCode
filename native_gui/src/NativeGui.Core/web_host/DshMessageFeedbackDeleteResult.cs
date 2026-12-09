namespace JoinCode.Gui.WebHost;

/// <summary>messageFeedback/delete 结果</summary>
internal sealed class DshMessageFeedbackDeleteResult {
    /// <summary>是否成功</summary>
    public bool Ok { get; set; } = true;
    /// <summary>成功值</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DshMessageFeedbackDeleteValue? Value { get; set; }
    /// <summary>失败体（成功时省略）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Error { get; set; }
}
