namespace JoinCode.Gui.WebHost;

/// <summary>备注超长错误体</summary>
internal sealed class DshMessageFeedbackNoteTooLargeError {
    /// <summary>稳定错误码</summary>
    public string Code { get; set; } = "note-too-large";
    /// <summary>字节上限</summary>
    public int MaxBytes { get; set; }
    /// <summary>实际字节数</summary>
    public int ActualBytes { get; set; }
}
