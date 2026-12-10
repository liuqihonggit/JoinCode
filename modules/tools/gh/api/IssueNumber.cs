namespace McpToolDispatch;

/// <summary>Issue 编号(GitHub 人类可读编号,非 node_id)</summary>
public readonly record struct IssueNumber {
    public int Value { get; }
    public IssueNumber(int value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "IssueNumber must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
