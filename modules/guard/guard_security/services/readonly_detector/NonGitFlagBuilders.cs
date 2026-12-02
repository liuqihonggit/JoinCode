namespace JoinCode.Abstractions.Security.Shell;

/// <summary>
/// 非Git命令的安全标志构建器 — 所有非Git的 Build*SafeFlags 和 Check*Dangerous 方法
/// <para>单一数据源: <c>resources/guard/command_flags.yml</c>（加载器 <see cref="CommandFlagData"/>），此处只做查表与危险回调。</para>
/// </summary>
internal static class NonGitFlagBuilders {

    private static FrozenDictionary<string, FlagArgType> GetFlags(string command) =>
        CommandFlagData.Default.NonGitFlags[command];

    internal static FrozenDictionary<string, FlagArgType> BuildFileSafeFlags() => GetFlags("file");

    internal static FrozenDictionary<string, FlagArgType> BuildSortSafeFlags() => GetFlags("sort");

    internal static FrozenDictionary<string, FlagArgType> BuildManSafeFlags() => GetFlags("man");

    internal static FrozenDictionary<string, FlagArgType> BuildNetstatSafeFlags() => GetFlags("netstat");

    internal static FrozenDictionary<string, FlagArgType> BuildPsSafeFlags() => GetFlags("ps");

    internal static bool CheckPsDangerous(string _, IReadOnlyList<string> args) {
        // BSD 风格 e 修饰符显示环境变量
        return args.Any(a => a.Length > 0 && !a.StartsWith('-') && a.Contains('e'));
    }

    internal static FrozenDictionary<string, FlagArgType> BuildBase64SafeFlags() => GetFlags("base64");

    internal static FrozenDictionary<string, FlagArgType> BuildGrepSafeFlags() => GetFlags("grep");

    /// <summary>
    /// rg (ripgrep) 安全标志 — 对齐 TS COMMAND_ALLOWLIST.rg
    /// </summary>
    internal static FrozenDictionary<string, FlagArgType> BuildRgSafeFlags() => GetFlags("rg");

    /// <summary>
    /// jq 安全标志 — 对齐 TS READONLY_COMMAND_REGEXES.jq
    /// 故意排除: -f/--from-file/--rawfile/--slurpfile/--run-tests/-L/--library-path
    /// </summary>
    internal static FrozenDictionary<string, FlagArgType> BuildJqSafeFlags() => GetFlags("jq");

    /// <summary>
    /// jq 危险回调 — 阻止 $env/$ENV 访问（可能泄露环境变量）
    /// </summary>
    internal static bool CheckJqDangerous(string command, IReadOnlyList<string> _) {
        if (command.Contains("$env", StringComparison.Ordinal)
            || command.Contains("$ENV", StringComparison.Ordinal)) {
            return true;
        }

        return false;
    }

    /// <summary>
    /// find 安全标志 — 对齐 TS READONLY_COMMAND_REGEXES.find
    /// 故意排除: -delete, -exec, -execdir, -ok, -okdir, -fprint0?, -fls, -fprintf
    /// </summary>
    internal static FrozenDictionary<string, FlagArgType> BuildFindSafeFlags() => GetFlags("find");

    /// <summary>
    /// find 危险回调 — 阻止 -delete/-exec/-execdir/-ok/-okdir/-fprint/-fls/-fprintf（数据来自 yml）
    /// </summary>
    internal static bool CheckFindDangerous(string _, IReadOnlyList<string> args) {
        var dangerousOps = CommandFlagData.Default.FindDangerousArgs;
        foreach (var arg in args) {
            if (dangerousOps.Contains(arg)) {
                return true;
            }
        }

        return false;
    }

    internal static FrozenDictionary<string, FlagArgType> BuildChecksumSafeFlags() => GetFlags("checksum");

    internal static FrozenDictionary<string, FlagArgType> BuildTreeSafeFlags() => GetFlags("tree");

    internal static FrozenDictionary<string, FlagArgType> BuildDateSafeFlags() => GetFlags("date");

    internal static bool CheckDateDangerous(string _, IReadOnlyList<string> args) {
        // 位置参数必须以 + 开头（格式字符串），否则可能是设置系统时间的 MMDDhhmm 格式
        return args.Any(a => !a.StartsWith('-') && !a.StartsWith('+'));
    }

