namespace JoinCode.ChatCommands;

/// <summary>
/// /theme 命令 — 对齐 TS ThemePicker.tsx
/// TS 是交互式主题选择器（React Select），C# 是命令行参数切换
/// 对齐内容：基础明暗 + 色盲友好 + ANSI 16 色 + 五套自适应深浅主题
/// 架构差异：TS 有实时预览+语法高亮切换，C# 是直接切换
/// </summary>
[ChatCommand(Name = ChatCommandNameEnumConstants.Theme, Description = "切换控制台主题", Usage = "/theme [dark|light|auto|dark-daltonized|light-daltonized|dark-ansi|light-ansi|catppuccin|tokyo-night|nord|rose-pine|gruvbox]", Category = ChatCommandCategory.Config, Aliases = ["color"], Examples = ["/theme", "/theme dark"], IsAvailableWithoutLogin = true)]
[ChatCommandArg("theme", Type = "string", Description = "主题名称（省略时列出当前主题与全部可选主题）", Enum = new[] { "dark", "light", "auto", "dark-daltonized", "light-daltonized", "dark-ansi", "light-ansi", "catppuccin", "tokyo-night", "nord", "rose-pine", "gruvbox" })]
public sealed class ThemeCommand : ChatCommandBase {
    /// <summary>
    /// 主题显示标签映射 — 仅 UI 显示字符串,不参与序列化
    /// </summary>
    private static readonly FrozenDictionary<ThemeKind, string> ThemeLabels = BuildThemeLabels();

    private static FrozenDictionary<ThemeKind, string> BuildThemeLabels() {
        return new Dictionary<ThemeKind, string> {
            [ThemeKind.Auto] = L.T(StringKey.ThemeLabelAuto),
            [ThemeKind.Dark] = L.T(StringKey.ThemeLabelDark),
            [ThemeKind.Light] = L.T(StringKey.ThemeLabelLight),
            [ThemeKind.DarkDaltonized] = L.T(StringKey.ThemeLabelDarkDaltonized),
            [ThemeKind.LightDaltonized] = L.T(StringKey.ThemeLabelLightDaltonized),
            [ThemeKind.DarkAnsi] = L.T(StringKey.ThemeLabelDarkAnsi),
            [ThemeKind.LightAnsi] = L.T(StringKey.ThemeLabelLightAnsi),
            [ThemeKind.Catppuccin] = L.T(StringKey.ThemeLabelCatppuccin),
            [ThemeKind.TokyoNight] = L.T(StringKey.ThemeLabelTokyoNight),
            [ThemeKind.Nord] = L.T(StringKey.ThemeLabelNord),
            [ThemeKind.RosePine] = L.T(StringKey.ThemeLabelRosePine),
            [ThemeKind.Gruvbox] = L.T(StringKey.ThemeLabelGruvbox),
        }.ToFrozenDictionary();
    }

    /// <summary>
    /// 主题选项 — 从 ThemeKind 枚举派生(单一数据源),对应对齐 TS ThemePicker.tsx themeOptions
    /// </summary>
    private static readonly (string Value, string Label)[] ThemeOptions = BuildThemeOptions();

    /// <summary>
    /// 从 ThemeKind 枚举构建主题选项数组 — 单一数据源
    /// </summary>
    private static (string Value, string Label)[] BuildThemeOptions() {
        return Enum.GetValues<ThemeKind>()
            .Select(kind => (Value: kind.ToValue(), Label: ThemeLabels[kind]))
            .ToArray();
    }

    /// <summary>
    /// 执行 /theme 命令 — 切换控制台主题
    /// 指定主题名时直接切换,show 或无参数时显示交互式主题选择器
    /// </summary>
    /// <param name="context">命令执行上下文,提供参数、服务、取消令牌等</param>
    /// <returns>命令执行结果,始终返回 Continue 表示继续会话</returns>
    public override async Task<ChatCommandResult> ExecuteAsync(ChatCommandContext context) {
        var args = ChatCommandBase.GetSplitArgs(context);
        if (args.Length > 0 && ChatCommandBase.IsHelpFlag(args[0])) {
            TerminalHelper.WriteLine($"用法: {Usage}");
            TerminalHelper.WriteLine("可选主题: " + string.Join(", ", ThemeOptions.Select(static o => o.Value)));
            return ChatCommandResult.Continue();
        }
        var theme = args.Length > 0 ? ChatCommandBase.Unquote(args[0]).ToLowerInvariant() : "show";

        // `/theme auto extra` 旧实现静默忽略多余参数：用户以为设成了 auto extra
        if (args.Length > 1) {
            TerminalHelper.WriteLine($"{TerminalColors.Warning}多余参数已忽略: {string.Join(' ', args[1..])}{AnsiStyleEnumConstants.Reset}");
            TerminalHelper.WriteLine($"用法: {Usage}");
        }

        var configService = ChatCommandBase.GetService<IConfigurationService>(context, typeof(IConfigurationService));

        // 查找匹配的主题 — 使用 FromValue 解析
        var matchedKind = ThemeKindExtensions.FromValue(theme);
        if (matchedKind is not null && ThemeLabels.TryGetValue(matchedKind.Value, out var label)) {
            var themeValue = matchedKind.Value.ToValue();
            var saved = await SetThemeAsync(configService, themeValue, context.CancellationToken).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Success}{string.Format(L.T(StringKey.ThemeSetTo), label)}{AnsiStyleEnumConstants.Reset}");
            if (!saved)
                TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
        } else if (theme == "show") {
            await ShowThemePickerAsync(configService, context.CancellationToken).ConfigureAwait(false);
        } else {
            TerminalHelper.WriteLine(string.Format(L.T(StringKey.ThemeSetUnknown), theme));
            TerminalHelper.NewLine();
            await ShowThemePickerAsync(configService, context.CancellationToken).ConfigureAwait(false);
        }

