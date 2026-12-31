namespace JoinCode.ChatCommands;

/// <summary>
/// /security-review 命令 — 对当前分支变更进行安全审查
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.SecurityReview, Description = "对当前分支变更进行安全审查", Usage = "/security-review [--fish 3|1]", Category = ChatCommandCategory.Code, ExposeToMcp = true)]
[ChatCommandArg("fish", Type = "string", Description = "鱼群规模档位：3（默认，三条金鱼）/ 1（一条金鱼省成本）")]
public sealed class SecurityReviewCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /security-review 命令，对当前分支变更进行安全审查
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("对当前分支未提交与已暂存变更执行安全审查；--fish 3（默认）/ --fish 1 选择金鱼条数");
            return ChatCommandResult.Continue();
        }
        if (!TryParseFishArguments(args, out var explicitMode, out var argError)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{argError}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        Diag.WriteLifecycle("[DIAG-SEC-REVIEW] ExecuteAsync entry");
        var fs = context.GetCommandServices().FileSystem;
        var gitRunner = ChatCommandBase.GetService<IGitCommandRunner>(context);
        if (gitRunner is null) {
            TerminalHelper.WriteLine("Git 命令执行器未注册，无法执行 /security-review");
            Diag.WriteLifecycle("[DIAG-SEC-REVIEW] gitRunner is null, returning early");
            return ChatCommandResult.Continue();
        }
        Diag.WriteLifecycle("[DIAG-SEC-REVIEW] gitRunner resolved");

        var (gitStatus, gitDiffNames, gitLog, gitDiff) = await CollectGitContextAsync(context, fs, gitRunner).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(gitStatus) && string.IsNullOrWhiteSpace(gitDiff)) {
            TerminalHelper.WriteLine("没有要审查的变更");
            Diag.WriteLifecycle("[DIAG-SEC-REVIEW] no changes, returning early");
            return ChatCommandResult.Continue();
        }

        var mode = explicitMode ?? ReviewerMode.ThreeFish;
        WriteFishEnvironmentNotice();
        var prompt = ReviewWorkflowRegistry.IsWorkflowEnabled
            ? BuildWorkflowPrompt(context, mode, gitStatus, gitDiffNames, gitLog, gitDiff)
            : BuildSecurityReviewPrompt(gitStatus, gitDiffNames, gitLog, gitDiff);
        await SendReviewPromptAsync(context, prompt).ConfigureAwait(false);

        Diag.WriteLifecycle("[DIAG-SEC-REVIEW] ExecuteAsync returning Continue");
        return ChatCommandResult.Continue();
    }

    private static void WriteFishEnvironmentNotice() {
        if (!ReviewWorkflowRegistry.IsWorkflowEnabled)
            return;
        if (JccFeatureFlags.SwarmFormationEnabled && !JccFeatureFlags.SwarmFormationShadowEnabled)
            return;
        TerminalHelper.WriteLine($"{TerminalColors.Warning}提示：鱼群环境未启用（SwarmFormation 关闭或处于 shadow），本轮将降级为单条金鱼（agent verification），不并行跑鱼群。{AnsiStyleEnumConstants.Reset}");
    }

    private static async Task<(string GitStatus, string GitDiffNames, string GitLog, string GitDiff)> CollectGitContextAsync(ChatCommandContext context, IFileSystem fs, IGitCommandRunner gitRunner) {
        Diag.WriteLifecycle("[DIAG-SEC-REVIEW] git status --porcelain start");
        var gitStatus = await RunGitCommandAsync($"{GitSubCommand.Status.ToValue()} --porcelain", context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
        Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] git status --porcelain end, len={gitStatus.Length}");

        Diag.WriteLifecycle("[DIAG-SEC-REVIEW] git diff --name-only start");
        var gitDiffNames = await RunGitCommandAsync($"{GitSubCommand.Diff.ToValue()} --name-only", context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
        Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] git diff --name-only end, len={gitDiffNames.Length}");

        Diag.WriteLifecycle("[DIAG-SEC-REVIEW] git log --oneline -10 start");
        var gitLog = await RunGitCommandAsync($"{GitSubCommand.Log.ToValue()} --oneline -10", context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
        Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] git log --oneline -10 end, len={gitLog.Length}");

        Diag.WriteLifecycle("[DIAG-SEC-REVIEW] git diff start");
        var gitDiff = await RunGitCommandAsync(GitSubCommand.Diff.ToValue(), context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
        Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] git diff end, len={gitDiff.Length}");

        if (string.IsNullOrWhiteSpace(gitDiff)) {
            Diag.WriteLifecycle("[DIAG-SEC-REVIEW] git diff --cached start");
            gitDiff = await RunGitCommandAsync($"{GitSubCommand.Diff.ToValue()} --cached", context.CancellationToken, fs, gitRunner).ConfigureAwait(false);
            Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] git diff --cached end, len={gitDiff.Length}");
        }

        return (gitStatus, gitDiffNames, gitLog, gitDiff);
    }

    private static async Task SendReviewPromptAsync(ChatCommandContext context, string prompt) {
        try {
            TerminalHelper.WriteLine($"{TerminalColors.Primary}正在执行安全审查...{AnsiStyleEnumConstants.Reset}");
            Diag.WriteLifecycle("[DIAG-SEC-REVIEW] SendMessageAsync start (LLM call)");
            var result = await context.GetCommandServices().ChatService.SendMessageAsync(prompt, context.CancellationToken).ConfigureAwait(false);
            Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] SendMessageAsync end, resultLen={result.Length}");
            if (ChatCommandBase.IsEmptyResponseFallback(result)) {
                ReviewWorkflowRegistry.Clear(context.SessionId);
                // 与 /insights 对齐：通用兜底不是审查结论，必须告诉用户是模型/网络不可用。
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成安全审查（模型或网络不可用）；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine(result);
            }
        } catch (Exception ex) {
            ReviewWorkflowRegistry.Clear(context.SessionId);
            Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] SendMessageAsync EXCEPTION: {ex.GetType().Name}: {ex.Message}");
            ChatCommandBase.HandleError("安全审查", ex);
        }
    }

    private static bool TryParseFishArguments(string args, out ReviewerMode? explicitMode, out string? error) {
        explicitMode = null;
        error = null;
        if (string.IsNullOrWhiteSpace(args))
            return true;
        var tokens = args.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < tokens.Length; i++) {
            if (tokens[i] == "--fish") {
                if (i + 1 >= tokens.Length) {
                    error = "--fish 缺少取值（需为 3 或 1）";
                    return false;
                }
                i++;
                if (!ReviewSchoolSpec.TryParseFishCount(tokens[i], out var parsed)) {
                    error = $"无效的 --fish 取值: {tokens[i]}（仅支持 3 或 1）";
                    return false;
                }
                explicitMode = parsed;
                continue;
            }
            if (tokens[i].StartsWith("--fish=", StringComparison.Ordinal)) {
                var value = tokens[i]["--fish=".Length..];
                if (!ReviewSchoolSpec.TryParseFishCount(value, out var parsedEq)) {
                    error = $"无效的 --fish 取值: {value}（仅支持 3 或 1）";
                    return false;
                }
                explicitMode = parsedEq;
                continue;
            }
            error = $"未知参数: {tokens[i]}";
            return false;
        }
        return true;
    }

    private static string BuildWorkflowPrompt(
        ChatCommandContext context, ReviewerMode mode, string gitStatus, string diffNames, string gitLog, string gitDiff) {
        ReviewWorkflowRegistry.Start(context.SessionId, ReviewStandard.Security, mode);
        var seed = ReviewSchoolSpec.BuildSeedPrompt(ReviewStandard.Security, mode, "当前分支变更（git status / diff 见下）");
        return seed + "\n\n## 审查材料（只读）\n\nGIT STATUS:\n" + gitStatus +
            "\n\nFILES MODIFIED:\n" + diffNames + "\n\nRECENT COMMITS:\n" + gitLog +
            "\n\nDIFF CONTENT:\n" + TruncateDiff(gitDiff, 30000);
    }

    private static string BuildSecurityReviewPrompt(
        string gitStatus, string diffNames, string gitLog, string gitDiff) {
        return $"""
You are a senior security engineer conducting a focused security review of the changes on this branch.

## Context

GIT STATUS:
{gitStatus}

FILES MODIFIED:
{diffNames}

RECENT COMMITS:
{gitLog}

DIFF CONTENT:
{TruncateDiff(gitDiff, 30000)}
""" + SecurityReviewPromptGuidance;
    }

    private const string SecurityReviewPromptGuidance = """

## Objective

Perform a security-focused code review to identify HIGH-CONFIDENCE security vulnerabilities that could have real exploitation potential.

Only flag vulnerabilities with >80% confidence that are exploitable. Skip theoretical issues, style issues, and low-impact findings.

## Security Categories

1. **Input Validation** - SQL injection, command injection, XXE, template injection, NoSQL injection, path traversal
2. **Authentication & Authorization** - Auth bypass, privilege escalation, session management flaws, JWT vulnerabilities
3. **Crypto & Secrets Management** - Hardcoded keys, weak crypto algorithms, improper key storage, random number issues
4. **Injection & Code Execution** - Deserialization RCE, eval injection, XSS
5. **Data Exposure** - Sensitive data logging, PII handling violations, API endpoint data leakage

## Analysis Methodology

Phase 1 - Repository Context Research:
- Identify existing security frameworks and libraries
- Find established security coding patterns
- Check existing sanitization and validation patterns

Phase 2 - Comparative Analysis:
- Compare new code changes against existing security patterns
- Identify deviations from established security practices
- Flag code introducing new attack surfaces

Phase 3 - Vulnerability Assessment:
- Check security implications of each modified file
- Trace data flow from user input to sensitive operations
- Identify injection points and unsafe deserialization

## Output Format

For each vulnerability found:

# Vuln N: [Category]: `[file:line]`
* Severity: HIGH/MEDIUM/LOW
* Description: ...
* Exploit Scenario: ...
* Recommendation: ...

## Exclusion Rules (Do NOT report)

- DOS/resource exhaustion attacks
- Keys/credentials already on disk and protected
- Rate limiting/service overload
- Theoretical race conditions/timing attacks
- Outdated third-party library vulnerabilities
- Memory safety issues in memory-safe languages
- Test-only files
- Log spoofing
- SSRF where only path is controllable (must control host/protocol)
- Regex injection or ReDoS
- Missing audit logs
- UUID considered unguessable
- Environment variables and CLI flags are trusted values

If no high-confidence vulnerabilities are found, state: "No high-confidence security vulnerabilities identified in the reviewed changes."
""";

    private static string TruncateDiff(string diff, int maxLength) => StringTruncator.Truncate(diff, maxLength, "\n... (diff truncated)", suffixWithinLimit: false);

    private static async Task<string> RunGitCommandAsync(string arguments, CancellationToken cancellationToken, IFileSystem fs, IGitCommandRunner gitRunner) {
        try {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(FeatureFlagCatalog.GetTimeSpan("SecurityReviewCommand.CancelAfterMs"));
            Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] RunGitCommandAsync start: git {arguments}");
            var result = await gitRunner.ExecuteAsync(arguments, DirectoryPath.From(fs.GetCurrentDirectory()), cts.Token).ConfigureAwait(false);
            Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] RunGitCommandAsync end: git {arguments}, exitCode={result.ExitCode}, outputLen={result.Output.Length}");
            return result.Output;
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[DIAG-SEC-REVIEW] RunGitCommandAsync EXCEPTION: git {arguments}, {ex.GetType().Name}: {ex.Message}");
            return string.Empty;
        }
    }
}