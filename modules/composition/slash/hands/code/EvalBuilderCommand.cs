namespace JoinCode.ChatCommands;

/// <summary>
/// /eval-builder 命令 — 在历史已合并 PR 上评估一条 REVIEW.md 改动能不真的让 /review 审查更好（对齐 Claude Code 2.1.347）。
/// <para>采样历史 PR（gh）→ 拼评测提示词（基线轮 / 候选轮 / 对比报告）→ 调模型；候选规则只写
/// <see cref="ReviewEvalBrief.CandidateFileHint"/>，不改仓库根 REVIEW.md。</para>
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.EvalBuilder, Description = "构建审查评测：在历史 PR 上对比 REVIEW.md 改动前后的 /review 结果", Usage = "/eval-builder [--limit 5]", Category = ChatCommandCategory.Code, ArgumentHint = "[--limit 5]", ExposeToMcp = true)]
[ChatCommandArg("limit", Type = "string", Description = "抽样最近已合并 PR 的数量（默认 5，范围 1-20）")]
public sealed class EvalBuilderCommand : ChatCommandBase {
    private static int DefaultSampleCount => 5;

    private static int MaxSampleCount => 20;

    /// <summary>
    /// 异步执行 /eval-builder 命令
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.Unquote(ChatCommandBase.GetNormalizedArgs(context));
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("在最近已合并的历史 PR 上跑基线审查 → 提出 REVIEW.md 候选改动 → 同批重跑 → 对比报告；--limit N 控制样本数（默认 5，最大 20）");
            return ChatCommandResult.Continue();
        }

        if (!TryParseLimit(args, out var sampleCount, out var argError)) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}{argError}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        if (!JccFeatureFlags.EvalBuilderEnabled) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}/eval-builder 未开启：设置 JCC_EVAL_BUILDER=1 后重试。{AnsiStyleEnumConstants.Reset}");
            return ChatCommandResult.Continue();
        }

        var samples = await CollectSamplesAsync(context, sampleCount).ConfigureAwait(false);
        var baseline = await ReadBaselineAsync(context).ConfigureAwait(false);
        PrepareScratch(context);
        var prompt = ReviewEvalBrief.Build(sampleCount, samples, baseline);
        await RunEvalBuilderAsync(context, prompt).ConfigureAwait(false);
        return ChatCommandResult.Continue();
    }

    private static bool TryParseLimit(string rawArgs, out int sampleCount, out string? error) {
        sampleCount = DefaultSampleCount;
        error = null;
        if (string.IsNullOrWhiteSpace(rawArgs))
            return true;

        var tokens = rawArgs.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < tokens.Length; i++) {
            var token = tokens[i];
            string rawValue;
            if (token == "--limit") {
                if (i + 1 >= tokens.Length) {
                    error = "--limit 缺少取值（需为 1-20 的整数）";
                    return false;
                }
                rawValue = tokens[++i];
            } else if (token.StartsWith("--limit=", StringComparison.Ordinal)) {
                rawValue = token["--limit=".Length..];
            } else {
                error = $"未知参数: {token}";
                return false;
            }
            if (!int.TryParse(rawValue, out var parsed) || parsed < 1 || parsed > MaxSampleCount) {
                error = $"无效的 --limit 取值: {rawValue}（需为 1-20 的整数）";
                return false;
            }
            sampleCount = parsed;
        }
        return true;
    }

    /// <summary>用 gh 采样最近已合并的历史 PR；gh 缺失 / 失败 / 子开关关闭时返回空列表（提示词改为让模型自行取样本）。</summary>
    private static async Task<IReadOnlyList<string>> CollectSamplesAsync(ChatCommandContext context, int sampleCount) {
        if (!JccFeatureFlags.EvalBuilderHistoryEnabled)
            return [];
        try {
            var gh = ChatCommandBase.GetOptionalService<IGitHubCommandRunner>(context);
            if (gh is null) {
                TerminalHelper.WriteLine($"{TerminalColors.Muted}未找到 GitHub 命令执行器，跳过历史 PR 采样。{AnsiStyleEnumConstants.Reset}");
                return [];
            }
            var listed = await gh.ListPrsAsync(null, "merged", sampleCount, context.CancellationToken).ConfigureAwait(false);
            if (!listed.Success || listed.Items.Count == 0) {
                TerminalHelper.WriteLine($"{TerminalColors.Muted}未取到历史 PR 样本（gh 不可用或未登录）；提示词将让模型自行运行 gh pr list。{AnsiStyleEnumConstants.Reset}");
                return [];
            }
            var samples = new List<string>();
            foreach (var item in listed.Items.Take(sampleCount))
                samples.Add($"#{item.Number} {item.Title}（branch: {item.Branch}）");
            Diag.WriteLifecycle($"[EVAL-BUILDER] samples={samples.Count}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已采样 {samples.Count} 个已合并 PR：{string.Join("、", samples.Select(s => s.Split(' ')[0]))}{AnsiStyleEnumConstants.Reset}");
            return samples;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLifecycle($"[EVAL-BUILDER] samples failed: {ex.GetType().Name}: {ex.Message}");
            return [];
        }
    }

    /// <summary>读取仓库根 REVIEW.md 作为基线正文；子开关关闭 / 无文件 / IO 失败返回 null。</summary>
    private static async Task<string?> ReadBaselineAsync(ChatCommandContext context) {
        if (!JccFeatureFlags.EvalBuilderBaselineEnabled)
            return null;
        try {
            var fs = context.TryGetCommandServices()?.FileSystem;
            var cwd = fs?.GetCurrentDirectory();
            if (fs is null || string.IsNullOrWhiteSpace(cwd))
                return null;
            var rulesFile = System.IO.Path.Combine(cwd, ReviewInstructions.ReviewRulesFileName);
            if (!fs.FileExists(rulesFile))
                return null;
            var content = await fs.ReadAllTextAsync(rulesFile, context.CancellationToken).ConfigureAwait(false);
            Diag.WriteLifecycle($"[EVAL-BUILDER] baseline chars={content.Length}");
            TerminalHelper.WriteLine($"{TerminalColors.Muted}已载入仓库根 REVIEW.md 作为基线（{content.Length} 字符）。{AnsiStyleEnumConstants.Reset}");
            return content;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            Diag.WriteLifecycle($"[EVAL-BUILDER] baseline failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    /// <summary>确保候选规则落盘目录存在（.jcc/eval-builder/）。</summary>
    private static void PrepareScratch(ChatCommandContext context) {
        try {
            var fs = context.TryGetCommandServices()?.FileSystem;
            var cwd = fs?.GetCurrentDirectory();
            if (fs is null || string.IsNullOrWhiteSpace(cwd))
                return;
            fs.CreateDirectory(System.IO.Path.Combine(cwd, ".jcc", "eval-builder"));
        } catch (Exception ex) {
            Diag.WriteLifecycle($"[EVAL-BUILDER] scratch failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static async Task RunEvalBuilderAsync(ChatCommandContext context, string prompt) {
        try {
            if (context.TryGetCommandServices()?.ChatService is null) {
                TerminalHelper.WriteLine("ChatService 不可用，无法执行评测构建。");
                return;
            }

            TerminalHelper.WriteLine($"{TerminalColors.Primary}正在构建审查评测...{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.NewLine();

            var builder = new StringBuilder();
            await foreach (var chunk in context.GetCommandServices().ChatService.SendMessageStreamAsync(prompt, context.CancellationToken).ConfigureAwait(false)) {
                if (!string.IsNullOrEmpty(chunk))
                    builder.Append(chunk);
            }

            var result = builder.ToString();
            if (ChatCommandBase.IsEmptyResponseFallback(result))
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未生成评测结论（模型或网络不可用）；请用 /status 检查模型与凭据后重试{AnsiStyleEnumConstants.Reset}");
            else
                TerminalHelper.WriteLine(result);
        } catch (OperationCanceledException) {
            TerminalHelper.WriteLine("评测构建已取消。");
        } catch (Exception ex) {
            ChatCommandBase.HandleError("评测构建", ex);
        }
    }
}