    internal static FrozenDictionary<string, FlagArgType> BuildHostnameSafeFlags() => GetFlags("hostname");

    internal static FrozenDictionary<string, FlagArgType> BuildLsofSafeFlags() => GetFlags("lsof");

    internal static bool CheckLsofDangerous(string _, IReadOnlyList<string> args) {
        var prefixes = CommandFlagData.Default.LsofDangerousPrefixes;
        foreach (var arg in args) {
            foreach (var prefix in prefixes) {
                if (arg.StartsWith(prefix, StringComparison.Ordinal)) return true;
            }
        }
        return false;
    }

    internal static FrozenDictionary<string, FlagArgType> BuildPgrepSafeFlags() => GetFlags("pgrep");

    internal static bool CheckTputDangerous(string command, IReadOnlyList<string> _) {
        var data = CommandFlagData.Default;

        // 阻止 -S 标志（从 stdin 读取能力名）
        foreach (var flag in data.TputDangerousFlags) {
            if (command.Contains(flag, StringComparison.Ordinal)) {
                return true;
            }
        }

        // 阻止危险能力名
        var spaceIdx = command.IndexOf(' ');
        if (spaceIdx < 0) return false;

        var capName = command[(spaceIdx + 1)..].Trim();
        return data.TputDangerousCapabilities.Contains(capName);
    }

    /// <summary>
    /// sed 危险回调 — 对齐 TS sedValidation.ts 双层防御
    /// 调用 SedValidation 检查 w/W(写文件) 和 e/E(执行命令) 危险操作
    /// </summary>
    internal static bool CheckSedDangerous(string command, IReadOnlyList<string> _) {
        return !SedValidation.IsSedCommandSafe(command);
    }

    internal static FrozenDictionary<string, FlagArgType> BuildSsSafeFlags() => GetFlags("ss");

    internal static FrozenDictionary<string, FlagArgType> BuildFdSafeFlags() => GetFlags("fd");

    internal static FrozenDictionary<string, FlagArgType> BuildXargsSafeFlags() => GetFlags("xargs");

    internal static FrozenDictionary<string, FlagArgType> BuildSedSafeFlags() => GetFlags("sed");

    /// <summary>
    /// docker logs 安全标志 — 对齐 TS DOCKER_READ_ONLY_COMMANDS["docker logs"]
    /// </summary>
    internal static FrozenDictionary<string, FlagArgType> BuildDockerLogsSafeFlags() => GetFlags("docker_logs");

    /// <summary>
    /// docker inspect 安全标志 — 对齐 TS DOCKER_READ_ONLY_COMMANDS["docker inspect"]
    /// </summary>
    internal static FrozenDictionary<string, FlagArgType> BuildDockerInspectSafeFlags() => GetFlags("docker_inspect");

    /// <summary>
    /// docker ps 安全标志 — 对齐 TS EXTERNAL_READONLY_COMMANDS["docker ps"]
    /// </summary>
    internal static FrozenDictionary<string, FlagArgType> BuildDockerPsSafeFlags() => GetFlags("docker_ps");

    /// <summary>
    /// docker images 安全标志 — 对齐 TS EXTERNAL_READONLY_COMMANDS["docker images"]
    /// </summary>
    internal static FrozenDictionary<string, FlagArgType> BuildDockerImagesSafeFlags() => GetFlags("docker_images");

    /// <summary>
    /// pyright 安全标志 — 对齐 TS PYRIGHT_READ_ONLY_COMMANDS
    /// 注意: pyright 不尊重 -- 约定（RespectsDoubleDash=false）
    /// </summary>
    internal static FrozenDictionary<string, FlagArgType> BuildPyrightSafeFlags() => GetFlags("pyright");

    /// <summary>
    /// pyright 危险标志检查 — 阻止 --watch/-w（持续监听模式）
    /// 对齐 TS PYRIGHT_READ_ONLY_COMMANDS additionalCommandIsDangerousCallback
    /// </summary>
    internal static bool CheckPyrightDangerous(string command, IReadOnlyList<string> args) {
        var dangerousFlags = CommandFlagData.Default.PyrightDangerousFlags;
        foreach (var arg in args) {
            if (dangerousFlags.Contains(arg)) {
                return true;
            }
        }

        return false;
    }
}
