


namespace McpToolDispatch;

/// <summary>
/// 技能执行工具处理器 - 提供技能执行和列表功能
/// 参考 TS 原版的SkillTool实现：单工具统一入口，skill名称+可选args
/// </summary>
[McpToolDispatch(ToolCategory.Skill)]
public class SkillToolHandlers {
    private readonly IServiceProvider _serviceProvider;
    private readonly IAgentService? _agentService;
    private readonly ArgumentSubstitutor _argumentSubstitutor = new();
    private readonly ILogger<SkillToolHandlers>? _logger;
    private ISkillService? _skillService;

    /// <summary>懒解析 ISkillService — 首次调用技能工具时才构造，避免 IToolRegistry 解析链提前触发</summary>
    private ISkillService SkillService => _skillService ??= _serviceProvider.GetRequiredService<ISkillService>();

    /// <summary>
    /// 初始化 <see cref="SkillToolHandlers"/> 实例
    /// </summary>
    /// <param name="serviceProvider">DI 服务提供者（懒解析 ISkillService）</param>
    /// <param name="agentService">智能体服务（可选，用于 fork 模式执行）</param>
    /// <param name="logger">日志记录器（可选）</param>
    public SkillToolHandlers(IServiceProvider serviceProvider, IAgentService? agentService = null, ILogger<SkillToolHandlers>? logger = null) {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _agentService = agentService;
        _logger = logger;
    }

