namespace McpToolDispatch;

public readonly record struct RunJobId {
    public long Value { get; }
    public RunJobId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "RunJobId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
