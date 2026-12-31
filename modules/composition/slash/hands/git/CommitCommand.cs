namespace JoinCode.ChatCommands;

/// <summary>
/// /commit 命令 - 创建 Git 提交
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Commit, Description = "创建 Git 提交", Usage = "/commit [message]", Category = ChatCommandCategory.Code, ArgumentHint = "[message]")]
[ChatCommandArg("message", Type = "string", Description = "提交消息")]
public sealed class CommitCommand : ChatCommandBase {
    // 禁止提交的文件名子串来自 resources/composition/commit_guard.yml，
    // 由 CommitGuardData 解析并冻结（子串匹配不区分大小写）。

    /// <summary>
    /// 渐进式披露 — 已读说明的会话状态(key: sessionId, value: 确认时间)
    /// <para>首次 /commit 返回说明不执行,二次 /commit(60s 内)确认执行。对齐 sed 两阶段确认模式。</para>
    /// <para>ImmutableDictionary + CAS 无锁更新,读取无竞争。</para>
    /// </summary>
    private static ImmutableHamT<SessionId, DateTime> ReadConfirmedSessions = ImmutableHamT<SessionId, DateTime>.Empty;

    /// <summary>
    /// 读说明确认窗口 — 60s 内有效(对齐 sed SedConfirmationWindow)
    /// </summary>
    private static readonly TimeSpan ConfirmationWindow = FeatureFlagCatalog.GetTimeSpan("CommitCommand.ConfirmationWindowMs");

    /// <summary>
    /// 异步执行 /commit 命令，创建 Git 提交（含敏感文件检测和渐进式披露确认）
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>

    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var normalizedArgs = ChatCommandBase.GetNormalizedArgs(context);
        if (TryHandlePreflightArguments(normalizedArgs)) {
            return ChatCommandResult.Continue();
        }

        // 渐进式披露:首次调用返回说明不执行,二次确认执行(SessionId 为空时跳过,兼容测试)
        if (TryBlockForReadDisclosure(context)) {
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine($"{TerminalColors.Muted}正在创建提交...{AnsiStyleEnumConstants.Reset}");

        var fs = context.GetCommandServices().FileSystem;
        var gitRunner = ChatCommandBase.GetService<IGitCommandRunner>(context)
            ?? throw new InvalidOperationException("IGitCommandRunner 未注册");
        var status = await RunGitCommandAsync("status --porcelain", context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(status)) {
            // 对齐 TS: 不创建空提交
            TerminalHelper.WriteLine("没有要提交的变更");
            return ChatCommandResult.Continue();
        }

        // 对齐 TS: Git Safety Protocol — 检查是否包含敏感文件
        if (!ConfirmSecretFiles(context, status)) {
            return ChatCommandResult.Continue();
        }

        TerminalHelper.WriteLine("=== 要提交的文件 ===");
        TerminalHelper.WriteLine(status);

        var args = ChatCommandBase.GetSplitArgs(context);
        var message = await ResolveCommitMessageAsync(context, args, fs, gitRunner).ConfigureAwait(false);
        if (message is null) return ChatCommandResult.Continue();

        // 约束回显检查 — 与 git_commit 工具共用同一个检查器（CommitConstraintEchoChecker）
        if (CommitConstraintEchoChecker.ContainsConstraintEcho(message)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}提交被拦截：commit 消息疑似回显了元指令/规则约束。{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine(CommitConstraintEchoChecker.BuildDenyReason());
            return ChatCommandResult.Continue();
        }

        // AI 署名守卫（ADR 0258）— 与 git_commit 中间件共用 CommitAttributionGuard
        if (JccFeatureFlags.ProjectFootprintAttributionGuardEnabled && CommitAttributionGuard.ContainsAiAttribution(message)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}提交被拦截：commit 消息包含 AI 署名标记。{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine(CommitAttributionGuard.BuildDenyReason());
            return ChatCommandResult.Continue();
        }

        if (!(context.Confirm?.Invoke("确认提交这些变更？") ?? false)) {
            TerminalHelper.WriteLine("取消提交");
            return ChatCommandResult.Continue();
        }

        await CommitAndReportAsync(context, fs, gitRunner, message).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private bool TryHandlePreflightArguments(string normalizedArgs) {
        if (ChatCommandBase.IsHelpFlag(normalizedArgs)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /commit fix: 修正登录超时；省略消息时自动生成建议提交信息");
            return true;
        }
        // --amend/--no-verify 等旗标不被支持：不能当成提交消息，更不能让人以为已生效
        if (normalizedArgs.StartsWith('-')) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知选项: {normalizedArgs}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return true;
        }
        return false;
    }

