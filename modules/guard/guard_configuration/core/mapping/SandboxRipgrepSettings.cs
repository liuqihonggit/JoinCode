namespace Core.Configuration;

/// <summary>沙箱 ripgrep 配置 — command 必填，args 可选。</summary>
public sealed class SandboxRipgrepSettings {
    /// <summary>ripgrep 可执行文件路径/命令</summary>
    [JsonPropertyName("command")]
    public string Command { get; init; } = "";

    /// <summary>附加参数</summary>
    [JsonPropertyName("args")]
    public List<string> Args { get; init; } = [];
}
