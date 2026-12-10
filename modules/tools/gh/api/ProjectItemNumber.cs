namespace McpToolDispatch;

/// <summary>Project item 编号</summary>
public readonly record struct ProjectItemNumber {
    public int Value { get; }
    public ProjectItemNumber(int value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "ProjectItemNumber must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
