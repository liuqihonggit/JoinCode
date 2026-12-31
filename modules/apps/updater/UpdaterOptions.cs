namespace JoinCode.Updater;

/// <summary>jcc-update 启动参数 — 宿主只传已下载并校验过 SHA256 的整包 zip 与目标目录。</summary>
internal sealed record UpdaterOptions {
    /// <summary>等待退出的主进程 ID（≤0 表示不等待）。</summary>
    public int WaitPid { get; init; }

    /// <summary>整包 zip 路径（必须在目标目录的同卷 .update 下，保证替换是同卷 rename）。</summary>
    public required FilePath ZipPath { get; init; }

    /// <summary>期望的整包 SHA256（小写十六进制）。</summary>
    public required Sha256Hex ExpectedSha256 { get; init; }

    /// <summary>待替换的安装目录（zip 解压覆盖目标）。</summary>
    public required DirectoryPath TargetDirectory { get; init; }

    /// <summary>更新完成后要启动的宿主 exe 文件名（位于 <see cref="TargetDirectory"/> 下，无参数）。</summary>
    public required string RestartExeName { get; init; }

    /// <summary>等待主进程退出的最长时间（秒）。</summary>
    public int WaitSeconds { get; init; } = 120;

    /// <summary>日志文件路径；空路径（默认）= &lt;TargetDirectory&gt;/.update/update.log。</summary>
    public FilePath LogPath { get; init; }

    /// <summary>解析命令行参数。</summary>
    /// <param name="args">进程参数。</param>
    /// <param name="options">解析成功时的选项。</param>
    /// <param name="error">解析失败时的原因。</param>
    /// <returns>解析成功返回 true。</returns>
    internal static bool TryParse(string[] args, out UpdaterOptions? options, out string? error) {
        options = null;
        error = null;
        var waitPid = 0;
        var waitSeconds = 120;
        string? zip = null, sha = null, target = null, restart = null, log = null;
        for (var i = 0; i < args.Length; i++) {
            var name = args[i];
            if (i + 1 >= args.Length) { error = $"参数 {name} 缺少取值"; return false; }
            var value = args[++i];
            switch (name) {
                case "--wait-pid":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out waitPid)) { error = "--wait-pid 必须是整数"; return false; }
                    break;
                case "--wait-seconds":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out waitSeconds) || waitSeconds < 1) { error = "--wait-seconds 必须是正整数"; return false; }
                    break;
                case "--zip": zip = value; break;
                case "--sha256": sha = value; break;
                case "--target": target = value; break;
                case "--restart": restart = value; break;
                case "--log": log = value; break;
                default: error = $"未知参数 {name}"; return false;
            }
        }
        if (string.IsNullOrWhiteSpace(zip) || string.IsNullOrWhiteSpace(sha) || string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(restart)) {
            error = "缺少必填参数（--zip / --sha256 / --target / --restart）";
            return false;
        }
        if (!Sha256Hex.TryParse(sha, out var expectedSha256)) { error = "--sha256 必须是 64 位十六进制"; return false; }
        options = new UpdaterOptions {
            WaitPid = waitPid,
            ZipPath = FilePath.From(zip),
            ExpectedSha256 = expectedSha256,
            TargetDirectory = DirectoryPath.From(target),
            RestartExeName = restart,
            WaitSeconds = waitSeconds,
            LogPath = FilePath.From(log),
        };
        return true;
    }
}