        return ChatCommandResult.Continue();
    }

    /// <summary>
    /// 显示主题选择器(交互式)
    /// 对齐 TS: ThemePicker — 上下键选择主题+Enter切换+Esc取消
    /// </summary>
    private async Task ShowThemePickerAsync(IConfigurationService? configService, CancellationToken ct) {
        var currentTheme = await GetCurrentThemeAsync(configService).ConfigureAwait(false);

        // 交互模式:使用 Selector 组件
        if (!Core.Utils.TestEnvironmentDetector.IsNonInteractive) {
            var selector = new Selector<(string Value, string Label)>(
                L.T(StringKey.ThemeSelectorTitle),
                [.. ThemeOptions],
                t => t.Label + (t.Value == currentTheme ? " *" : ""),
                t => t.Value,
                enableSearch: false);

            var result = await selector.ShowAsync(ct).ConfigureAwait(false);

            if (result.Cancelled || result.Selected.Equals(default)) {
                TerminalHelper.WriteLine(L.T(StringKey.ThemeCancelled));
                return;
            }

            var pickerSaved = await SetThemeAsync(configService, result.Selected.Value, ct).ConfigureAwait(false);
            TerminalHelper.WriteLine($"{TerminalColors.Success}{string.Format(L.T(StringKey.ThemeSetTo), result.Selected.Label)}{AnsiStyleEnumConstants.Reset}");
            if (!pickerSaved)
                TerminalHelper.WriteLine($"{TerminalColors.Warning}本次生效，但保存设置失败：重启后可能回退{AnsiStyleEnumConstants.Reset}");
            return;
        }

        // 非交互模式回退:纯文本列表
        var currentKind = ThemeKindExtensions.FromValue(currentTheme);
        var currentLabel = currentKind is not null && ThemeLabels.TryGetValue(currentKind.Value, out var l)
            ? l
            : currentTheme;

        TerminalHelper.WriteLine(string.Format(L.T(StringKey.ThemeCurrentLabel), currentLabel));
        TerminalHelper.NewLine();
        TerminalHelper.WriteLine(L.T(StringKey.ThemeAvailableHeader));

        foreach (var (value, label) in ThemeOptions) {
            var marker = value == currentTheme ? " *" : "";
            TerminalHelper.WriteLine($"  {value,-20} {label}{marker}");
        }

        TerminalHelper.NewLine();
        TerminalHelper.WriteLine($"{TerminalColors.Muted}{L.T(StringKey.ThemeUsageHint)}{AnsiStyleEnumConstants.Reset}");
    }

    private async Task<bool> SetThemeAsync(IConfigurationService? configService, string theme, CancellationToken ct) {
        var saved = true;
        if (configService is not null) {
            // 存储源由配置服务按 ConfigKeyRegistry 决定（theme → ~/.jcc/global.json，对齐 TS ThemeProvider）
            saved = await configService.SetAsync(ConfigKeys.Theme, theme, ct).ConfigureAwait(false);
        }

        ApplyTheme(theme);
        return saved;
    }

    private static async Task<string> GetCurrentThemeAsync(IConfigurationService? configService) {
        if (configService is not null) {
            // 存储源由配置服务按 ConfigKeyRegistry 决定 —— 与 config_get 工具读同一个文件（TASK089）
            var theme = await configService.GetAsync(ConfigKeys.Theme).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(theme)) return theme;
        }

        return ThemeKindEnumConstants.Auto;
    }

    private void ApplyTheme(string theme) {
        // 解析 auto 主题
        var resolvedTheme = theme;
        if (theme == ThemeKindEnumConstants.Auto) {
            var hour = DateTime.Now.Hour;
            resolvedTheme = hour >= 6 && hour < 18
                ? ThemeKindEnumConstants.Light
                : ThemeKindEnumConstants.Dark;
        }

        // daltonized: 色盲友好调色板（Cyan 替代 White/Black，提高色盲可辨识度）
        // ansi: 仅 ANSI 16 色映射（当前终端已为 ANSI 模式，退化为标准主题）
        // 自适应主题（catppuccin/tokyo-night/nord/rose-pine/gruvbox）名样不含深浅字样，默认按深色终端底色
        var isDaltonized = theme.Contains("daltonized");
        var isAnsi = theme.Contains("ansi");
        var isDark = !resolvedTheme.Contains("light");

        if (isDark) {
            TerminalHelper.BackgroundColor = ConsoleColor.Black;
            TerminalHelper.ForegroundColor = isDaltonized ? ConsoleColor.Cyan : ConsoleColor.White;
        } else {
            TerminalHelper.BackgroundColor = ConsoleColor.White;
            TerminalHelper.ForegroundColor = isDaltonized ? ConsoleColor.DarkCyan : ConsoleColor.Black;
        }

        // 仅在输出未重定向时执行 Console.Clear()
        if (!TerminalHelper.IsOutputRedirected) {
            TerminalHelper.ClearScreen();
        }
    }
}