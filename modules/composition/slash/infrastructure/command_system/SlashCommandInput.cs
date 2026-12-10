namespace JoinCode.ChatCommands;

/// <summary>
/// 斜杠命令输入判定 — 统一各宿主派发口径：以 / 开头，或帮助别名 "?"（唯一无斜杠别名）。
/// 缺了 "?" 分支，用户输入会被当成普通消息发给模型（实测 /help 声明的别名失效）。
/// </summary>
public static class SlashCommandInput {
    /// <summary>是否应走斜杠命令链路（支持前导空白）。</summary>
    public static bool IsCommandInput(string input) {
        var trimmed = input.TrimStart();
        return trimmed.StartsWith('/') || trimmed == "?" || trimmed.StartsWith("? ", StringComparison.Ordinal);
    }
}