    private static async Task CommitAndReportAsync(
        ChatCommandContext context, IFileSystem fs, IGitCommandRunner gitRunner, string message) {
        // 对齐 TS: Git Safety Protocol — 不使用 --no-verify、不使用 --amend
        // 项目足迹守卫（ADR 0258）：add -A 前确保项目本地 .jcc/ 已被 git 本地 info/exclude 排除
        if (JccFeatureFlags.ProjectFootprintGitExcludeEnabled) {
            _ = await ProjectGitExcludeGuard.EnsureExcludedAsync(fs, cancellationToken: context.CancellationToken).ConfigureAwait(false);
        }
        _ = await RunGitCommandAsync("add -A", context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
        var commitResult = await RunGitCommandArgvAsync(
            [GitSubCommand.Commit.ToValue(), "-m", message], context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
        if (commitResult.Contains("error") || commitResult.Contains("fatal")) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}提交失败: {commitResult}{AnsiStyleEnumConstants.Reset}");
            return;
        }
        TerminalHelper.WriteLine($"{TerminalColors.Success}提交成功！{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine(commitResult);
    }

    private static bool TryBlockForReadDisclosure(ChatCommandContext context) {
        var sessionId = context.SessionId;
        if (sessionId.IsEmpty) {
            return false;
        }

        if (!IsReadConfirmed(sessionId)) {
            ShowUsageDisclosure();
            MarkReadConfirmed(sessionId);
            TerminalHelper.WriteLine($"{TerminalColors.Muted}\n再次调用 /commit 确认执行(60s 内有效)。{AnsiStyleEnumConstants.Reset}");
            return true;
        }

        // 已读确认,清除状态,继续执行
        ImmutableInterlocked.Update(ref ReadConfirmedSessions, d => d.Remove(sessionId));
        return false;
    }

    private static bool ConfirmSecretFiles(ChatCommandContext context, string status) {
        var files = status.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Length > 3 ? line[3..].Trim() : line.Trim())
            .ToList();

        var secretFiles = files.Where(f =>
            CommitGuardData.Default.SecretFilePatterns.Any(p => f.Contains(p, StringComparison.OrdinalIgnoreCase))).ToList();

        if (secretFiles.Count == 0) {
            return true;
        }

        TerminalHelper.WriteLine($"{TerminalColors.Warning}警告: 以下文件可能包含敏感信息:{AnsiStyleEnumConstants.Reset}");
        foreach (var f in secretFiles)
            TerminalHelper.WriteLine($"  {TerminalColors.Warning}{f}{AnsiStyleEnumConstants.Reset}");

        if (!(context.Confirm?.Invoke("确认提交这些文件？") ?? false)) {
            TerminalHelper.WriteLine("取消提交");
            return false;
        }
        return true;
    }

    private async Task<string?> ResolveCommitMessageAsync(
        ChatCommandContext context, string[] args, IFileSystem fs, IGitCommandRunner gitRunner) {
        if (args.Length > 0) {
            return ChatCommandBase.GetNormalizedArgs(context);
        }
        return await ResolveGeneratedMessageAsync(context, fs, gitRunner).ConfigureAwait(false);
    }

    /// <summary>
    /// 生成并确认提交信息；返回 null 表示用户取消提交。
    /// </summary>
    private async Task<string?> ResolveGeneratedMessageAsync(ChatCommandContext context, IFileSystem fs, IGitCommandRunner gitRunner) {
        var message = await GenerateCommitMessageAsync(context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
        TerminalHelper.WriteLine($"\n建议的提交信息: {message}");

        if (context.Confirm?.Invoke("使用此提交信息？") ?? false) {
            return message;
        }

        var customMessage = context.Prompt?.Invoke("请输入提交信息: ");
        if (customMessage is null) {
            // 非交互模式或测试环境取消提交
            if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
                TerminalHelper.WriteLine("取消提交（非交互模式）");
                return null;
            }
            customMessage = TerminalHelper.ReadLine();
        }
        if (string.IsNullOrWhiteSpace(customMessage)) {
            TerminalHelper.WriteLine("取消提交");
            return null;
        }
        return customMessage;
    }

