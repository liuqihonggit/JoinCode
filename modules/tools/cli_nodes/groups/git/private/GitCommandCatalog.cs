namespace JoinCode.CliNode.Git;

/// <summary>
/// 分组内工具 → git 命令的参数列表映射。参数名与 [McpToolParameter] 特性保持一致（见 help.txt）。
/// 描述数据来自现有特性，本文件只负责「怎么执行」，不重复写任何说明。
/// 一律输出 argv 参数列表（不走命令行字符串拼接），避免提交信息中的换行、引号、尖括号被误伤（ADR 0259）。
/// </summary>
internal static class GitCommandCatalog {
    private static readonly FrozenDictionary<string, Func<ArgBag, IReadOnlyList<string>>> Builders =
        new Dictionary<string, Func<ArgBag, IReadOnlyList<string>>>(StringComparer.Ordinal) {
            ["git_status"] = StatusArgs,
            ["git_add"] = AddArgs,
            ["git_commit"] = CommitArgs,
            ["git_push"] = PushArgs,
            ["git_pull"] = PullArgs,
            ["git_log"] = LogArgs,
            ["git_diff"] = DiffArgs,
            ["git_branch"] = BranchArgs,
            ["git_clone"] = CloneArgs,
            ["git_submodule_update"] = SubmoduleUpdateArgs
        }.ToFrozenDictionary(StringComparer.Ordinal);

    public static IEnumerable<string> ToolIds => Builders.Keys.OrderBy(id => id, StringComparer.Ordinal);

    // Explicit interface: TryGetValue 的 out 参数标注为 [MaybeNullWhen(false)]，
    // 直接转发会让调用方在「返回 true」时仍看到可空委托。这里承诺 false 才为 null。
    public static bool TryGet(string toolId, [NotNullWhen(true)] out Func<ArgBag, IReadOnlyList<string>>? builder) =>
        Builders.TryGetValue(toolId, out builder);

    private static IReadOnlyList<string> StatusArgs(ArgBag a) => ["status", "--porcelain", "-b"];

    private static IReadOnlyList<string> AddArgs(ArgBag a) =>
        ["add", "--", OptionalFirst(a, "path", ".")];

    private static IReadOnlyList<string> CommitArgs(ArgBag a) {
        var message = RequiredFirst(a, "message",
            "git_commit 缺少必填参数 --message（由 [McpToolParameter] 标记为必填）。正确写法: jcc-tool-git.exe git_commit --message \"...\"");
        var args = new List<string> { "commit", "-m", message };
        if (IsTrue(a.Get("allow_empty"))) {
            args.Add("--allow-empty");
        }
        return args;
    }

    private static IReadOnlyList<string> PushArgs(ArgBag a) {
        var args = new List<string> { "push" };
        if (IsTrue(a.Get("force"))) {
            args.Add("--force");
        }
        args.Add(a.Get("remote", "origin"));
        AddIfPresent(args, a.Get("branch"));
        return args;
    }

    private static IReadOnlyList<string> PullArgs(ArgBag a) {
        var args = new List<string> { "pull", a.Get("remote", "origin") };
        AddIfPresent(args, a.Get("branch"));
        return args;
    }

    private static IReadOnlyList<string> LogArgs(ArgBag a) {
        var format = a.Get("format", "oneline") switch {
            "short" => "--pretty=short",
            "full" => "--pretty=fuller",
            _ => "--oneline"
        };
        return ["log", format, "-n", a.Get("count", "10")];
    }

    private static IReadOnlyList<string> DiffArgs(ArgBag a) {
        var args = new List<string> { "diff" };
        var mode = a.Get("mode", "worktree");
        if (mode is "staged" or "cached") {
            args.Add("--cached");
        }
        var path = a.Get("path");
        if (!string.IsNullOrWhiteSpace(path)) {
            args.Add("--");
            args.Add(path);
        }
        return args;
    }

    private static IReadOnlyList<string> BranchArgs(ArgBag a) {
        var name = RequiredFirst(a, "branch_name",
            "git_branch 缺少必填参数 --branch_name。正确写法: jcc-tool-git.exe git_branch --branch_name feature/x");
        var operation = a.Get("operation", "switch");
        if (operation == "create") {
            var args = new List<string> { "checkout", "-b", name };
            AddIfPresent(args, a.Get("base_branch"));
            return args;
        }
        return operation == "delete" ? ["branch", "-D", name] : ["checkout", name];
    }

    private static IReadOnlyList<string> CloneArgs(ArgBag a) {
        var url = RequiredFirst(a, "url",
            "git_clone 缺少必填参数 --url。正确写法: jcc-tool-git.exe git_clone --url https://...");
        var args = new List<string> { "clone" };
        var branch = a.Get("branch");
        if (!string.IsNullOrWhiteSpace(branch)) {
            args.Add("--branch");
            args.Add(branch);
        }
        if (IsTrue(a.Get("recursive"))) {
            args.Add("--recursive");
        }
        args.Add(url);
        AddIfPresent(args, a.Get("directory"));
        return args;
    }

    private static IReadOnlyList<string> SubmoduleUpdateArgs(ArgBag a) {
        var jobs = a.Get("jobs") ?? (Environment.ProcessorCount * 2).ToString();
        var depth = a.Get("depth", "1");
        return ["submodule", "update", "--init", "--recursive", "--jobs", jobs, "--depth", depth];
    }

    private static string OptionalFirst(ArgBag a, string key, string fallback) =>
        a.Get(key) ?? (a.Positional.Length > 0 ? a.Positional[0] : fallback);

    private static string RequiredFirst(ArgBag a, string key, string errorMessage) =>
        a.Get(key) ?? (a.Positional.Length > 0 ? a.Positional[0] : throw new ArgumentException(errorMessage));

    private static bool IsTrue(string? raw) =>
        raw is not null && raw.Equals("true", StringComparison.OrdinalIgnoreCase);

    private static void AddIfPresent(List<string> args, string? value) {
        if (!string.IsNullOrWhiteSpace(value)) {
            args.Add(value);
        }
    }
}