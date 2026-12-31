namespace JoinCode.Abstractions.Interfaces;

/// <summary>
/// Git 命令执行结果
/// </summary>
public sealed class GitCommandResult : ICommandExecutionResult {
    /// <summary>获取是否成功。</summary>
    public required bool Success { get; init; }
    /// <summary>获取标准输出。</summary>
    public string Output { get; init; } = string.Empty;
    /// <summary>获取标准错误。</summary>
    public string Error { get; init; } = string.Empty;
    /// <summary>获取退出码。</summary>
    public int ExitCode { get; init; }
    /// <summary>获取执行耗时。</summary>
    public TimeSpan ExecutionTime { get; init; } = TimeSpan.Zero;

    int? ICommandExecutionResult.ExitCode => ExitCode;

    public override string ToString() =>
        $"[Git {(Success ? "OK" : "FAIL")}] ExitCode={ExitCode}, {ExecutionTime.TotalMilliseconds:F0}ms";
}

/// <summary>
/// 合并冲突检测结果 — 基于 git merge-tree --write-tree（只读，不污染工作区）
/// </summary>
public sealed class MergeConflictResult {
    /// <summary>获取是否存在冲突。</summary>
    public required bool HasConflict { get; init; }
    /// <summary>获取冲突文件列表。</summary>
    public IReadOnlyList<string> ConflictFiles { get; init; } = [];
    /// <summary>获取合并后树对象 OID。</summary>
    public string MergedTreeOid { get; init; } = string.Empty;
    /// <summary>获取错误消息。</summary>
    public string Error { get; init; } = string.Empty;
}

/// <summary>
/// 遗留冲突标记检测结果 — 扫描工作区中是否存在未被清理的 git 冲突标记
/// </summary>
public sealed class StaleConflictMarkerResult {
    /// <summary>获取是否存在遗留冲突标记。</summary>
    public required bool HasStaleMarkers { get; init; }
    /// <summary>获取包含冲突标记的文件列表。</summary>
    public IReadOnlyList<string> Files { get; init; } = [];
    /// <summary>获取错误消息。</summary>
    public string Error { get; init; } = string.Empty;
}

/// <summary>
/// Git 命令统一执行器 — 消除各处重复的 ExecuteGitCommandAsync 私有方法
/// <para>
/// 核心价值：
/// 1. 统一 git 进程调用（编码、环境变量、错误处理）
/// 2. 强制走 IProcessService（消除直接 ProcessStartInfo 绕过安全检查的隐患）
/// 3. 统一 GIT_TERMINAL_PROMPT=0 环境变量（避免交互式提示卡死）
/// </para>
/// </summary>
public interface IGitCommandRunner {
    /// <summary>
    /// 执行 git 命令并返回结果
    /// </summary>
    /// <param name="arguments">git 子命令及参数（如 "status --porcelain"）</param>
    /// <param name="workingDirectory">工作目录（null 或 Empty=当前目录）</param>
    /// <param name="ct">取消令牌</param>
    Task<GitCommandResult> ExecuteAsync(
        string arguments,
        DirectoryPath? workingDirectory = null,
        CancellationToken ct = default);

    /// <summary>
    /// 以参数列表（argv）方式执行 git 命令 — 每个元素原样成为一个 argv，不经过命令行字符串拼接与 shell 解析。
    /// <para>
    /// 数据参数（提交信息、路径等）必须走本方法：<c>UseShellExecute=false</c> + <c>ArgumentList</c> 时
    /// 换行、引号、尖括号等只是普通字符，不会被 shell 元字符校验误伤，也不会发生引号转义损坏。
    /// 选项位必须由代码固定，不可信值只能放在值位或 <c>--</c> 之后。
    /// </para>
    /// </summary>
    /// <param name="arguments">git 子命令及参数列表（如 ["commit", "-m", message]）</param>
    /// <param name="workingDirectory">工作目录（null 或 Empty=当前目录）</param>
    /// <param name="ct">取消令牌</param>
    Task<GitCommandResult> ExecuteArgvAsync(
        IReadOnlyList<string> arguments,
        DirectoryPath? workingDirectory = null,
        CancellationToken ct = default);

    /// <summary>
    /// 只读检测两个分支合并是否冲突 — 基于 git merge-tree --write-tree（不污染工作区、不修改索引）
    /// </summary>
    /// <param name="branch1">第一个分支（ours）</param>
    /// <param name="branch2">第二个分支（theirs）</param>
    /// <param name="workingDirectory">工作目录（null 或 Empty=当前目录）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>HasConflict=true 时 ConflictFiles 列出冲突文件；退出码 0=无冲突，1=有冲突</returns>
    Task<MergeConflictResult> DetectMergeConflictAsync(
        string branch1,
        string branch2,
        DirectoryPath? workingDirectory = null,
        CancellationToken ct = default);

    /// <summary>
    /// 扫描工作区中是否存在遗留的 git 冲突标记（&lt;&lt;&lt;&lt;&lt;&lt;&lt; / ======= / &gt;&gt;&gt;&gt;&gt;&gt;&gt;）
    /// <para>用于防止上次 merge 失败后未清理就 commit，导致冲突标记被后续 merge 合入主干</para>
    /// </summary>
    /// <param name="workingDirectory">工作目录（null 或 Empty=当前目录）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>HasStaleMarkers=true 时 Files 列出包含冲突标记的文件路径</returns>
    Task<StaleConflictMarkerResult> DetectStaleConflictMarkersAsync(
        DirectoryPath? workingDirectory = null,
        CancellationToken ct = default);
}