namespace JoinCode.ChatCommands;

/// <summary>
/// /review 命令 — 审查 Pull Request 或代码变更
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Review, Description = "审查 Pull Request 或代码变更", Usage = "/review [pr-number]", Category = ChatCommandCategory.Code, ArgumentHint = "[pr-number]", ExposeToMcp = true)]
[ChatCommandArg("pr_number", Type = "string", Description = "Pull Request 编号（可选，默认当前分支）")]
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
            TerminalHelper.WriteLine("示例: /review 123  |  /review（当前分支）");
            return ChatCommandResult.Continue();
        }

        // 非数字参数不能退化成「无 PR 号」模板 —— 否则拼错会直接发起一轮 LLM 审查
        if (!string.IsNullOrEmpty(args) && (!int.TryParse(args, out var prNumber) || prNumber <= 0)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}无效 PR 编号: {args}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        // 无参数时：交互式选择审查方式
        // 对齐 TS: UltrareviewOverageDialog — 审查选项选择
        if (string.IsNullOrEmpty(args) && !Core.Utils.TestEnvironmentDetector.IsNonInteractive && context.TryGetCommandServices()?.ChatService is not null) {
            var dialog = new Dialog("代码审查", "选择审查方式:", ["审查本地变更", "审查 Pull Request", "取消"]);
            var result = await dialog.ShowAsync(context.CancellationToken).ConfigureAwait(false);

            if (result.Cancelled || result.SelectedIndex == 2) {
                TerminalHelper.WriteLine("已取消");
                return ChatCommandResult.Continue();
            }

            var prompt = result.SelectedIndex == 0 ? BuildPrompt(string.Empty) : BuildPrompt("list");
            await RunReviewAsync(context, prompt).ConfigureAwait(false);
            return ChatCommandResult.Continue();
        }

        var reviewPrompt = BuildPrompt(args);
        await RunReviewAsync(context, reviewPrompt).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static async Task RunReviewAsync(ChatCommandContext context, string prompt) {
        try {
            if (context.TryGetCommandServices()?.ChatService is null) {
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
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成审查结论（模型或网络不可用）；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
            } else {
                TerminalHelper.WriteLine(result);
            }
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("审查已取消。");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("审查", ex);
        }
    }

    /// <summary>
    /// 构建 prompt — 对齐 TS review.ts getPromptForCommand
    /// TS 端是纯 prompt 类型，统一模板通过 args 动态插入 PR 号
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