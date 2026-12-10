namespace McpToolDispatch;

public readonly record struct LabelId {
    public long Value { get; }
    public LabelId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "LabelId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
