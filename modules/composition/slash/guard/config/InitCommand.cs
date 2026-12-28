
namespace JoinCode.ChatCommands;

/// <summary>
/// /init 命令 — AI 驱动初始化项目配置文件
/// 支持快速模式(骨架配置)和 AI 驱动模式(分析代码库生成详细规则)
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Init, Description = "AI驱动初始化项目配置文件", Usage = "/init [quick]", Category = ChatCommandCategory.Config, ArgumentHint = "[quick]")]
[ChatCommandArg("mode", Type = "string", Description = "初始化模式: quick=快速模式", Enum = new[] { "quick" })]
public sealed class InitCommand(IModelConfigLoader? modelConfigLoader = null) : ChatCommandBase {
    /// <summary>项目规则文件的相对路径 — 与 ProjectRulesLoader / 自动记忆保持一致。
    /// 项目级目录必须用 <c>ProjectConfigFolderName</c>（固定 ".jcc"）：<c>AppDataFolder</c> 允许被
    /// JCC_APP_DATA_FOLDER 设成绝对路径，拼到 cwd 下会退化成用户数据目录（真机：/init quick 把规则
    /// 写进隔离 appdata，项目里一个文件都没建）。</summary>
    private static readonly string RulesRelativePath = Path.Combine(
        AppDataConstants.Paths.ProjectConfigFolderName,
        AppDataConstants.RulesFolderName,
        AppDataConstants.ProjectRulesFileName);

    /// <summary>展示给用户的规则文件位置（统一正斜杠）。</summary>
    private static string RulesDisplayPath => RulesRelativePath.Replace('\\', '/');

    private readonly IModelConfigLoader? _modelConfigLoader = modelConfigLoader;

