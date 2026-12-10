namespace McpToolDispatch;

public readonly record struct ReleaseId {
    public long Value { get; }
    public ReleaseId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "ReleaseId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
