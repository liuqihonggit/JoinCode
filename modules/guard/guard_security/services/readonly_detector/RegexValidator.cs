namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// 正则验证器实现 — 依赖 ICommandCatalog + IShellMetacharacterDetector
/// <para>对齐 TS READONLY_COMMAND_REGEXES</para>
/// </summary>
internal sealed class RegexValidator : IRegexValidator {
    private readonly ICommandCatalog _catalog;
    private readonly IShellMetacharacterDetector _metacharDetector;

    /// <summary>构造正则验证器</summary>
    public RegexValidator(ICommandCatalog catalog, IShellMetacharacterDetector metacharDetector) {
        _catalog = catalog;
        _metacharDetector = metacharDetector;
    }

    /// <inheritdoc />
    public bool MatchesReadOnlyRegex(string command) {
        var spaceIdx = command.IndexOf(' ');
        var cmdName = spaceIdx >= 0 ? command[..spaceIdx] : command;

        if (_catalog.IsSimpleReadOnly(cmdName)) {
            if (!_metacharDetector.ContainsShellMetacharacters(command)) {
                return true;
            }
        }

        return command is "pwd" or "whoami"
            || BashSecurityRegex.EchoCommandRegex().IsMatch(command)
            || BashSecurityRegex.CdCommandRegex().IsMatch(command)
            || BashSecurityRegex.LsCommandRegex().IsMatch(command)
            || BashSecurityRegex.FindCommandRegex().IsMatch(command)
            || BashSecurityRegex.NodeShortVersionRegex().IsMatch(command)
            || BashSecurityRegex.NodeVersionRegex().IsMatch(command)
            || BashSecurityRegex.PythonVersionRegex().IsMatch(command)
            || BashSecurityRegex.HistoryCommandRegex().IsMatch(command)
            || BashSecurityRegex.AliasCommandRegex().IsMatch(command)
            || BashSecurityRegex.ArchCommandRegex().IsMatch(command)
            || BashSecurityRegex.HostnameCommandRegex().IsMatch(command);
    }

    /// <inheritdoc />
    public bool ContainsGitDangerousFlags(string command) {
        if (!command.StartsWith("git", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        if (command.Contains(" -c ", StringComparison.Ordinal)
            || command.Contains(" --exec-path", StringComparison.Ordinal)
            || command.Contains(" --config-env", StringComparison.Ordinal)) {
            return true;
        }

        return false;
    }
}
