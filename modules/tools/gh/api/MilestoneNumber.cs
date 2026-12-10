namespace McpToolDispatch;

/// <summary>Milestone 编号</summary>
public readonly record struct MilestoneNumber {
    public int Value { get; }
    public MilestoneNumber(int value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "MilestoneNumber must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
