namespace JoinCode.Gui.WebHost;

/// <summary>队列操作</summary>
internal sealed class DshUpdateQueueAction {
    /// <summary>操作类型</summary>
    public string Kind { get; set; } = "";
    /// <summary>edit 的新内容（text part 数组；其他 kind 恒空）</summary>
    public List<DshPromptContent> Content { get; set; } = [];
}
