namespace McpToolDispatch;

public readonly record struct PrId {
    public long Value { get; }
    public PrId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "PrId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
