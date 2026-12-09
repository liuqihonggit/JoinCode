namespace JoinCode.Gui.WebHost;

/// <summary>waterfall 监听器处理结果（kind=next 表示无人处理；result 携带决策值；rejected 表示监听器抛错）</summary>
internal sealed class DshEventOutcome {
    /// <summary>next / result / rejected</summary>
    public string Kind { get; set; } = "";
    /// <summary>决策值（approval 域为 allowed-once / rejected）</summary>
    public JsonElement? Value { get; set; }
    /// <summary>rejected 时的错误信息</summary>
    public DshEventErrorBody? Error { get; set; }
}
