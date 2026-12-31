namespace JoinCode.Abstractions.Hooks;

/// <summary>技能 / 命令正文的内联 Shell 命令提取与剥离 — 对齐 Claude Code 内联 Shell 语法（反引号包裹的 !`cmd`）。</summary>
public static class SkillInlineShellCommands {
    /// <summary>提取正文里的内联 Shell 命令（!`cmd` 形式，按出现顺序、去重）。</summary>
    /// <param name="content">技能正文。</param>
    /// <returns>命令列表。</returns>
    public static IReadOnlyList<string> Extract(string content) {
        var commands = new List<string>();
        var index = 0;
        while ((index = content.IndexOf("!`", index, StringComparison.Ordinal)) >= 0) {
            var start = index + 2;
            var end = content.IndexOf('`', start);
            if (end < 0) break;
            var command = content[start..end].Trim();
            if (command.Length > 0 && !commands.Contains(command, StringComparer.Ordinal))
                commands.Add(command);
            index = end + 1;
        }
        return commands;
    }

    /// <summary>把被拒绝的内联 Shell 命令替换成拒绝标记，保留其余正文。</summary>
    /// <param name="content">技能正文。</param>
    /// <param name="refused">被拒绝的命令列表。</param>
    /// <returns>处理后的正文。</returns>
    public static string RemoveRefused(string content, IReadOnlyCollection<string> refused) {
        var result = content;
        foreach (var command in refused) {
            result = result.Replace($"!`{command}`", $"[已拒绝执行内联 Shell 命令: {command}]", StringComparison.Ordinal);
        }
        return result;
    }
}
