
namespace JoinCode.ChatCommands;

/// <summary>
/// /advisor 命令 — 配置顾问模型，设置或关闭顾问审查模式
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Advisor, Description = "配置顾问模型", Usage = "/advisor [model|off]", Category = ChatCommandCategory.Agent, ArgumentHint = "[model|off]")]
[ChatCommandArg("model", Type = "string", Description = "顾问模型名称,或 off 关闭顾问模式", Enum = new[] { "off" })]
public sealed class AdvisorCommand(IModelConfigLoader? modelConfigLoader = null) : ChatCommandBase {
    private readonly IModelConfigLoader? _modelConfigLoader = modelConfigLoader;

    /// <summary>
    /// 执行 /advisor 命令，设置顾问模型或关闭顾问模式
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>命令执行结果</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var advisorService = ChatCommandBase.GetService<IAdvisorService>(context);
        var args = ChatCommandBase.GetNormalizedArgs(context);

        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("传模型 id 设置顾问模型（模型清单为空时无法校验）；/advisor off 关闭；省略参数查看状态");
            return ChatCommandResult.Continue();
        }

        if (advisorService is null)
            return ChatCommandResult.Continue();

        if (string.IsNullOrEmpty(args)) {
            if (await advisorService.GetIsAdvisorEnabledAsync().ConfigureAwait(false)) {
                TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorModelLabel, await advisorService.GetAdvisorModelAsync().ConfigureAwait(false)));
                TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorReviewMsg));
            } else {
                TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorDisabled));
                TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorEnableHint));
            }
        } else if (args.Any(char.IsWhiteSpace) || args.StartsWith('-')) {
            // off/on 都是无参开关，模型 id 也不会包含空格或以 - 开头：
            // 整串保存会把「off extra」「--bogus」变成顾问模型名。
            TerminalHelper.WriteLine(args.StartsWith('-')
                ? $"{TerminalColors.Error}未知选项: {args}{AnsiStyleEnumConstants.Reset}"
                : $"{TerminalColors.Error}未知参数: {args}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /advisor <model-id>（/advisor off 关闭）");
            return ChatCommandResult.Continue();
        } else if (args.Equals("off", StringComparison.OrdinalIgnoreCase) || args.Equals("unset", StringComparison.OrdinalIgnoreCase)) {
            advisorService.ClearAdvisorModel();
            TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorModeDisabled));
        } else if (args.Equals("on", StringComparison.OrdinalIgnoreCase) || args.Equals("enable", StringComparison.OrdinalIgnoreCase)) {
            // /advisor on 不是模型名：旧实现会原样 SetAdvisorModel("on")，输出「顾问模型: on」看起来像已启用
            TerminalHelper.WriteLine($"{TerminalColors.Warning}/advisor 需要指定顾问模型 id，不能只写 {args}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine("用法: /advisor <model-id>（/advisor off 关闭）");
            return ChatCommandResult.Continue();
        } else {
            return await HandleSetModelAsync(context, advisorService, args).ConfigureAwait(false);
        }

        return ChatCommandResult.Continue();
    }

    private Task<ChatCommandResult> HandleSetModelAsync(ChatCommandContext context, IAdvisorService advisorService, string args) {
        // 命令由注册表反射创建，构造函数参数不会被 DI 注入 —— 生产路径必须从服务提供者解析，
        // 否则模型清单恒为空，任何拼错的顾问模型都会被静默启用
        var modelConfigLoader = _modelConfigLoader ?? ChatCommandBase.GetService<IModelConfigLoader>(context);
        var allModelIds = modelConfigLoader?.GetAllModelIds() ?? [];
        // Hub/精简启动下配置加载器可能为空，模型目录才是运行态真清单（/model 同源）
        if (allModelIds.Count == 0
            && ChatCommandBase.GetService<IModelCatalog>(context) is { } catalog) {
            allModelIds = catalog.GetProviders()
                .SelectMany(p => p.Models.Select(m => m.Id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        // 有模型清单时必须命中；旧实现警告后仍然设置，拼错的模型会被启用并在下一次请求时失败
        if (allModelIds.Count > 0
            && !allModelIds.Any(m => string.Equals(m, args, StringComparison.OrdinalIgnoreCase))) {
            WriteModelNotSupported(allModelIds, args);
            return Task.FromResult(ChatCommandResult.Continue());
        }

        // 没有模型清单时不能把任意字符串当成已验证的模型：Hub 刚启动时 /model 可能尚未拉到清单，
        // 此时直接拒绝会误伤合法模型；至少明确告知「无法校验」，避免用户把拼错当成已生效。
        if (allModelIds.Count == 0) {
            WriteUnverifiableModelWarning(context, args);
        }

        advisorService.SetAdvisorModel(args);
        TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorModelLabel, args));
        TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorReviewMsg));
        return Task.FromResult(ChatCommandResult.Continue());
    }

    private static void WriteModelNotSupported(IReadOnlyCollection<string> allModelIds, string args) {
        TerminalHelper.WriteLine($"{TerminalColors.Warning}{L.T(StringKey.HostAdvisorModelNotSupported, args)}{AnsiStyleEnumConstants.Reset}");
        TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorSupportedModelsLabel));
        foreach (var model in allModelIds) {
            TerminalHelper.WriteLine($"  {model}");
        }
        TerminalHelper.WriteLine(L.T(StringKey.HostAdvisorModelNotSet));
    }

    private static void WriteUnverifiableModelWarning(ChatCommandContext context, string args) {
        TerminalHelper.WriteLine($"{TerminalColors.Warning}当前没有可用模型清单，无法校验顾问模型 {args}；已保存。{AnsiStyleEnumConstants.Reset}");
        var provider = ModelAvailabilityHint.ResolveProvider(context.GetCommandServices().WorkflowConfig?.Provider?.Vendor);
        TerminalHelper.WriteLine(ModelAvailabilityHint.EmptyCatalogGuide(provider));
    }
}