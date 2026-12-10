namespace McpToolDispatch;

public readonly record struct WorkflowId {
    public long Value { get; }
    public WorkflowId(long value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "WorkflowId must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