    private static async Task<string> GenerateCommitMessageAsync(CancellationToken cancellationToken, IFileSystem fs, IGitCommandRunner gitRunner) {
        try {
            var diff = await RunGitCommandAsync($"{GitSubCommand.Diff.ToValue()} --cached --stat", cancellationToken, fs, gitRunner).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(diff)) {
                diff = await RunGitCommandAsync($"{GitSubCommand.Diff.ToValue()} --stat", cancellationToken, fs, gitRunner).ConfigureAwait(false);
            }

            var files = await RunGitCommandAsync($"{GitSubCommand.Diff.ToValue()} --name-only", cancellationToken, fs, gitRunner).ConfigureAwait(false);
            var fileList = files.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

            if (fileList.Count == 1) {
                var file = fileList[0];
                var extension = Path.GetExtension(file);

                if (file.Contains("test", StringComparison.OrdinalIgnoreCase))
                    return $"添加 {Path.GetFileName(file)} 测试";

                if (extension is ".cs" or ".ts" or ".js" or ".py")
                    return $"更新 {Path.GetFileName(file)}";

                if (extension is ".md" or ".txt")
                    return $"更新文档: {Path.GetFileName(file)}";
            }

            var added = fileList.Count(f => f.Contains("new", StringComparison.OrdinalIgnoreCase));
            var deleted = fileList.Count(f => f.Contains("delete", StringComparison.OrdinalIgnoreCase));

            if (added > 0 && deleted == 0)
                return $"添加 {added} 个新文件";

            if (deleted > 0 && added == 0)
                return $"删除 {deleted} 个文件";

            if (fileList.Count <= 3)
                return $"更新: {string.Join(", ", fileList.Select(Path.GetFileName))}";

            return $"更新 {fileList.Count} 个文件";
        } catch {
            return "更新代码";
        }
    }

    private static async Task<string> RunGitCommandArgvAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken, IFileSystem fs, IGitCommandRunner gitRunner) {
        try {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(FeatureFlagCatalog.GetTimeSpan("CommitCommand.CancelAfterMs"));
            var result = await gitRunner.ExecuteArgvAsync(arguments, DirectoryPath.From(fs.GetCurrentDirectory()), cts.Token).ConfigureAwait(false);
            return string.IsNullOrEmpty(result.Output) ? result.Error : result.Output;
        } catch (Exception ex) {
            ChatCommandBase.HandleError("执行Git命令", ex);
            return string.Empty;
        }
    }

    private static async Task<string> RunGitCommandAsync(string arguments, CancellationToken cancellationToken, IFileSystem fs, IGitCommandRunner gitRunner) {
        try {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(FeatureFlagCatalog.GetTimeSpan("CommitCommand.CancelAfterMs"));
            var result = await gitRunner.ExecuteAsync(arguments, DirectoryPath.From(fs.GetCurrentDirectory()), cts.Token).ConfigureAwait(false);
            return string.IsNullOrEmpty(result.Output) ? result.Error : result.Output;
        } catch (Exception ex) {
            ChatCommandBase.HandleError("执行Git命令", ex);
            return string.Empty;
        }
    }

    /// <summary>
    /// 是否已读说明确认(60s 窗口内)
    /// </summary>
    private static bool IsReadConfirmed(SessionId sessionId) {
        if (Volatile.Read(ref ReadConfirmedSessions).TryGetValue(sessionId, out var confirmedAt)) {
            if (DateTime.UtcNow - confirmedAt <= ConfirmationWindow)
                return true;
            ImmutableInterlocked.Update(ref ReadConfirmedSessions, d => d.Remove(sessionId));
        }
        return false;
    }

    /// <summary>
    /// 标记已读说明确认
    /// </summary>
    private static void MarkReadConfirmed(SessionId sessionId) {
        ImmutableInterlocked.Update(ref ReadConfirmedSessions, d => d.SetItem(sessionId, DateTime.UtcNow));
    }

    /// <summary>
    /// 显示使用说明(渐进式披露)— 包含减法诚实原则
    /// </summary>
    private static void ShowUsageDisclosure() {
        TerminalHelper.WriteLine($"{TerminalColors.Warning}=== /commit 使用说明(渐进式披露)==={AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("/commit 创建 Git 提交,自动执行:");
        TerminalHelper.WriteLine("  1. 敏感文件检测(.env/credentials/secret/password/apikey/token 禁止提交)");
        TerminalHelper.WriteLine("  2. 提交信息生成(基于 git diff)");
        TerminalHelper.WriteLine("  3. 用户确认");
        TerminalHelper.WriteLine("  4. git add -A + git commit -m \"msg\"");
        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine($"{TerminalColors.Warning}提交信息规范(减法诚实原则):{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine("  - 禁止\"已移除\"括号噪声:用户明确移除某物后,禁止写\"新增 X(无 Y)\"");
        TerminalHelper.WriteLine("  - 只描述实际新增/修改的内容,不提已消失之物");
        TerminalHelper.WriteLine("  - 格式: 类型: 描述(feat/fix/refactor/docs/test/chore)");
        TerminalHelper.WriteLine("  - 禁止包含分支名、PR/Issue 编号、无意义标记");
        TerminalHelper.WriteLine();
        TerminalHelper.WriteLine("用法: /commit [可选提交信息]");
    }
}