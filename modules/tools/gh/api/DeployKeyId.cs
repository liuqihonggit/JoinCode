namespace McpToolDispatch;

public readonly record struct DeployKeyId {
    public long Value { get; }
    public DeployKeyId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "DeployKeyId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
