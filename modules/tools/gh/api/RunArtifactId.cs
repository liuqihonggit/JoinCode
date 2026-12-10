namespace McpToolDispatch;

public readonly record struct RunArtifactId {
    public long Value { get; }
    public RunArtifactId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "RunArtifactId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
