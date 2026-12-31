namespace JoinCode.ChatCommands;

/// <summary>
/// /review 命令 — 审查 Pull Request 或代码变更；审核工作流开启时作为唯一入口启动审核鱼群工作流。
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Review, Description = "审查 Pull Request 或代码变更", Usage = "/review [pr-number] [--fish 3|1] [--stack] [--comment]", Category = ChatCommandCategory.Code, ArgumentHint = "[pr-number] [--fish 3|1] [--stack] [--comment]", ExposeToMcp = true)]
[ChatCommandArg("pr_number", Type = "string", Description = "Pull Request 编号（可选，默认当前分支）")]
[ChatCommandArg("fish", Type = "string", Description = "鱼群规模档位：3（默认，三条金鱼）/ 1（一条金鱼省成本）")]
[ChatCommandArg("stack", Type = "string", Description = "审查整个分支栈：逐层审查并按分支分组（仅本地当前分支）")]
[ChatCommandArg("comment", Type = "string", Description = "把每条发现发到它所属分支的 PR 评论")]
public sealed class ReviewCommand : ChatCommandBase {
    /// <summary>
    /// 异步执行 /review 命令
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /review 123  |  /review（当前分支） |  /review 123 --fish 1（1 条金鱼省成本） |  /review --stack --comment（分支栈逐层审查并发 PR 评论）");
            return ChatCommandResult.Continue();
        }

        if (!TryParseArguments(args, out var scopeArg, out var explicitMode, out var stackRequested, out var commentRequested, out var argError)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{argError}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        // 非数字参数不能退化成「无 PR 号」模板 —— 否则拼错会直接发起一轮 LLM 审查
        if (!string.IsNullOrEmpty(scopeArg) && scopeArg != "list" && (!int.TryParse(scopeArg, out var prNumber) || prNumber <= 0)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}无效 PR 编号: {scopeArg}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        if (stackRequested && !string.IsNullOrEmpty(scopeArg)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}--stack 仅支持本地当前分支，不能与 PR 编号 / list 同时使用。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        // 无参数时：交互式选择审查方式；工作流开启时追加第二问选择成本档位（几成金鱼）
        if (string.IsNullOrEmpty(args) && !Core.Utils.TestEnvironmentDetector.IsNonInteractive && context.TryGetCommandServices()?.ChatService is not null) {
            var dialog = new Dialog("代码审查", "选择审查方式:", ["审查本地变更", "审查 Pull Request", "取消"]);
            var result = await dialog.ShowAsync(context.CancellationToken).ConfigureAwait(false);

            if (result.Cancelled || result.SelectedIndex == 2) {
                TerminalHelper.WriteLine("已取消");
                return ChatCommandResult.Continue();
            }

            var scope = result.SelectedIndex == 0 ? string.Empty : "list";
            var mode = ReviewWorkflowRegistry.IsWorkflowEnabled
                ? await AskFishModeAsync(context).ConfigureAwait(false)
                : ReviewerMode.ThreeFish;
            if (mode is null) {
                TerminalHelper.WriteLine("已取消");
                return ChatCommandResult.Continue();
            }

            WriteFishEnvironmentNotice();
            var interactivePrompt = await BuildPromptForContextAsync(scope, mode.Value, context, stackRequested, commentRequested).ConfigureAwait(false);
            await RunReviewAsync(context, interactivePrompt).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        var resolvedMode = explicitMode ?? ReviewerMode.ThreeFish;
        WriteFishEnvironmentNotice();
        var reviewPrompt = await BuildPromptForContextAsync(scopeArg, resolvedMode, context, stackRequested, commentRequested).ConfigureAwait(false);
        await RunReviewAsync(context, reviewPrompt).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static async Task<ReviewerMode?> AskFishModeAsync(ChatCommandContext context) {
        var dialog = new Dialog("鱼群规模", "选择成本档位:", ["🐟🐟🐟 3 条金鱼（默认，更快更全）", "🐟 1 条金鱼（省成本，单线程审完）"]);
        var result = await dialog.ShowAsync(context.CancellationToken).ConfigureAwait(false);
        if (result.Cancelled)
            return null;
        return result.SelectedIndex == 1 ? ReviewerMode.OneFish : ReviewerMode.ThreeFish;
    }

    private static bool TryParseArguments(string rawArgs, out string scopeArg, out ReviewerMode? explicitMode, out bool stackRequested, out bool commentRequested, out string? error) {
        scopeArg = string.Empty;
        explicitMode = null;
        stackRequested = false;
        commentRequested = false;
        error = null;
        if (string.IsNullOrWhiteSpace(rawArgs))
            return true;

        var tokens = rawArgs.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var positionals = new List<string>();
        for (var i = 0; i < tokens.Length; i++) {
            var token = tokens[i];
            if (token == "--fish") {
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
            if (token.StartsWith("--fish=", StringComparison.Ordinal)) {
                var value = token["--fish=".Length..];
                if (!ReviewSchoolSpec.TryParseFishCount(value, out var parsedEq)) {
                    error = $"无效的 --fish 取值: {value}（仅支持 3 或 1）";
                    return false;
                }
                explicitMode = parsedEq;
                continue;
            }
            if (token == "--stack") {
                stackRequested = true;
                continue;
            }
            if (token == "--comment") {
                commentRequested = true;
                continue;
            }
            positionals.Add(token);
        }
        if (positionals.Count > 1) {
            error = $"未知参数: {string.Join(" ", positionals)}";
            return false;
        }
        if (positionals.Count == 1)
            scopeArg = positionals[0];
        return true;
    }

    private static async Task<string> BuildPromptForContextAsync(string scopeArg, ReviewerMode mode, ChatCommandContext context, bool stackRequested, bool commentRequested) {
        string basePrompt;
        if (!ReviewWorkflowRegistry.IsWorkflowEnabled) {
            basePrompt = BuildPrompt(scopeArg);
        } else {
            ReviewWorkflowRegistry.Start(context.SessionId, ReviewStandard.Code, mode);
            basePrompt = ReviewSchoolSpec.BuildSeedPrompt(ReviewStandard.Code, mode, DescribeScope(scopeArg));
        }

        var instructions = await BuildReviewInstructionsBlockAsync(scopeArg, context).ConfigureAwait(false);
        if (instructions.Length > 0)
            basePrompt = basePrompt + "\n\n" + instructions;
        var stackBlock = await BuildStackBlockAsync(scopeArg, context, stackRequested).ConfigureAwait(false);
        if (stackBlock.Length > 0)
            basePrompt = basePrompt + "\n\n" + stackBlock;
        var commentBlock = BuildCommentBlock(commentRequested);
        return commentBlock.Length == 0 ? basePrompt : basePrompt + "\n\n" + commentBlock;
    }

    /// <summary>
    /// 拼装分支栈审查块（--stack，对齐 Claude Code 2.1.352）：用 <see cref="ReviewStack"/> 解析当前分支的栈层，
    /// 列出每层相对基线的 git diff 命令并要求按分支分组输出；未检测到栈层时提示后按单分支审查。
    /// </summary>
    private static async Task<string> BuildStackBlockAsync(string scopeArg, ChatCommandContext context, bool stackRequested) {
        if (!stackRequested || !JccFeatureFlags.ReviewStackCommentEnabled || !JccFeatureFlags.ReviewStackChainEnabled)
            return string.Empty;
        if (!string.IsNullOrEmpty(scopeArg))
            return string.Empty;

        try {
            var gitRunner = ChatCommandBase.GetOptionalService<IGitCommandRunner>(context);
            var root = context.TryGetCommandServices()?.FileSystem?.GetCurrentDirectory();
            if (gitRunner is null || string.IsNullOrWhiteSpace(root))
                return string.Empty;

            var layers = await ReviewStack.ResolveAsync(gitRunner, DirectoryPath.From(root), context.CancellationToken).ConfigureAwait(false);
            if (layers.Count < 2) {
                TerminalHelper.WriteLine($"{TerminalColors.Muted}未检测到分支栈：当前分支没有更早的本地分支层，按当前分支审查。{AnsiStyleEnumConstants.Reset}");
                return string.Empty;
            }

            Diag.WriteLifecycle($"[REVIEW-STACK] layers={layers.Count} chain={string.Join(">", layers)}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已检测到分支栈：{string.Join(" → ", layers)}{AnsiStyleEnumConstants.Reset}");
            return BuildStackPrompt(layers);
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[REVIEW-STACK] failed: {ex.GetType().Name}: {ex.Message}");
            return string.Empty;
        }
    }

    private static string BuildStackPrompt(IReadOnlyList<string> layers) {
        var sb = new StringBuilder();
        sb.Append("## 分支栈审查（--stack）").Append('\n').Append('\n');
        sb.Append($"检测到分支栈（由浅到深）：{string.Join(" → ", layers)}。逐层审查并把发现按分支分组：").Append('\n');
        for (var i = 1; i < layers.Count; i++) {
            sb.Append('\n').Append($"### 第 {i} 层：{layers[i]}（基于 {layers[i - 1]}）").Append('\n');
            sb.Append($"- 只读运行 `git diff {layers[i - 1]}...{layers[i]}` 获取该层相对基线的改动").Append('\n');
        }
        sb.Append('\n').Append("输出按分支分组：每组以「## 分支 <branch>」为标题；只把该层引入的问题记在它所属的分支下，跨层共有的问题记在最浅引入的那一层。").Append('\n');
        return sb.ToString();
    }

    /// <summary>拼装 PR 评论块（--comment，对齐 Claude Code 2.1.352）：审查结论发出后把每条发现发到它所属分支的 PR。</summary>
    private static string BuildCommentBlock(bool commentRequested) {
        if (!commentRequested || !JccFeatureFlags.ReviewStackCommentEnabled || !JccFeatureFlags.ReviewCommentPostEnabled)
            return string.Empty;
        return """
            ## 评论到 PR（--comment）

            审查出结论后，对每条发现：先用 `gh pr view <branch> --json number,url` 找到该分支对应的 PR（--stack 时用该发现所属层的分支，单分支时用当前分支）；找到就用 `gh api -X POST repos/{owner}/{repo}/pulls/<number>/comments`（行内评论，带 path、line、body）或 `gh pr review <number> --comment --body` 发出去，内容含文件:行、严重度与问题描述。该分支没有 PR 时只在本地输出并说明原因，不要评论。
            """;
    }

    /// <summary>
    /// 收集并拼装 REVIEW.md 审查规则块（对齐 Claude Code 2.1.333/2.1.334）。
    /// 总开关关闭时返回空串，/review 提示词逐字节不变；任何失败 fail-soft 退回空串。
    /// </summary>
    private static async Task<string> BuildReviewInstructionsBlockAsync(string scopeArg, ChatCommandContext context) {
        if (!JccFeatureFlags.ReviewMdInstructionsEnabled)
            return string.Empty;

        try {
            var fs = context.TryGetCommandServices()?.FileSystem;
            if (fs is null)
                return string.Empty;
            var root = fs.GetCurrentDirectory();
            if (string.IsNullOrWhiteSpace(root))
                return string.Empty;

            // 目录级规则只在本地变更审查时收集：PR 号 / list 拿不到文件清单，只收仓库根规则
            IReadOnlyList<string>? changedFiles = null;
            if (!int.TryParse(scopeArg, out _) && scopeArg != "list")
                changedFiles = await ListChangedFilesAsync(context, root).ConfigureAwait(false);

            var result = await ReviewInstructions.CollectAsync(
                fs, root, changedFiles, JccFeatureFlags.ReviewMdBaseEnabled, JccFeatureFlags.ReviewMdNestedEnabled).ConfigureAwait(false);
            if (!result.HasFiles)
                return string.Empty;

            var block = ReviewInstructions.BuildBlock(result);
            Diag.WriteLifecycle($"[REVIEW-MD] loaded={result.Files.Count} files={string.Join(",", result.Files.Select(f => f.RelativeFile))}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已加载 REVIEW.md 审查规则：{string.Join("、", result.Files.Select(f => f.RelativeFile))}{AnsiStyleEnumConstants.Reset}");
            return block;
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[REVIEW-MD] failed: {ex.GetType().Name}: {ex.Message}");
            return string.Empty;
        }
    }

    /// <summary>列出本地变更文件（未提交 + 已暂存 + 未跟踪），供目录级 REVIEW.md 定位。</summary>
    private static async Task<IReadOnlyList<string>> ListChangedFilesAsync(ChatCommandContext context, string cwd) {
        var gitRunner = ChatCommandBase.GetService<IGitCommandRunner>(context);
        if (gitRunner is null)
            return [];

        var changed = new List<string>();
        void Collect(string output) {
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                changed.Add(line);
        }

        try {
            var head = await gitRunner.ExecuteAsync("diff --name-only HEAD", DirectoryPath.From(cwd), context.CancellationToken).ConfigureAwait(false);
            if (head.ExitCode == 0) {
                Collect(head.Output);
            } else {
                Collect((await gitRunner.ExecuteAsync("diff --name-only", DirectoryPath.From(cwd), context.CancellationToken).ConfigureAwait(false)).Output);
                Collect((await gitRunner.ExecuteAsync("diff --cached --name-only", DirectoryPath.From(cwd), context.CancellationToken).ConfigureAwait(false)).Output);
            }
            Collect((await gitRunner.ExecuteAsync("ls-files --others --exclude-standard", DirectoryPath.From(cwd), context.CancellationToken).ConfigureAwait(false)).Output);
            return changed.Distinct(StringComparer.Ordinal).ToList();
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[REVIEW-MD] list-changed failed: {ex.GetType().Name}: {ex.Message}");
            return [];
        }
    }

    private static void WriteFishEnvironmentNotice() {
        if (!ReviewWorkflowRegistry.IsWorkflowEnabled)
            return;
        if (JccFeatureFlags.SwarmFormationEnabled && !JccFeatureFlags.SwarmFormationShadowEnabled)
            return;
        TerminalHelper.WriteLine($"{TerminalColors.Warning}提示：鱼群环境未启用（SwarmFormation 关闭或处于 shadow），本轮将降级为单条金鱼（agent verification），不并行跑鱼群。{AnsiStyleEnumConstants.Reset}");
    }

    private static string DescribeScope(string scopeArg) {
        if (int.TryParse(scopeArg, out var prNumber) && prNumber > 0)
            return $"PR #{prNumber}（先只读运行 gh pr view {prNumber} 与 gh pr diff {prNumber} 获取上下文与 diff）";
        if (scopeArg == "list")
            return "Pull Request（先只读运行 gh pr list 列出开放 PR，再获取目标 PR 的 gh pr view/diff）";
        return "当前分支本地变更（只读运行 git diff 与 git diff --cached 获取改动）";
    }

    private static async Task RunReviewAsync(ChatCommandContext context, string prompt) {
        try {
            if (context.TryGetCommandServices()?.ChatService is null) {
                ReviewWorkflowRegistry.Clear(context.SessionId);
                TerminalHelper.WriteLine("ChatService 不可用，无法执行审查。");
                return;
            }

            TerminalHelper.WriteLine($"{TerminalColors.Primary}正在审查...{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.NewLine();

            // SendMessageStreamAsync 只把 Content 事件 yield 出来，不会自己渲染
            // （TASK231 真机：只打「正在审查...」，模型结论全丢）。这里聚合后一次性输出，
            // 与 /security-review、/insights 的写法保持一致。
            var builder = new StringBuilder();
            await foreach (var chunk in context.GetCommandServices().ChatService.SendMessageStreamAsync(prompt, context.CancellationToken).ConfigureAwait(false)) {
                if (!string.IsNullOrEmpty(chunk))
                    builder.Append(chunk);
            }

            var result = builder.ToString();
            if (ChatCommandBase.IsEmptyResponseFallback(result)) {
                ReviewWorkflowRegistry.Clear(context.SessionId);
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成审查结论（模型或网络不可用）；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine(result);
            }
        } catch (OperationCanceledException) {
            ReviewWorkflowRegistry.Clear(context.SessionId);
            TerminalHelper.WriteLine("审查已取消。");
        } catch (Exception ex) {
            ReviewWorkflowRegistry.Clear(context.SessionId);
            ChatCommandBase.HandleError("审查", ex);
        }
    }

    /// <summary>
    /// 构建 prompt — 对齐 TS review.ts getPromptForCommand（审核工作流关闭时保持旧行为逐字不变）
    /// </summary>
    private static string BuildPrompt(string args) {
        if (!string.IsNullOrEmpty(args) && int.TryParse(args, out _)) {
            // 有 PR 号 — 对齐 TS: 指示 LLM 运行 gh pr view/diff
            return $"""
                You are an expert code reviewer. Follow these steps:

                1. Run `gh pr view {args}` to get PR details
                2. Run `gh pr diff {args}` to get the diff
                3. Analyze the changes and provide a thorough code review that includes:
                   - Overview of what the PR does
                   - Analysis of code quality and style
                   - Specific suggestions for improvements
                   - Any potential issues or risks

                Keep your review concise but thorough. Focus on:
                - Code correctness
                - Following project conventions
                - Performance implications
                - Test coverage
                - Security considerations

                Format your review with clear sections and bullet points.

                PR number: {args}
                """;
        }

        // 无参数 — 对齐 TS: 指示 LLM 运行 gh pr list 列出 PR
        // C# 扩展: 也支持本地变更审查
        return """
            You are an expert code reviewer. Follow these steps:

            1. If no PR number is provided, run `gh pr list` to show open PRs
            2. If a PR number is provided, run `gh pr view <number>` to get PR details
            3. Run `gh pr diff <number>` to get the diff
            4. Analyze the changes and provide a thorough code review that includes:
               - Overview of what the PR does
               - Analysis of code quality and style
               - Specific suggestions for improvements
               - Any potential issues or risks

            Keep your review concise but thorough. Focus on:
            - Code correctness
            - Following project conventions
            - Performance implications
            - Test coverage
            - Security considerations

            Format your review with clear sections and bullet points.
            """;
    }
}