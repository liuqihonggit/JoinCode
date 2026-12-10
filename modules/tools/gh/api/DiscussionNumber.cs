namespace McpToolDispatch;

/// <summary>Discussion 编号</summary>
public readonly record struct DiscussionNumber {
    public int Value { get; }
    public DiscussionNumber(int value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "DiscussionNumber must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
