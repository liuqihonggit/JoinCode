namespace JoinCode.Gui.WebHost;

/// <summary>credentials/describe 参数</summary>
internal sealed class DshCredentialsDescribeArgs {
    /// <summary>要查询的凭据引用名</summary>
    public List<string> Refs { get; set; } = [];
}
