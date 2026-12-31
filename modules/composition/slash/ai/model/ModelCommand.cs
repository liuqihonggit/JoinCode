namespace JoinCode.ChatCommands;

/// <summary>
/// /model 命令 — 切换或查看模型
/// 支持通过模型 ID 直接切换、查看当前模型信息、恢复默认模型,无参数时进入交互式选择器
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Model, Description = "切换或查看模型", Usage = "/model [list|model-id|default|info]", Category = ChatCommandCategory.Model, ArgumentHint = "[list|model-id|default|info]", Examples = ["/model list", "/model info", "/model default"])]
[ChatCommandArg("model_id", Type = "string", Description = "list=列出可用模型, info=查看当前模型, default=恢复默认, 或直接传模型 ID 切换")]
public sealed class ModelCommand : ChatCommandBase {
    /// <summary>
    /// 执行 /model 命令 — 根据参数分派到模型选择器、模型信息展示、默认模型切换或直接切换模型
    /// </summary>
    /// <param name="context">命令执行上下文</param>
    /// <returns>表示命令执行完成的任务,结果为继续会话</returns>
    public override Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        // 不能用 GetNormalizedArgs：slash_call 把 key=value / JSON 规范化成 JSON 串放进 Arguments，
        // 那样 args 会是整串 {"model_id":"probe"}，被当成模型名直接写进配置。
        var split = ChatCommandBase.GetSplitArgs(context);
        var args = split.Length > 0 ? split[0] : string.Empty;

        // 支持最常见的动词写法 /model set <id>；仍保持模型 ID 不含空格的边界
        if (args.Equals("set", StringComparison.OrdinalIgnoreCase)) {
            if (split.Length == 1) {
                TerminalHelper.WriteLine($"用法: /model set <model-id>{AnsiStyleEnumConstants.Reset}");
                return Task.FromResult(ChatCommandResult.Continue());
            }
            if (split.Length > 2) {
                TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', split[2..])}。用法: /model set <model-id>{AnsiStyleEnumConstants.Reset}");
                return Task.FromResult(ChatCommandResult.Continue());
            }
            args = split[1];
        } else if (split.Length > 1) {
            // 模型 ID 不含空格：多余 token 说明输入有误，静默忽略会让 /model opus extra 看起来切换成功
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知参数: {string.Join(' ', split[1..])}。用法: {Usage}{AnsiStyleEnumConstants.Reset}");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        if (ChatCommandBase.IsHelpFlag(args)) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("示例: /model list；/model <model-id>；/model info；/model default");
            return Task.FromResult(ChatCommandResult.Continue());
        }

        if (string.IsNullOrEmpty(args)) {
            return ShowModelPickerAsync(context);
        }

        // 与 /vendor list 等命令保持一致：显式 list 是用户最自然的查看写法
        if (args.Equals("list", StringComparison.OrdinalIgnoreCase)) {
            return ShowModelPickerAsync(context);
        }

        if (args.Equals("info", StringComparison.OrdinalIgnoreCase) || args == "?") {
            return ShowModelInfoAsync(context);
        }

        if (args.Equals("default", StringComparison.OrdinalIgnoreCase)) {
            return SwitchToDefaultModelAsync(context);
        }

