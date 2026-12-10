namespace McpToolDispatch;

public readonly record struct AutolinkId {
    public long Value { get; }
    public AutolinkId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "AutolinkId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
