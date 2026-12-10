namespace JoinCode.Abstractions.Hooks;

/// <summary>
/// Bash 命令钩子
/// </summary>
public sealed record BashCommandHook : HookCommand {
    public override string Type => HookTypeEnumConstants.Command;

    /// <summary>
    /// 要执行的命令
    /// </summary>
    public required string Command { get; init; }

    /// <summary>
    /// Shell 解释器（bash/powershell，默认 bash）
    /// </summary>
    public string? Shell { get; init; }

    /// <summary>
    /// 是否异步执行（不阻塞）
    /// </summary>
    public bool? Async { get; init; }

    /// <summary>
    /// 异步唤醒（退出码 2 时唤醒模型）
    /// </summary>
    public bool? AsyncRewake { get; init; }

    public override string GetDisplayText() {
        return StatusMessage ?? Command;
    }

    public override bool IsEqualTo(HookCommand other) {
        if (other is not BashCommandHook bash) return false;
        if (!base.IsEqualTo(other)) return false;

        return Command == bash.Command &&
               (Shell ?? "bash") == (bash.Shell ?? "bash");
    }
}