    /// <summary>
    /// 技能工具 - 统一入口（与TS对齐）
    /// LLM 通过 skill 名称调用技能，args 为可选参数
    /// </summary>
    [McpTool(SkillToolNameEnumConstants.Skill, "Execute a specified skill. Pass skill name (e.g., commit, review-pr, pdf) and optional arguments", "skill")]
    public async Task<ToolResult> SkillAsync(
        [McpToolParameter("Skill name, e.g., commit, review-pr, pdf")] string skill,
        [McpToolParameter("Skill arguments, optional", Required = false)] string? args = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(skill)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SkillNameCannotBeEmpty)).Build();
        }

        var skillName = skill.TrimStart('/');

        if (!SkillService.SkillExists(skillName)) {
            return ToolResultBuilder.Error().WithText(await BuildSkillNotFoundMessageAsync(skillName, cancellationToken).ConfigureAwait(false)).Build();
        }

        // 获取技能定义 — 在执行前检查执行模式
        var skillDef = await SkillService.GetSkillAsync(skillName, cancellationToken).ConfigureAwait(false);
        skillDef = await ApplyPreSkillShellCommandHookAsync(skillName, skillDef, cancellationToken).ConfigureAwait(false);

        // 参数权限验证 — 对齐 TS SkillTool.validateInput + checkPermissions
        var validation = ValidateSkillInvocation(skillName, skillDef);
        if (!validation.IsValid) {
            return ToolResultBuilder.Error().WithText(validation.Message ?? "Validation failed").Build();
        }

        // fork 模式 — 对齐 TS SkillTool.executeForkedSkill
        // 在独立子智能体中执行技能，不修改当前会话上下文
        if (skillDef is not null && skillDef.Context == SkillExecutionMode.Fork && _agentService is not null) {
            return await ExecuteForkedSkillAsync(skillName, skillDef, args, cancellationToken).ConfigureAwait(false);
        }

        // inline 模式 — 对齐 TS SkillTool.call() inline 模式
        // TS 行为: 返回 newMessages 将技能 prompt 注入对话流，LLM 自行执行
        // C# 行为: 通过 ToolResult.InjectedMessages 注入技能 prompt 作为 user message
        if (skillDef is not null && skillDef.Context == SkillExecutionMode.Inline) {
            return ExecuteInlineSkill(skillName, skillDef, args);
        }

        // 非 inline/fork 模式（fallback）— 程序化执行步骤
        var parameters = ParseSkillParameters(args);

        var ctx = new ExecutionContext(cancellationToken);
        var result = await SkillService.ExecuteAsync(skillName, parameters, ctx).ConfigureAwait(false);
        return FormatSkillExecutionResult(result);
    }

    /// <summary>技能加载前派发 PreSkillShellCommand hook — 命中时按需剥离被拒的内联 Shell 命令（align Claude Code 2.1.332）。</summary>
    private async Task<SkillDefinition?> ApplyPreSkillShellCommandHookAsync(string skillName, SkillDefinition? skillDef, CancellationToken cancellationToken) {
        if (skillDef is null || !JccFeatureFlags.PreSkillInlineHookEnabled) return skillDef;
        var manager = _serviceProvider.GetService<IPreSkillShellCommandHookManager>();
        if (manager is null) return skillDef;
        var steps = new List<SkillStep>();
        var changed = false;
        foreach (var step in skillDef.Steps) {
            if (string.IsNullOrEmpty(step.Prompt)) { steps.Add(step); continue; }
            var decision = await manager.CheckAsync(skillName, step.Prompt, cancellationToken).ConfigureAwait(false);
            if (decision.Refused.Count == 0 && string.IsNullOrEmpty(decision.Message)) { steps.Add(step); continue; }
            changed = true;
            steps.Add(string.IsNullOrEmpty(decision.Message) ? step : CloneStepWithPrompt(step, PreSkillShellCommandHookDispatcher.ResolveContent(step.Prompt, decision)));
            if (!string.IsNullOrEmpty(decision.Message))
                _logger?.LogInformation("[PRESKILL-HOOK] {SkillName}: {Message} refused={Count}", skillName, decision.Message, decision.Refused.Count);
        }
        return changed ? skillDef with { Steps = steps } : skillDef;
    }

    private static SkillStep CloneStepWithPrompt(SkillStep step, string prompt) => new() {
        Id = step.Id,
        Type = step.Type,
        Description = step.Description,
        Tool = step.Tool,
        ToolArguments = step.ToolArguments,
        Prompt = prompt,
        Condition = step.Condition,
        Loop = step.Loop,
        Next = step.Next,
        OnError = step.OnError,
        Branches = step.Branches,
        TimeoutSeconds = step.TimeoutSeconds,
        Retry = step.Retry
    };

    private Dictionary<string, JsonElement>? ParseSkillParameters(string? args) {
        if (string.IsNullOrEmpty(args)) return null;

        var parameters = LlmJsonHelper.Deserialize(args, ContractsJsonContext.Default.DictionaryStringJsonElement, out var repairHint, _logger);
        if (parameters is null) {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(args, McpToolDispatchJsonContext.Default.String));
            return new Dictionary<string, JsonElement> {
                ["args"] = doc.RootElement.Clone()
            };
        }

        if (!string.IsNullOrEmpty(repairHint)) {
            _logger?.LogDebug("[Skill] args JSON 已修复: {RepairHint}", repairHint);
        }
        return parameters;
    }

    private static ToolResult FormatSkillExecutionResult(SkillResult result) {
        var response = new StringBuilder(256);
        response.AppendLine($"<skill_result skill=\"{XmlTag.EscapeAttribute(result.SkillName)}\" success=\"{(result.Success ? "true" : "false")}\">");
        response.AppendLine(L.T(StringKey.LabelSkill, result.SkillName));

        if (result.DurationMs.HasValue) {
            response.AppendLine(L.T(StringKey.LabelExecutionTime, result.DurationMs.Value));
        }

        response.AppendLine();

        if (result.Success) {
            if (!string.IsNullOrEmpty(result.Output)) {
                response.AppendLine(L.T(StringKey.LabelOutput));
                response.AppendLine(result.Output);
            } else {
                response.AppendLine(L.T(StringKey.SkillExecutionSuccessNoOutput));
            }

            response.AppendLine("</skill_result>");
            return ToolResultBuilder.Success().WithText(response.ToString()).Build();
        }

        response.AppendLine($"{L.T(StringKey.LabelError)} {result.ErrorMessage ?? L.T(StringKey.SkillExecutionFailed)}");
        response.AppendLine("</skill_result>");
        return ToolResultBuilder.Error().WithText(response.ToString()).Build();
    }

    /// <summary>
    /// inline 模式执行技能 — 对齐 TS SkillTool.call() inline 模式
    /// 将技能 prompt 作为 InjectedMessages 注入对话流，LLM 自行执行
    /// 同时设置 ContextModifier（allowedTools/model/effort）
    /// </summary>
    private ToolResult ExecuteInlineSkill(string skillName, SkillDefinition skillDef, string? args) {
        // 构建技能完整 prompt — 对齐 TS getPromptForCommand
        var skillContent = BuildSkillPromptContent(skillDef, args);

        var toolResult = ToolResultBuilder.Success()
            .WithText($"Skill '{skillName}' loaded. The skill instructions have been injected into the conversation.")
            .Build();

        // 注入技能 prompt 作为 user message — 对齐 TS newMessages
        toolResult.InjectedMessages = new List<ApiMessage>
        {
            new(MessageRole.User, skillContent)
        };

        // 设置 contextModifier — 对齐 TS SkillTool.call() 的 contextModifier
        if (skillDef.AllowedTools.Count > 0 || skillDef.Model is not null || skillDef.Effort is not null) {
            toolResult.ContextModifier = ctx => ctx.ApplySkillModifier(skillDef);
        }

        return toolResult;
    }

    /// <summary>
    /// 执行技能
    /// </summary>
    [McpTool(SkillToolNameEnumConstants.SkillExecute, "Execute a specified skill with name and parameters", "skill")]
    public async Task<ToolResult> SkillExecuteAsync(
        [McpToolParameter("Skill name")] string skill_name,
        [McpToolParameter("Skill parameters (JSON object), optional", Required = false)] Dictionary<string, JsonElement>? parameters = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(skill_name)) {
            return ToolResultBuilder.Error().WithText(L.T(StringKey.SkillNameCannotBeEmpty)).Build();
        }

        if (!SkillService.SkillExists(skill_name)) {
            return ToolResultBuilder.Error().WithText(await BuildSkillNotFoundMessageAsync(skill_name, cancellationToken).ConfigureAwait(false)).Build();
        }

        var ctx = new ExecutionContext(cancellationToken);
        var result = await SkillService.ExecuteAsync(skill_name, parameters, ctx).ConfigureAwait(false);
        return FormatSkillExecutionResult(result);
    }

    /// <summary>
    /// 列出所有可用技能（默认分页与筛选；分页开关关闭时回退全量输出）
    /// </summary>
    [McpTool(SkillToolNameEnumConstants.SkillList, "List available skills with paging and optional search/tag filter", "skill")]
    public async Task<ToolResult> SkillListAsync(
        [McpToolParameter("Search keyword matched against name, description and tags, optional", Required = false)] string? search = null,
        [McpToolParameter("Tag filter (exact match, comma-separated for AND), optional", Required = false)] string? tag = null,
        [McpToolParameter("Page number (1-based), optional, default 1", Required = false)] int? page = null,
        [McpToolParameter("Page size (1-200), optional; default 50 (MCP tool) / 20 (CLI tool)", Required = false)] int? page_size = null,
        CancellationToken cancellationToken = default) {
        var skills = await SkillService.GetAvailableSkillsAsync(cancellationToken).ConfigureAwait(false);
        if (!JccFeatureFlags.SkillListingPagingEnabled) {
            return ToolResultBuilder.Success().WithText(BuildLegacySkillListText(skills)).Build();
        }
        return BuildPagedSkillListResult(skills, search, tag, page, page_size);
    }

    private static string BuildLegacySkillListText(IReadOnlyList<SkillDefinition> skills) {
        var response = new StringBuilder(512);
        response.AppendLine(L.T(StringKey.AvailableSkills, skills.Count));
        if (skills.Count == 0) {
            response.AppendLine(L.T(StringKey.NoAvailableSkills));
            return response.ToString();
        }

        // 按标签分组（使用第一个标签作为分类）
        var groupedSkills = skills
            .GroupBy(s => s.Tags.FirstOrDefault() ?? L.T(StringKey.Uncategorized))
            .OrderBy(g => g.Key);
        foreach (var group in groupedSkills) {
            response.AppendLine();
            response.AppendLine($"[{group.Key}]");
            foreach (var skill in group.OrderBy(s => s.Name)) {
                response.AppendLine($"  {skill.Name} - {skill.Description}");
                AppendSkillParameters(response, skill);
            }
        }
        return response.ToString();
    }

    private static ToolResult BuildPagedSkillListResult(IReadOnlyList<SkillDefinition> skills, string? search, string? tag, int? page, int? pageSize) {
        var requestedPage = page ?? 1;
        if (requestedPage < 1) {
            return ErrorText($"页码必须是正整数: {requestedPage}。合法范围 page >= 1");
        }
        var resolvedPageSize = pageSize ?? SkillPager.ToolDefaultPageSize;
        if (!SkillPager.IsValidPageSize(resolvedPageSize)) {
            return ErrorText($"每页条数必须是 1-{SkillPager.MaxPageSize} 的整数: {resolvedPageSize}。用法: page_size 取 1-{SkillPager.MaxPageSize}");
        }
        var wantedTags = ParseTagTokens(tag);
        if (!TryApplyTagFilter(skills, wantedTags, out var tagged, out var tagError)) {
            return ErrorText(tagError);
        }
        var matched = tagged;
        if (!string.IsNullOrWhiteSpace(search)) {
            matched = [.. matched.Where(s => SkillTagVocabulary.MatchesSearch(SkillTagVocabulary.BuildSkillSearchText(s), search))];
        }
        if (matched.Count == 0) {
            return BuildNoSkillMatchResult(search, wantedTags);
        }
        var ordered = OrderSkillsForListing(matched);
        var pageResult = SkillPager.Slice(ordered, requestedPage, resolvedPageSize);
        if (requestedPage > pageResult.TotalPages) {
            return ErrorText($"页码超出范围: {requestedPage}（共 {pageResult.TotalPages} 页，共 {pageResult.TotalCount} 个技能，每页 {resolvedPageSize} 条）。可请求 page=1..{pageResult.TotalPages}");
        }
        return ToolResultBuilder.Success().WithText(BuildPagedSkillListText(skills, pageResult, search, wantedTags)).Build();
    }

    private static ToolResult ErrorText(string message) => ToolResultBuilder.Error().WithText(message).Build();

    private static IReadOnlyList<string> ParseTagTokens(string? tag) {
        if (string.IsNullOrWhiteSpace(tag)) return Array.Empty<string>();
        return SkillTagVocabulary.NormalizeTags(tag.Split(',', ';', ' ', '\t'));
    }

    private static bool TryApplyTagFilter(IReadOnlyList<SkillDefinition> skills, IReadOnlyList<string> wantedTags, out IReadOnlyList<SkillDefinition> filtered, out string error) {
        filtered = skills;
        error = string.Empty;
        if (wantedTags.Count == 0) return true;

        var vocabulary = SkillTagVocabulary.Build(skills).Select(v => v.Tag).ToList();
        var missing = wantedTags.Where(t => !vocabulary.Contains(t, StringComparer.Ordinal)).ToList();
        if (missing.Count == 0) {
            filtered = SkillTagVocabulary.Filter(skills, wantedTags);
            return true;
        }
        error = BuildUnknownTagsMessage(missing, vocabulary);
        return false;
    }

    private static string BuildUnknownTagsMessage(IReadOnlyList<string> missing, IReadOnlyList<string> vocabulary) {
        var sb = new StringBuilder($"未知标签: {string.Join("、", missing)}");
        if (JccFeatureFlags.SkillCatalogSuggestionsEnabled) {
            foreach (var item in missing) {
                var suggestions = SkillTagVocabulary.Suggest(item, vocabulary, max: 3);
                if (suggestions.Count > 0) {
                    sb.Append('\n').Append($"你是不是要找: {string.Join("、", suggestions)}");
                }
            }
        }
        sb.Append('\n').Append($"可用标签: {string.Join("、", vocabulary.Take(30))}{(vocabulary.Count > 30 ? "…" : string.Empty)}");
        sb.Append('\n').Append("去掉 tag 参数可列出全部技能。");
        return sb.ToString();
    }

    private static ToolResult BuildNoSkillMatchResult(string? search, IReadOnlyList<string> wantedTags) {
        var parts = new List<string>();
        if (wantedTags.Count > 0) parts.Add($"标签 {string.Join(" + ", wantedTags)}");
        if (!string.IsNullOrWhiteSpace(search)) parts.Add($"搜索「{search}」");
        var sb = new StringBuilder($"没有找到匹配的技能: {string.Join("，", parts)}");
        sb.Append('\n').Append("可去掉筛选条件重试；标签词表可运行 /skills --tags 查看。");
        return ErrorText(sb.ToString());
    }

    private static string GroupLabel(SkillDefinition skill)
        => skill.Tags.Count > 0 ? skill.Tags[0] : L.T(StringKey.Uncategorized);

    private static List<SkillDefinition> OrderSkillsForListing(IReadOnlyList<SkillDefinition> skills) => [.. skills
        .OrderBy(GroupLabel, StringComparer.OrdinalIgnoreCase)
        .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)];

    private static string BuildPagedSkillListText(IReadOnlyList<SkillDefinition> allSkills, SkillPage<SkillDefinition> page, string? search, IReadOnlyList<string> wantedTags) {
        var sb = new StringBuilder(512);
        sb.AppendLine(L.T(StringKey.AvailableSkills, page.TotalCount));
        sb.AppendLine($"第 {page.Page}/{page.TotalPages} 页（每页 {page.PageSize} 条）");
        if (!string.IsNullOrWhiteSpace(search)) sb.AppendLine($"搜索: {search}");
        if (wantedTags.Count > 0) sb.AppendLine($"标签: {string.Join(" + ", wantedTags)}");
        AppendSkillGroups(sb, page.Items);
        AppendPagingFooter(sb, page);
        if (JccFeatureFlags.SkillCatalogEnabled && JccFeatureFlags.SkillTagDiscoveryEnabled) {
            foreach (var line in SkillTagVocabulary.BuildGuidanceLines(allSkills)) {
                sb.AppendLine(line);
            }
        }
        return sb.ToString();
    }

    private static void AppendSkillGroups(StringBuilder sb, IReadOnlyList<SkillDefinition> pageItems) {
        string? currentGroup = null;
        foreach (var skill in pageItems) {
            var group = GroupLabel(skill);
            if (!string.Equals(currentGroup, group, StringComparison.Ordinal)) {
                sb.AppendLine();
                sb.AppendLine($"[{group}]");
                currentGroup = group;
            }
            sb.AppendLine($"  {skill.Name} - {skill.Description}");
            if (skill.Tags.Count > 0) sb.AppendLine($"    {L.T(StringKey.LabelTags, string.Join(", ", skill.Tags))}");
            AppendSkillParameters(sb, skill);
        }
    }

    private static void AppendSkillParameters(StringBuilder sb, SkillDefinition skill) {
        if (skill.Parameters.Count == 0) return;
        var paramDesc = string.Join(", ", skill.Parameters.Select(p => $"{p.Key}{(p.Value.Required ? "*" : "")}"));
        sb.AppendLine($"    {L.T(StringKey.LabelParameters, paramDesc)}");
    }

    private static void AppendPagingFooter(StringBuilder sb, SkillPage<SkillDefinition> page) {
        if (page.HasNext) {
            sb.AppendLine();
            sb.AppendLine($"下一页: 调用 skill_list 时传 page={page.Page + 1}，page_size={page.PageSize}（共 {page.TotalPages} 页）");
        }
        if (page.HasPrevious) {
            sb.AppendLine($"上一页: 调用 skill_list 时传 page={page.Page - 1}，page_size={page.PageSize}");
        }
        sb.AppendLine("筛选: 可传 search（匹配名称/描述/标签）或 tag（逗号分隔为 AND），再按 page 翻页。");
    }

    /// <summary>
    /// fork 模式执行技能 — 对齐 TS SkillTool.executeForkedSkill
    /// 在独立子智能体中执行技能，不修改当前会话上下文
    /// 适用于自包含的、不需要中间用户交互的 skill
    /// 使用 RunAgentStreamAsync 流式消费子智能体输出，对齐 TS for await (const message of runAgent(...))
    /// </summary>
    private async Task<ToolResult> ExecuteForkedSkillAsync(
        string skillName,
        SkillDefinition skillDef,
        string? args,
        CancellationToken cancellationToken) {
        // 构建技能完整 prompt — 对齐 TS prepareForkedCommandContext
        var skillContent = BuildSkillPromptContent(skillDef, args);
        var spawnOptions = BuildForkSpawnOptions(skillName, skillDef, skillContent);
        try {
            var (responseBuilder, progressMessages, agentId, hasError, errorMessage) =
                await ConsumeForkedSkillStreamAsync(spawnOptions, cancellationToken).ConfigureAwait(false);
            return BuildForkedSkillResult(skillName, responseBuilder, progressMessages, agentId, hasError, errorMessage);
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            return ToolExceptionDiagnosticHelper.BuildErrorResult("skill_fork", ex, null, "skillName", skillName);
        }
    }

    private static AgentSpawnOptions BuildForkSpawnOptions(string skillName, SkillDefinition skillDef, string skillContent) {
        // 创建子智能体 — 对齐 TS runAgent
        return new AgentSpawnOptions {
            Description = $"Skill: {skillName}",
            Prompt = skillContent,
            RunInBackground = false,
            IsolationMode = skillDef.Isolation,
            Model = skillDef.Model,
            Name = $"skill-{skillName}",
            Role = AgentRole.Executor,
            Variant = !string.IsNullOrEmpty(skillDef.Agent) ? ExecutorVariantExtensions.FromValue(skillDef.Agent) : null,
            AllowedTools = skillDef.AllowedTools.Count > 0 ? skillDef.AllowedTools : null,
            Effort = skillDef.Effort,
        };
    }

    private async Task<(StringBuilder ResponseBuilder, List<SkillProgressMessage> ProgressMessages, AgentId? AgentId, bool HasError, string? ErrorMessage)> ConsumeForkedSkillStreamAsync(
        AgentSpawnOptions spawnOptions, CancellationToken cancellationToken) {
        // 对齐 TS: for await (const message of runAgent(...))
        // 使用 RunAgentStreamAsync 流式消费子智能体输出
        // TS 仅在消息包含 tool_use/tool_result 时调用 onProgress
        var responseBuilder = new StringBuilder(256);
        var progressMessages = new List<SkillProgressMessage>();
        AgentId? agentId = null;
        var hasError = false;
        string? errorMessage = null;

        await foreach (var chunk in (_agentService ?? throw new InvalidOperationException("AgentService is not available")).RunAgentStreamAsync(spawnOptions, cancellationToken).ConfigureAwait(false)) {
            agentId ??= chunk.AgentId;
            switch (chunk.Type) {
                case JoinCode.Abstractions.Models.Agent.AgentStreamChunkType.ToolCallStart:
                    progressMessages.Add(new SkillProgressMessage {
                        Type = SkillProgressType.ToolCallStart,
                        ToolName = chunk.ToolName,
                        ToolCallNumber = chunk.ToolCallNumber,
                    });
                    break;
                case JoinCode.Abstractions.Models.Agent.AgentStreamChunkType.ToolCallEnd:
                    progressMessages.Add(new SkillProgressMessage {
                        Type = SkillProgressType.ToolCallEnd,
                        ToolName = chunk.ToolName,
                        ToolCallNumber = chunk.ToolCallNumber,
                        ToolSucceeded = chunk.ToolResult is null || !chunk.ToolResult.IsError,
                    });
                    break;
                case JoinCode.Abstractions.Models.Agent.AgentStreamChunkType.Content when chunk.Content is not null:
                    responseBuilder.Append(chunk.Content);
                    break;
                case JoinCode.Abstractions.Models.Agent.AgentStreamChunkType.Error:
                    hasError = true;
                    errorMessage = chunk.Content;
                    break;
            }
        }
        return (responseBuilder, progressMessages, agentId, hasError, errorMessage);
    }

    private static ToolResult BuildForkedSkillResult(
        string skillName, StringBuilder responseBuilder, List<SkillProgressMessage> progressMessages,
        AgentId? agentId, bool hasError, string? errorMessage) {
        var resultBuilder = new StringBuilder(256);
        resultBuilder.AppendLine($"Skill \"{skillName}\" completed (forked execution).");
        if (agentId is not null) resultBuilder.AppendLine($"Agent ID: {agentId}");
        if (hasError) {
            resultBuilder.AppendLine();
            resultBuilder.AppendLine($"Error: {errorMessage ?? "Unknown error"}");
            return ToolResultBuilder.Error().WithText(resultBuilder.ToString()).Build();
        }
        var output = responseBuilder.ToString();
        if (!string.IsNullOrEmpty(output)) {
            resultBuilder.AppendLine();
            resultBuilder.AppendLine("Result:");
            resultBuilder.AppendLine(XmlTag.Wrap("skill_result", $"\n{output.TrimEnd()}\n",
                ("skill", skillName), ("mode", "fork")));
        }
        var toolResult = ToolResultBuilder.Success().WithText(resultBuilder.ToString()).Build();
        // 对齐 TS: onProgress 进度消息传递给 UI
        if (progressMessages.Count > 0) toolResult.SkillProgressMessages = progressMessages;
        return toolResult;
    }

    /// <summary>
    /// 构建技能完整 prompt 内容 — 对齐 TS command.getPromptForCommand(args, context)
    /// TS 返回完整 SKILL.md body（含变量替换），C# 从 ContentTemplate 或 Steps 构建
    /// </summary>
    private string BuildSkillPromptContent(SkillDefinition skillDef, string? args) {
        var promptBuilder = new StringBuilder(1024);
        string? baseDir = null;

        // 对齐 TS: Base directory 注入 — "Base directory for this skill: {baseDir}"
        if (skillDef.SourcePath is not null) {
            baseDir = System.IO.Path.GetDirectoryName(skillDef.SourcePath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(baseDir)) {
                promptBuilder.AppendLine($"Base directory for this skill: {baseDir}");
                promptBuilder.AppendLine();
            }
        }

        // 优先使用 ContentTemplate — 对齐 TS getPromptForCommand 返回的完整 body
        if (!string.IsNullOrWhiteSpace(skillDef.ContentTemplate)) {
            var content = _argumentSubstitutor.Substitute(
                skillDef.ContentTemplate, args,
                skillDirectory: skillDef.SourcePath is not null
                    ? System.IO.Path.GetDirectoryName(skillDef.SourcePath)
                    : null,
                sessionId: null,
                appendIfNoPlaceholder: true);
            promptBuilder.Append(content);
        } else {
            // fallback: 从 Steps 构建 prompt — 对齐 TS 技能的 step-by-step 指令
            promptBuilder.AppendLine($"# Skill: {skillDef.Name}");
            if (!string.IsNullOrWhiteSpace(skillDef.Description)) {
                promptBuilder.AppendLine();
                promptBuilder.AppendLine(skillDef.Description);
            }

            if (!string.IsNullOrWhiteSpace(args)) {
                promptBuilder.AppendLine();
                promptBuilder.AppendLine($"Arguments: {args}");
            }

            if (skillDef.Steps.Count > 0) {
                promptBuilder.AppendLine();
                promptBuilder.AppendLine("## Instructions");
                foreach (var step in skillDef.Steps) {
                    AppendStepPrompt(promptBuilder, skillDef, step, args);
                }
            }
        }

        return XmlTag.Wrap("skill", $"\n{promptBuilder.ToString().TrimEnd()}\n",
            ("name", skillDef.Name),
            ("source", baseDir ?? skillDef.SourcePath?.Replace('\\', '/')));
    }

    /// <summary>
    /// 追加单个步骤的 prompt 内容到 promptBuilder — 优先用 Prompt(变量替换),fallback 用 Description
    /// </summary>
    private void AppendStepPrompt(StringBuilder promptBuilder, SkillDefinition skillDef, SkillStep step, string? args) {
        if (!string.IsNullOrWhiteSpace(step.Prompt)) {
            var substitutedPrompt = _argumentSubstitutor.Substitute(
                step.Prompt, args,
                skillDirectory: skillDef.SourcePath is not null
                    ? System.IO.Path.GetDirectoryName(skillDef.SourcePath)
                    : null,
                sessionId: null,
                appendIfNoPlaceholder: false);
            promptBuilder.AppendLine(substitutedPrompt);
        } else if (!string.IsNullOrWhiteSpace(step.Description)) {
            promptBuilder.AppendLine($"- {step.Description}");
        }
    }

    /// <summary>
    /// 验证技能调用权限 — 对齐 TS SkillTool.validateInput + checkPermissions
    /// 检查顺序: disableModelInvocation → 安全属性白名单
    /// </summary>
    private static ValidationResult ValidateSkillInvocation(string skillName, SkillDefinition? skillDef) {
        if (skillDef is null) {
            return ValidationResult.Valid();
        }

        if (skillDef.DisableModelInvocation) {
            return ValidationResult.Invalid(
                $"Skill '{skillName}' cannot be used with the skill tool due to disable-model-invocation flag");
        }

        return ValidationResult.Valid();
    }

    /// <summary>
    /// 未知技能报错 — 报错先浮顶：首行是错误本身，下一行给相近技能建议与总入口提示，
    /// 避免模型只看到「技能不存在」后盲目重试或改用命令行。
    /// </summary>
    private async Task<string> BuildSkillNotFoundMessageAsync(string skillName, CancellationToken cancellationToken) {
        var message = new StringBuilder(L.T(StringKey.SkillNotFound, skillName));
        try {
            var skills = await SkillService.GetAvailableSkillsAsync(cancellationToken).ConfigureAwait(false);
            var suggestions = JccFeatureFlags.SkillCatalogSuggestionsEnabled
                ? JoinCode.Abstractions.Models.Skill.SkillNameSuggester.Suggest(skillName, skills.Select(s => s.Name), max: 3)
                : Array.Empty<string>();
            if (suggestions.Count > 0) {
                message.Append('\n').Append("你是不是想用: ").Append(string.Join("、", suggestions.Select(n => "/" + n)));
            }
            if (skills.Count > 0) {
                message.Append('\n').Append($"可用技能共 {skills.Count} 个，运行 /skills 查看全部。");
            }
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            _logger?.LogDebug(ex, "[Skill] 构造未知技能建议失败: {SkillName}", skillName);
        }
        return message.ToString();
    }
}