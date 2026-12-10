namespace McpToolDispatch;

public readonly record struct RunId {
    public long Value { get; }
    public RunId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "RunId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
