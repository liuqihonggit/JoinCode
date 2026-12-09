namespace JoinCode.Gui.WebHost;

/// <summary>命令执行结果体（success 带输出文本，error 带提示文本）</summary>
internal sealed class DshCommandOutcome {
    /// <summary>success / error</summary>
    public string Kind { get; set; } = "success";
    /// <summary>输出或错误文本（可选）</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
}
