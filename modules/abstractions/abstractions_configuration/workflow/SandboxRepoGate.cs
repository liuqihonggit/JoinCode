namespace JoinCode.Abstractions.Configuration;

/// <summary>
/// <c>sandbox.allowNewRepositories</c> 门控（Claude Code 2.1.346，macOS）— 判定沙箱内命令是否在创建或克隆 git 仓库。
/// <para>基准语义：allowNewRepositories 开启时沙箱内命令可在项目内克隆或新建仓库；未开启时不得创建。
/// 由 Shell 沙箱策略在进沙箱前消费：开启总开关且 allowNewRepositories=false 时阻断 git init / git clone。</para>
/// </summary>
public static class SandboxRepoGate {
    /// <summary>git 全局选项中会吞掉下一个参数的选项（跳过参数值后才能找到子命令）。</summary>
    private static readonly HashSet<string> OptionsWithValue = new(StringComparer.Ordinal) {
        "-C", "-c", "--git-dir", "--work-tree", "--namespace", "--super-prefix", "--config-env",
    };

    /// <summary>命令串中是否含 git init / git clone 调用（按复合命令分段 + 剥离前导环境变量后匹配）。</summary>
    /// <param name="input">原始 shell 命令串（null/空白返回 false）。</param>
    /// <returns>存在创建或克隆仓库的调用返回 true。</returns>
    public static bool IsRepositoryCreation(string? input) {
        if (string.IsNullOrWhiteSpace(input)) return false;
        foreach (var segment in SandboxGate.SplitCompoundCommand(input)) {
            var trimmed = SandboxGate.StripLeadingEnvVars(segment.Trim());
            if (trimmed.Length > 0 && SegmentCreatesRepository(trimmed)) return true;
        }
        return false;
    }

    private static bool SegmentCreatesRepository(string segment) {
        var words = segment.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !IsGitExecutable(words[0])) return false;
        for (var i = 1; i < words.Length; i++) {
            var word = words[i];
            if (OptionsWithValue.Contains(word)) { i++; continue; }
            if (word.StartsWith('-')) continue;
            var subcommand = word.Trim('"', '\'');
            return subcommand.Equals("init", StringComparison.Ordinal) || subcommand.Equals("clone", StringComparison.Ordinal);
        }
        return false;
    }

    private static bool IsGitExecutable(string word) {
        var name = word.Trim('"', '\'').Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0) name = name[(slash + 1)..];
        return name.Equals("git", StringComparison.OrdinalIgnoreCase) || name.Equals("git.exe", StringComparison.OrdinalIgnoreCase);
    }
}
