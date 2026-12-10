namespace McpToolDispatch;

/// <summary>Project 编号</summary>
public readonly record struct ProjectNumber {
    public int Value { get; }
    public ProjectNumber(int value) {
        if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "ProjectNumber must be positive");
        Value = value;
    }
    public override string ToString() => Value.ToString();
}