        return SwitchToModelAsync(context, args);
    }

    private async Task<ChatCommandResult> ShowModelPickerAsync(ChatCommandContext context) {
        var fastModeService = ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService));
        var rawCurrentModelId = fastModeService?.PrimaryModelId;
        var currentModelId = string.IsNullOrWhiteSpace(rawCurrentModelId) ? string.Empty : rawCurrentModelId;
        var hasCurrentModel = currentModelId.Length > 0;
        var provider = GetCurrentProvider(context);
        var catalog = ResolveModelCatalog(context);
        if (catalog is null) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}模型目录不可用 — 无法列出模型。请检查引擎装配（IModelCatalog 未注册）。{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"当前模型: {ModelLabel(currentModelId)}");
            return ChatCommandResult.Continue();
        }
        var models = catalog.GetModelsForProvider(provider);
        if (hasCurrentModel) models = catalog.EnsureCurrentModelInList(models, currentModelId);
        var providerName = catalog.GetProviderDisplayName(provider);
        var effortLevel = context.GetCommandServices().ExecutionSettingsProvider?.EffortLevel ?? EffortLevel.Auto;
        var isFastModeActive = fastModeService?.IsFastModeActive ?? false;
        if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            ShowNonInteractiveModelList(context, models, provider, providerName, currentModelId, hasCurrentModel, effortLevel, isFastModeActive);
            return ChatCommandResult.Continue();
        }
        if (models.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}该供应商没有可用模型，无法打开选择器。{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"当前模型: {ModelLabel(currentModelId)}");
            WriteMissingCredentialHint(context);
            WriteEmptyModelsHint(provider);
            return ChatCommandResult.Continue();
        }
        var picker = new ModelPicker();
        var state = new ModelPickerState { EffortLevel = effortLevel, FastModeActive = isFastModeActive };
        for (var i = 0; i < models.Length; i++) {
            if (models[i].Id.Equals(currentModelId, StringComparison.OrdinalIgnoreCase)) { state.SelectedIndex = i; break; }
        }
        var cmdServices = context.GetCommandServices();
        var searchOn = ModelPickerSearch.ShouldShow(JccFeatureFlags.PickerSearchEnabled, models.Length);
        var showHint = searchOn && JccFeatureFlags.PickerSearchHintEnabled;
        while (!context.CancellationToken.IsCancellationRequested) {
            var visible = searchOn ? ModelPickerSearch.Filter(models, state.Keyword) : models;
            state.SelectedIndex = ModelPickerSearch.ClampSelection(state.SelectedIndex, visible.Length);
            var view = searchOn ? new ModelPickerSearchView(state.Keyword, models.Length, showHint) : null;
            var output = picker.Render(visible, state.SelectedIndex, currentModelId, providerName, state.EffortLevel, state.FastModeActive, view);
            TerminalHelper.WriteRaw(output);
            if (Core.Utils.TestEnvironmentDetector.IsNonInteractive) { TerminalHelper.NewLine(); return ChatCommandResult.Continue(); }
            var key = TerminalHelper.ReadKey(intercept: true);
            var extraLines = searchOn ? 1 + (visible.Length == 0 && showHint ? 1 : 0) : 0;
            TerminalHelper.WriteRaw(AnsiEscape.CursorUp(GetPickerRenderLineCount(visible.Length, extraLines, state.EffortLevel, state.FastModeActive)));
            TerminalHelper.WriteRaw("\r");
            TerminalHelper.WriteRaw(AnsiControlEnumConstants.ClearScreenFromCursor);
            if (await HandlePickerKeyAsync(key, state, visible, searchOn, context, cmdServices).ConfigureAwait(false)) return ChatCommandResult.Continue();
        }
        return ChatCommandResult.Continue();
    }

    private sealed class ModelPickerState {
        internal int SelectedIndex;
        internal EffortLevel EffortLevel;
        internal bool FastModeActive;
        internal string Keyword = string.Empty;
    }

    private static int GetPickerRenderLineCount(int visibleTotal, int extraLines, EffortLevel effortLevel, bool isFastModeActive) {
        var count = visibleTotal + 2 + extraLines;
        if (effortLevel != EffortLevel.Auto) count++;
        if (isFastModeActive) count++;
        return count;
    }

    private void ShowNonInteractiveModelList(ChatCommandContext context, ModelEntry[] models, string provider, string providerName, string currentModelId, bool hasCurrentModel, EffortLevel effortLevel, bool isFastModeActive) {
        TerminalHelper.WriteLine($"=== 模型列表 ({providerName}) ===");
        if (models.Length == 0) {
            TerminalHelper.WriteLine("  （该供应商没有可用模型）");
            WriteMissingCredentialHint(context);
            WriteEmptyModelsHint(provider);
        }
        for (var i = 0; i < models.Length; i++) {
            var marker = models[i].Id.Equals(currentModelId, StringComparison.OrdinalIgnoreCase) ? " *" : "";
            var description = string.IsNullOrWhiteSpace(models[i].Description) ? string.Empty : $" — {models[i].Description}";
            TerminalHelper.WriteLine($"  {i + 1}. {models[i].DisplayName}{description}{marker}");
        }
        TerminalHelper.WriteLine($"当前模型: {ModelLabel(currentModelId)}");
        if (!hasCurrentModel && models.Length > 0) TerminalHelper.WriteLine("提示: 用 /model <model-id> 选择模型，或 /model default 恢复默认");
        TerminalHelper.WriteLine($"推理力度: {effortLevel.ToValue()} | 快速模式: {(isFastModeActive ? "开启" : "关闭")}");
    }

    private async Task<bool> HandlePickerKeyAsync(ConsoleKeyInfo key, ModelPickerState state, ModelEntry[] visible, bool searchOn, ChatCommandContext context, CommandServices cmdServices) {
        switch (key.Key) {
            case ConsoleKey.UpArrow: if (state.SelectedIndex > 0) state.SelectedIndex--; return false;
            case ConsoleKey.DownArrow: if (state.SelectedIndex < visible.Length - 1) state.SelectedIndex++; return false;
            case ConsoleKey.LeftArrow:
                state.EffortLevel = ModelPicker.CycleEffort(state.EffortLevel == EffortLevel.Auto ? EffortLevel.Medium : state.EffortLevel, forward: false);
                if (cmdServices.ExecutionSettingsProvider is not null) cmdServices.ExecutionSettingsProvider.EffortLevel = state.EffortLevel;
                return false;
            case ConsoleKey.RightArrow:
                state.EffortLevel = ModelPicker.CycleEffort(state.EffortLevel == EffortLevel.Auto ? EffortLevel.Medium : state.EffortLevel, forward: true);
                if (cmdServices.ExecutionSettingsProvider is not null) cmdServices.ExecutionSettingsProvider.EffortLevel = state.EffortLevel;
                return false;
            case ConsoleKey.Enter:
                if (visible.Length == 0) return false;
                var picked = visible[state.SelectedIndex];
                var pickerSaved = await ApplyModelSwitchAsync(context, picked.Id).ConfigureAwait(false);
                TerminalHelper.WriteLine($"{TerminalColors.Primary}已切换模型: {picked.DisplayName}{AnsiStyleEnumConstants.Reset}");
                if (!pickerSaved) TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
                if (state.EffortLevel != EffortLevel.Auto) {
                    TerminalHelper.WriteLine($"  推理力度: {state.EffortLevel.ToValue()}");
                    await PersistPickerEffortAsync(context, state.EffortLevel).ConfigureAwait(false);
                }
                return true;
            case ConsoleKey.Escape:
                TerminalHelper.WriteLine($"{TerminalColors.Muted}已取消{AnsiStyleEnumConstants.Reset}");
                return true;
            default:
                if (searchOn && ModelPickerSearch.TryEdit(state.Keyword, key, out var updated)) {
                    state.Keyword = updated;
                    state.SelectedIndex = 0;
                }
                return false;
        }
    }

    /// <summary>
    /// 持久化 Picker 中调节的 effort 等级 — 对齐 TS resolvePickerEffortPersistence
    /// </summary>
    private static async Task PersistPickerEffortAsync(ChatCommandContext context, EffortLevel effortLevel) {
        var pickerConfigService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        if (pickerConfigService is not null)
            await pickerConfigService.SetAsync(ConfigKeys.EffortLevel, effortLevel.ToValue(), context.CancellationToken).ConfigureAwait(false);
    }

    private Task<ChatCommandResult> ShowModelInfoAsync(ChatCommandContext context) {
        var fastModeService = ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService));
        var executionSettings = context.GetCommandServices().ExecutionSettingsProvider;
        var provider = GetCurrentProvider(context);
        var catalog = ResolveModelCatalog(context);
        var providerName = catalog?.GetProviderDisplayName(provider);
        if (string.IsNullOrWhiteSpace(providerName)) providerName = provider;

        var primaryModelId = ModelLabel(fastModeService?.PrimaryModelId);
        var fastModelId = ModelLabel(fastModeService?.FastModelId);
        var primaryDisplayName = ResolveModelDisplayName(catalog, provider, primaryModelId);
        var fastDisplayName = ResolveModelDisplayName(catalog, provider, fastModelId);

        TerminalHelper.WriteLine("=== 当前模型信息 ===");
        TerminalHelper.WriteLine($"  供应商: {providerName}");
        TerminalHelper.WriteLine($"  主模型: {primaryDisplayName}");
        TerminalHelper.WriteLine($"  快速模型: {fastDisplayName}");
        TerminalHelper.WriteLine($"  快速模式: {(fastModeService?.IsFastModeActive == true ? "开启" : "关闭")}");
        TerminalHelper.WriteLine($"  推理力度: {(executionSettings?.EffortLevel ?? EffortLevel.Auto).ToValue()}");

        TerminalHelper.WriteLine($"  可用模型数: {(catalog is null ? "未知（目录不可用）" : catalog.GetModelsForProvider(provider).Length.ToString())}");
        WriteMissingCredentialHint(context);

        return Task.FromResult(ChatCommandResult.Continue());
    }

    /// <summary>模型 id 的展示名 — 空/空白（未配置）不能原样打印成空白行。</summary>
    private static string ModelLabel(string? modelId) => string.IsNullOrWhiteSpace(modelId) ? "未设置" : modelId;

    /// <summary>
    /// 模型目录为空或模型名未命中时，若根因是没登录，补一句可执行的下一步；
    /// 不能只说「该供应商没有可用模型」，那会把凭据缺失误导成供应商能力问题。
    /// </summary>
    private static void WriteMissingCredentialHint(ChatCommandContext context) {
        if (!ModelCredentialGuard.HasUsableCredential(context, out var status) && status.IsWarning) {
            TerminalHelper.WriteLine($"{TerminalColors.Muted}未配置模型凭据 — 运行 /login 后可选择模型{AnsiStyleEnumConstants.Reset}");
        }
    }

    /// <summary>
    /// 空模型清单的可执行排查路径 — 只写「该供应商没有可用模型」会让用户卡住：
    /// 既可能是没登录，也可能是 Hub 尚未拉到目录或 /vendor 选错。
    /// <para>Hub 模式下 /vendor 不生效（供应商与模型由 Hub 下发），这时指向 /doctor 而不是让用户白切一遍。</para>
    /// </summary>
    /// <param name="provider">当前供应商（Hub 模式下为 hub）。</param>
    private static void WriteEmptyModelsHint(string provider) {
        TerminalHelper.WriteLine($"{TerminalColors.Muted}{ModelAvailabilityHint.EmptyCatalogGuide(provider)}{AnsiStyleEnumConstants.Reset}");
    }

    /// <summary>未知模型 id 的反馈 — 空目录时不能再叫用户「输入 /model 查看可用模型」（看过去还是空的）。</summary>
    private static void WriteUnknownModelHint(ChatCommandContext context, string provider, IModelCatalog catalog, string modelArg) {
        var availableModels = catalog.GetModelsForProvider(provider);
        if (availableModels.Length == 0) {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知模型: {modelArg}（{catalog.GetProviderDisplayName(provider)} 当前没有可用模型）{AnsiStyleEnumConstants.Reset}");
            WriteEmptyModelsHint(provider);
        } else {
            TerminalHelper.WriteLine($"{TerminalColors.Error}未知模型: {modelArg}（输入 /model 查看 {catalog.GetProviderDisplayName(provider)} 可用模型）{AnsiStyleEnumConstants.Reset}");
        }
        WriteMissingCredentialHint(context);
    }

    private static string ResolveModelDisplayName(IModelCatalog? catalog, string provider, string modelId) {
        if (catalog is null || string.IsNullOrEmpty(modelId) || modelId == "未设置")
            return modelId;
        var models = catalog.GetModelsForProvider(provider);
        var match = Array.Find(models, m => m.Id.Equals(modelId, StringComparison.OrdinalIgnoreCase));
        return match?.DisplayName ?? modelId;
    }

    private async Task<ChatCommandResult> SwitchToDefaultModelAsync(ChatCommandContext context) {
        var provider = GetCurrentProvider(context);
        var catalog = ResolveModelCatalog(context);
        var defaultModel = catalog?.GetDefaultModelForProvider(provider);
        // 目录存在但默认模型为空串（供应商条目缺省配置）时不能把空模型写进运行态：
        // 旧实现只判 null，空串一路传到 SetPrimaryModel 抛英文 ArgumentException
        if (string.IsNullOrWhiteSpace(defaultModel)) {
            // 目录存在但没有默认模型，与「目录没装配」是两回事；把原因说准，别让用户去查装配。
            var catalogIsEmpty = catalog is not null && catalog.GetModelsForProvider(provider).Length == 0;
            var reason = catalog is null
                ? "模型目录不可用 — 无法解析默认模型"
                : catalogIsEmpty
                    ? $"供应商 {provider} 没有可用模型 — 无法解析默认模型"
                    : $"供应商 {provider} 没有默认模型 — 无法解析默认模型";
            TerminalHelper.WriteLine($"{TerminalColors.Warning}{reason}{AnsiStyleEnumConstants.Reset}");
            if (catalogIsEmpty) {
                // 空目录一个模型 id 都没有，指回 /model <id> 是死路
                WriteEmptyModelsHint(provider);
            } else {
                TerminalHelper.WriteLine("请显式指定模型 id（/model <id>）");
            }
            WriteMissingCredentialHint(context);
            return ChatCommandResult.Continue();
        }

        var displayName = ResolveModelDisplayName(catalog, provider, defaultModel);
        var defaultSaved = await ApplyModelSwitchAsync(context, defaultModel).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Primary}已恢复默认模型: {displayName}{AnsiStyleEnumConstants.Reset}");
        if (!defaultSaved)
            TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");

        return ChatCommandResult.Continue();
    }

    private async Task<ChatCommandResult> SwitchToModelAsync(ChatCommandContext context, string modelArg) {
        var provider = GetCurrentProvider(context);
        var resolvedModelId = ResolveModelId(context, modelArg, provider);
        var catalog = ResolveModelCatalog(context);

        // 目录可用时必须命中 —— 否则会把拼错的模型名持久化进 settings，下次启动静默换成别的模型
        // （目录不可用属精简启动降级，保持原样透传）
        if (catalog is not null
            && !catalog.GetModelsForProvider(provider)
                .Any(m => m.Id.Equals(resolvedModelId, StringComparison.OrdinalIgnoreCase))) {
            WriteUnknownModelHint(context, provider, catalog, modelArg);
            return ChatCommandResult.Continue();
        }

        var displayName = ResolveModelDisplayName(catalog, provider, resolvedModelId);

        var saved = await ApplyModelSwitchAsync(context, resolvedModelId).ConfigureAwait(false);
        TerminalHelper.WriteLine($"{TerminalColors.Primary}已切换模型: {displayName}{AnsiStyleEnumConstants.Reset}");
        if (!saved)
            TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");

        return ChatCommandResult.Continue();
    }

    private static string ResolveModelId(ChatCommandContext context, string input, string provider) {
        var alias = ResolveModelCatalog(context)?.ResolveAlias(input, provider);
        if (alias is not null)
            return alias;

        return input;
    }

    /// <summary>模型目录可空解析（TASK065 补测代理登记 bug 修复 — catalog 缺失精简启动形态
    /// 不再抛 [APP003] 传播 REPL，各消费点降级：列表/info 引导输出、切换原样透传、能力判定保守跳过）。</summary>
    private static IModelCatalog? ResolveModelCatalog(ChatCommandContext context) {
        return ChatCommandBase.GetService<IModelCatalog>(context, typeof(IModelCatalog));
    }

    private static string GetCurrentProvider(ChatCommandContext context) {
        // 空白 vendor（配置里写了 key 但没值）不能当有效供应商透传：会让模型列表变成「()」且查不到任何模型
        return ModelAvailabilityHint.ResolveProvider(context.GetCommandServices().WorkflowConfig?.Provider?.Vendor);
    }

    /// <returns>是否已成功持久化；无配置服务视为成功（精简启动）。</returns>
    private static async Task<bool> ApplyModelSwitchAsync(ChatCommandContext context, string modelId) {
        // 1. 更新内存中的模型
        var fastModeService = ChatCommandBase.GetService<IFastModeService>(context, typeof(IFastModeService));
        if (fastModeService is not null) {
            fastModeService.SetPrimaryModel(modelId);
        } else {
            var envVar = JccEnvVar.ModelId.ToValue();
            Environment.SetEnvironmentVariable(envVar, modelId);
        }

        // 2. 持久化到 settings.json — 对齐 TS userSettings
        // 键 "model" 与 SettingsJson 生成器 jsonName 一致（"modelId" 会落 UpdateSettingByKey 默认分支不生效）
        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));
        var saved = true;
        if (configService is not null) {
            saved = await configService.SetAsync("model", modelId, context.CancellationToken).ConfigureAwait(false);
        }

        // 3. Fast Mode 自动关闭检查 — 对齐 TS handleFastModeAutoOff
        // 目录缺失（精简启动）时保守跳过能力判定（与列表/切换的降级一致）
        var targetSupportsFastMode = ResolveModelCatalog(context) is { } catalogFast
            ? catalogFast.SupportsFastMode(modelId, GetCurrentProvider(context))
            : true;
        if (fastModeService is { IsFastModeActive: true } && !targetSupportsFastMode) {
            // 请求侧读的是 WorkflowConfig.FastMode（ExecutionSettingsProvider.FastMode），
            // 只 Deactivate 内存台账不够 —— 必须原地清掉开关，否则「已自动关闭」是假的（TASK150）。
            if (context.GetCommandServices().WorkflowConfig is { } workflowConfig) {
                workflowConfig.FastMode = false;
            }
            fastModeService.Deactivate();
            TerminalHelper.WriteLine($"{TerminalColors.Warning}模型 {modelId} 不支持快速模式，已自动关闭{AnsiStyleEnumConstants.Reset}");
        }

        // 4. Effort 自动降级检查 — 对齐 TS effortAutoDowngrade
        var settingsProvider = context.GetCommandServices().ExecutionSettingsProvider;
        if (settingsProvider is not null && settingsProvider.EffortLevel == EffortLevel.Max) {
            var provider = GetCurrentProvider(context);
            if (ResolveModelCatalog(context) is { } catalogEffort && !catalogEffort.SupportsMaxEffort(modelId, provider)) {
                settingsProvider.EffortLevel = EffortLevel.High;
                TerminalHelper.WriteLine($"{TerminalColors.Warning}模型 {modelId} 不支持 max effort，已降级为 high{AnsiStyleEnumConstants.Reset}");
            }
        }

        // 5. 记录模型选择历史 — 追加到 current.modelHistory 头部（去重），最多20条
        if (configService is not null) {
            await RecordModelHistoryAsync(configService, modelId, context.CancellationToken).ConfigureAwait(false);
        }

        // 6. 诚实提示 — 换模型后必须复述哪些能力已完成/可能遗漏，由用户决定下一步。
        //    只读清单、不执行任何后续动作：方向未确认前不得自作主张推进任务。
        await HonestyNotice.PrintAfterModelSwitchAsync(context, modelId).ConfigureAwait(false);

        return saved;
    }

    private static async Task RecordModelHistoryAsync(IConfigurationService configService, string modelId, CancellationToken ct) {
        var existing = await configService.GetAsync("modelHistory", ct).ConfigureAwait(false);
        var history = string.IsNullOrEmpty(existing) ? [] : existing.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        history.Remove(modelId);
        history.Add(modelId);
        history.Reverse();
        if (history.Count > 20) history = history.Take(20).ToList();
        await configService.SetAsync("modelHistory", string.Join(",", history), ct).ConfigureAwait(false);
    }
}