    /// <summary>
    /// 执行 /init 命令 — 根据参数选择快速模式或 AI 驱动模式初始化项目配置
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetNormalizedArgs(context).ToLowerInvariant();
        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("默认 AI 分析代码库生成规则；/init quick 生成骨架配置");
            return ChatCommandResult.Continue();
        }
        var isQuick = args is "quick" or "q" || IsQuickModeFromJson(args);

        // 只有 quick/q（或 JSON mode=quick）与空参是合法入口；`/init --bad` 这类拼错参数
        // 不能直接开跑 AI（会白等一轮模型调用，还注册了项目配置）
        if (!string.IsNullOrEmpty(args) && !isQuick) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {args}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"用法: {Usage}");
            return ChatCommandResult.Continue();
        }

        if (JccFeatureFlags.ProjectFootprintGitExcludeEnabled) {
            var footprintChanged = await ProjectGitExcludeGuard.EnsureExcludedAsync(
                context.GetCommandServices().FileSystem, cancellationToken: context.CancellationToken).ConfigureAwait(false);
            if (footprintChanged) {
                TerminalHelper.WriteLine($"{TerminalColors.Muted}已将 {AppDataConstants.Paths.ProjectConfigFolderName}/ 加入 git 本地排除（info/exclude）{AnsiStyleEnumConstants.Reset}");
            }
        }

        if (isQuick) {
            await QuickInitAsync(context).ConfigureAwait(false);
        } else {
            if (!ModelCredentialGuard.HasUsableCredential(context, out var credential)) {
                TerminalHelper.WriteLine($"{TerminalColors.Warning}未配置模型凭据 — {credential.Display}。AI 初始化需要模型分析代码库；可先运行 /init quick 生成骨架，登录后再运行 /init{AnsiStyleEnumConstants.Reset}");
                return ChatCommandResult.Continue();
            }

            await AiDrivenInitAsync(context).ConfigureAwait(false);
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 从 JSON 参数中解析 mode 字段 — 支持 slash_call 传入 {"mode":"quick"} 格式
    /// </summary>
    private static bool IsQuickModeFromJson(string args) {
        if (!args.StartsWith('{')) return false;
        try {
            var dto = RelaxedJsonSerializer.Deserialize(args, InitCommandJsonContext.Default.InitModeDto);
            return dto?.Mode is "quick" or "q";
        } catch {
            return false;
        }
    }

    private static async Task AiDrivenInitAsync(ChatCommandContext context) {
        var fs = context.GetCommandServices().FileSystem;
        var cwd = fs.GetCurrentDirectory();
        // 规则文件必须落在 ProjectRulesLoader 真正会扫描的目录（.jcc/rules/），
        // 旧实现写到 .jcc/project_rules.md，生成完永远不会被加载
        var rulesFile = Path.Combine(cwd, RulesRelativePath);

        EnsureJccDirectory(cwd, fs);
        EnsureRulesDirectory(cwd, fs);

        TerminalHelper.WriteLine("正在分析代码库以生成项目规则...");
        TerminalHelper.NewLine();

        var existingContent = string.Empty;
        if (fs.FileExists(rulesFile)) {
            existingContent = await fs.ReadAllTextAsync(rulesFile, context.CancellationToken).ConfigureAwait(false);
        }

        var prompt = BuildInitPrompt(cwd, existingContent);

        var result = await context.GetCommandServices().ChatService.SendMessageAsync(prompt, context.CancellationToken).ConfigureAwait(false);

        if (!ChatCommandBase.IsEmptyResponseFallback(result)) {
            TerminalHelper.NewLine();
            if (fs.FileExists(rulesFile)) {
                TerminalHelper.WriteLine($"项目规则已生成，请检查 {RulesDisplayPath}");
            } else {
                // 模型答复 ≠ 文件已写入：旧实现无论有没有落盘都报成功，用户以为规则生效了
                TerminalHelper.WriteLine($"{TerminalColors.Warning}模型返回了文本但没有写入 {RulesDisplayPath}，请重试或手动创建该文件{AnsiStyleEnumConstants.Reset}");
            }
        } else {
            // 未配置模型/网络不可用时 ChatService 返回非空兜底文案或 null，旧实现只看 null 会误报“模型没有写入”
            TerminalHelper.WriteLine($"{TerminalColors.Warning}AI 未返回内容（模型或网络不可用），项目规则未生成；可先用 /init quick 生成骨架{AnsiStyleEnumConstants.Reset}");
        }
    }

    private async Task QuickInitAsync(ChatCommandContext context) {
        var fs = context.GetCommandServices().FileSystem;
        var cwd = fs.GetCurrentDirectory();
        var projectJccDir = Path.Combine(cwd, AppDataConstants.Paths.ProjectConfigFolderName);
        var rulesFile = Path.Combine(cwd, RulesRelativePath);
        var projectSettingsFile = Path.Combine(projectJccDir, AppDataConstants.SettingsFileName);

        TerminalHelper.WriteLine($"快速初始化项目配置: {cwd}");
        TerminalHelper.NewLine();

        EnsureJccDirectory(cwd, fs);
        EnsureRulesDirectory(cwd, fs);

        if (!fs.FileExists(rulesFile)) {
            await fs.WriteAllTextAsync(rulesFile, "# 项目规则\n\n在此添加项目特定的规则和指导\n", context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"  ✓ 创建 {RulesDisplayPath}");
        } else {
            TerminalHelper.WriteLine($"  · {RulesDisplayPath} 已存在");
        }

        await EnsureUserSettingsFromHubAsync(fs, context.CancellationToken).ConfigureAwait(false);

        if (!fs.FileExists(projectSettingsFile)) {
            await Core.Configuration.SettingsLoader.BuildDefaultConfigTreeAsync(fs, projectJccDir, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine("  ✓ 创建项目配置骨架 (.jcc/" + AppDataConstants.SettingsFileName + ")");
        } else {
            TerminalHelper.WriteLine($"  · .jcc/{AppDataConstants.SettingsFileName} 已存在");
        }

        await WriteConfigTemplatesAsync(context, fs, projectJccDir).ConfigureAwait(false);

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine("快速初始化完成");
        TerminalHelper.WriteLine("使用 /init (不带quick) 让AI分析代码库并生成详细规则");
    }

    /// <summary>
    /// 确保 ~/.jcc/settings.yml 存在且包含供应商配置 — 首次启动时从 Hub /config/default 获取
    /// </summary>
    private static async Task EnsureUserSettingsFromHubAsync(IFileSystem fs, CancellationToken ct) {
        var userSettingsPath = Core.Configuration.SettingsLoader.GetUserSettingsPath();
        if (fs.FileExists(userSettingsPath)) {
            TerminalHelper.WriteLine($"  · ~/.jcc/{AppDataConstants.SettingsFileName} 已存在");
            return;
        }

        try {
            var hubConfig = await FetchHubConfigDefaultAsync(ct).ConfigureAwait(false);
            var userJccDir = AppDataConstants.Paths.JccDirectory;
            await Core.Configuration.SettingsLoader.BuildHubDrivenConfigTreeAsync(fs, userJccDir, hubConfig, ct).ConfigureAwait(false);
            TerminalHelper.WriteLine($"  ✓ 从 Hub 获取供应商配置并写入 ~/.jcc/{AppDataConstants.SettingsFileName}");
        } catch (Exception ex) {
            TerminalHelper.WriteLine($"  ✗ 从 Hub 获取供应商配置失败: {ChatCommandBase.FormatUserError(ex)}");
            TerminalHelper.WriteLine("    请确认 jcchub.exe 已启动后重试 /init quick");
        }
    }

    /// <summary>
    /// 从 Hub /config/default 获取供应商配置 — Hub 不可达时抛异常
    /// </summary>
    private static async Task<HubConfigDefaultResponse> FetchHubConfigDefaultAsync(CancellationToken ct) {
        using var client = new HttpClient { Timeout = FeatureFlagCatalog.GetTimeSpan("InitCommand.TimeoutMs") };
        var response = await client.GetAsync("http://localhost:3457/config/default", ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Hub /config/default 返回 {response.StatusCode}");

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var configDefault = RelaxedJsonSerializer.Deserialize(json, HubConfigJsonContext.Default.HubConfigDefaultResponse);
        if (configDefault is null || configDefault.Vendor.Count == 0)
            throw new InvalidOperationException("Hub /config/default 返回空配置");

        return configDefault;
    }

    /// <summary>
    /// 写入配置模板文件到 .jcc/config/ — 源码生成器自动生成，改 C# 类属性后重新编译自动更新（ADR 0114）
    /// </summary>
    private static async Task WriteConfigTemplatesAsync(ChatCommandContext context, IFileSystem fs, string jccDir) {
        var configDir = Path.Combine(jccDir, "config");
        if (!fs.DirectoryExists(configDir))
            fs.CreateDirectory(configDir);

        var currentTemplatePath = Path.Combine(configDir, "current.template.json");
        var currentTemplate = Core.Configuration.Templates.ConfigTemplates.GetCurrentSettingsTemplate();
        await fs.WriteAllTextAsync(currentTemplatePath, currentTemplate, context.CancellationToken).ConfigureAwait(false);
        TerminalHelper.WriteLine("  ✓ 创建 config/current.template.json (源码生成器自动生成 — 改 C# 类属性后重新编译自动更新)");
    }

    private static void EnsureJccDirectory(string cwd, IFileSystem fs) {
        var jccDir = Path.Combine(cwd, AppDataConstants.Paths.ProjectConfigFolderName);
        if (!fs.DirectoryExists(jccDir)) {
            DirectoryHelper.EnsureDirectoryExists(fs, jccDir);
            TerminalHelper.WriteLine("  ✓ 创建 .jcc/ 目录");
        }
    }

    private static void EnsureRulesDirectory(string cwd, IFileSystem fs) {
        var rulesDir = Path.GetDirectoryName(Path.Combine(cwd, RulesRelativePath));
        if (rulesDir is not null && !fs.DirectoryExists(rulesDir)) {
            DirectoryHelper.EnsureDirectoryExists(fs, rulesDir);
        }
    }

    private static string BuildInitPrompt(string cwd, string existingContent) {
        var hasExisting = !string.IsNullOrEmpty(existingContent);
        var prompt = $"""
            Analyze the codebase at {cwd} and generate a comprehensive project rules file.

            ## Instructions

            1. Explore the codebase structure (directory layout, key files, configuration files)
            2. Identify the tech stack, build system, test framework, and key dependencies
            3. Read existing documentation (README, AGENTS.md, CLAUDE.md, etc.)
            4. Generate a project_rules.md that includes:
               - Build and run commands
               - Test commands
               - Lint/format commands
               - High-level architecture overview
               - Key conventions and patterns
               - Important constraints (e.g., AOT compatibility, specific coding rules)

            ## Rules for the generated file

            - Only include information that, if removed, would cause an AI assistant to make mistakes
            - Do NOT include obvious instructions or generic advice
            - Merge important content from existing AI rule files (Cursor rules, Copilot rules, etc.)
            - Do NOT fabricate sections like "Common Development Tasks" unless they contain non-obvious information
            - Be concise and specific to THIS project

            {(hasExisting ? $"## Existing project_rules.md content\n\nThe file already exists. Suggest improvements based on the codebase analysis:\n\n{existingContent}" : $"Write the new file to {RulesRelativePath.Replace('\\', '/')}")}

            After analysis, write the complete project_rules.md file.
            """;
        return prompt;
    }
}

/// <summary>/init 命令 JSON 参数 DTO — 支持 slash_call 传入 {"mode":"quick"} 格式</summary>
public sealed class InitModeDto {
    /// <summary>初始化模式: quick=快速模式</summary>
    [JsonPropertyName("mode")]
    public string? Mode { get; init; }
}

/// <summary>/init 命令 JSON 序列化上下文 — 为 InitModeDto 生成 AOT 兼容的源码序列化器</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, AllowTrailingCommas = true, ReadCommentHandling = JsonCommentHandling.Skip, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(InitModeDto))]
public partial class InitCommandJsonContext : JsonSerializerContext;