namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// 标志验证器实现 — 无独立数据源，纯逻辑验证
/// <para>对齐 TS validateFlags</para>
/// </summary>
internal sealed class FlagValidator : IFlagValidator {
    /// <inheritdoc />
    public bool ValidateFlags(
        IReadOnlyList<string> args,
        FrozenDictionary<string, FlagArgType> safeFlags,
        bool respectsDoubleDash) {
        var i = 0;
        var pastDelimiter = false;

        while (i < args.Count) {
            var arg = args[i];

            if (pastDelimiter) {
                i++;
                continue;
            }

            if (arg == "--") {
                if (!respectsDoubleDash) {
                    return false;
                }

                pastDelimiter = true;
                i++;
                continue;
            }

            if (!arg.StartsWith('-') || arg.Length == 1) {
                i++;
                continue;
            }

            if (arg.StartsWith("--")) {
                if (!TryValidateLongFlag(arg, safeFlags, out var step)) {
                    return false;
                }
                i += step;
                continue;
            }

            if (!TryValidateShortFlags(arg, safeFlags, out var advance)) {
                return false;
            }
            i += advance;
        }

        return true;
    }

    private static bool TryValidateLongFlag(string arg, FrozenDictionary<string, FlagArgType> safeFlags, out int step) {
        var eqIdx = arg.IndexOf('=');
        var flagName = eqIdx >= 0 ? arg[..eqIdx] : arg;

        if (!safeFlags.TryGetValue(flagName, out var flagType)) {
            step = 0;
            return false;
        }

        step = flagType == FlagArgType.Required && eqIdx < 0 ? 2 : 1;
        return true;
    }

    private static bool TryValidateShortFlags(string arg, FrozenDictionary<string, FlagArgType> safeFlags, out int advance) {
        advance = 1;
        for (var j = 1; j < arg.Length; j++) {
            var shortFlag = $"-{arg[j]}";
            if (!safeFlags.TryGetValue(shortFlag, out var flagType)) {
                return false;
            }

            if (flagType == FlagArgType.Required) {
                // 参数值已内联则消耗到此处为止，否则下一个 token 是参数值
                advance = j + 1 < arg.Length ? 1 : 2;
                return true;
            }
        }

        return true;
    }
}
