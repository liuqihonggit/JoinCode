namespace McpToolDispatch;

public readonly record struct IssueId {
    public long Value { get; }
    public IssueId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "IssueId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
