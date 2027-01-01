namespace NativeTui.Core;

/// <summary>
/// 主题选择 — 对齐基准 utils/theme.ts THEME_NAMES + getTheme（名称 → 色板解析）+ 引擎侧
/// ThemeCommand 清单（双通道裁决：主题名集合双通道一致）。
/// 名称常量唯一数据源（消费方禁硬编码字符串）；精确匹配对齐基准 switch（大小写敏感）。
/// auto 解析唯一数据源：<see cref="ResolveAutoName"/>（6-18 点 light 其余 dark — 引擎
/// ThemeCommand.ApplyTheme 与 Host LoadThemeNameAsync 的重复解析收编于此）。
/// 五套自适应主题（catppuccin/tokyo-night/nord/rose-pine/gruvbox）深浅变体同样按
/// <see cref="ResolveAutoName(int, bool?)"/> 选择：终端浅色/白天取亮变体，其余取暗变体。
/// </summary>
public static class ThemeSelection
{
    /// <summary>自动主题名（按本地时段解析 light/dark — 引擎侧 auto 语义对齐）。</summary>
    public const string AutoName = "auto";

    /// <summary>暗色主题名（默认）。</summary>
    public const string DarkName = "dark";

    /// <summary>亮色主题名。</summary>
    public const string LightName = "light";

    /// <summary>亮色色盲友好主题名。</summary>
    public const string LightDaltonizedName = "light-daltonized";

    /// <summary>暗色色盲友好主题名。</summary>
    public const string DarkDaltonizedName = "dark-daltonized";

    /// <summary>亮色 ANSI 16 色主题名。</summary>
    public const string LightAnsiName = "light-ansi";

    /// <summary>暗色 ANSI 16 色主题名。</summary>
    public const string DarkAnsiName = "dark-ansi";

    /// <summary>自适应主题：Catppuccin（暗 Mocha / 亮 Latte）。</summary>
    public const string CatppuccinName = "catppuccin";

    /// <summary>自适应主题：Tokyo Night（暗 Tokyo Night / 亮 Tokyo Night Day）。</summary>
    public const string TokyoNightName = "tokyo-night";

    /// <summary>自适应主题：Nord（暗 Polar Night / 亮 Snow Storm）。</summary>
    public const string NordName = "nord";

    /// <summary>自适应主题：Rosé Pine（暗 Main / 亮 Dawn）。</summary>
    public const string RosePineName = "rose-pine";

    /// <summary>自适应主题：Gruvbox（暗 Dark / 亮 Light）。</summary>
    public const string GruvboxName = "gruvbox";

    /// <summary>主题名清单（对齐引擎侧 ThemeCommand 序：auto 首位）— /theme 补全列表与配置校验消费。</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        AutoName,
        DarkName,
        LightName,
        LightDaltonizedName,
        DarkDaltonizedName,
        LightAnsiName,
        DarkAnsiName,
        CatppuccinName,
        TokyoNightName,
        NordName,
        RosePineName,
        GruvboxName,
    ];

    /// <summary>
    /// TASK416 — 主题 auto 是否跟随终端深浅色（TuiParam <c>ThemeSelection.AutoFollowTerminal</c>，默认 1）：
    /// 开 = 宿主启动/重载时经 OSC 11 探测终端背景色并按亮度判定 light/dark；关 = 不探测，仅按小时解析。
    /// 读取属性（非缓存字段），运行期环境变量覆盖可即时生效。
    /// </summary>
    public static bool AutoFollowTerminal => TuiParams.GetInt("ThemeSelection.AutoFollowTerminal") == 1;

    /// <summary>
    /// TASK416 — OSC 11 终端背景色探测超时毫秒（TuiParam <c>ThemeSelection.BackgroundQueryTimeoutMs</c>，默认 250）：
    /// 终端无应答超时返回 null，调用方回退按小时解析。
    /// </summary>
    public static int BackgroundQueryTimeoutMs => TuiParams.GetInt("ThemeSelection.BackgroundQueryTimeoutMs");

    /// <summary>
    /// auto 时段解析 — 6-18 点（含 6 不含 18）light，其余 dark。
    /// 唯一数据源（引擎 ApplyTheme / Host LoadThemeNameAsync 同规则收编 — 消费方禁重写小时判定）。
    /// </summary>
    /// <param name="hour">本地小时（0-23）。</param>
    /// <returns>解析后的主题名（light/dark）。</returns>
    public static string ResolveAutoName(int hour) =>
        hour is >= 6 and < 18 ? LightName : DarkName;

    /// <summary>
    /// auto 解析（TASK416 — 对齐 Kimi Code 2.11：终端深浅色优先于时段）：
    /// terminalIsLight 有值时直接按其判定（true→light / false→dark — 来自 OSC 11 背景色探测）；
    /// null（终端无应答/开关关闭）回退 <see cref="ResolveAutoName(int)"/> 按小时解析。
    /// </summary>
    /// <param name="hour">本地小时（0-23 — 仅回退分支消费）。</param>
    /// <param name="terminalIsLight">终端背景是否浅色（null = 未知）。</param>
    /// <returns>解析后的主题名（light/dark）。</returns>
    public static string ResolveAutoName(int hour, bool? terminalIsLight) =>
        terminalIsLight switch
        {
            true => LightName,
            false => DarkName,
            null => ResolveAutoName(hour),
        };

    /// <summary>
    /// 名称 → 色板（对齐基准 getTheme switch）。精确匹配（大小写敏感）；
    /// auto → 按当前本地时段解析（<see cref="ResolveAutoName(int, bool?)"/>，终端背景未知时回退小时）；
    /// 自适应主题名 → 按同一深浅判定取暗/亮变体；
    /// null/空/未知名/大小写不匹配 → Dark（基准 default 分支语义）。
    /// </summary>
    /// <param name="name">主题名（null 或未知名回退 Dark）。</param>
    /// <returns>解析出的色板实例（静态单例，无分配）。</returns>
    public static Theme Resolve(string? name) =>
        Resolve(name, DateTime.Now.Hour, null);

    /// <summary>
    /// 名称 → 色板（小时注入重载 — auto/自适应分支确定性测试；其余分支不消费 hour）。
    /// </summary>
    /// <param name="name">主题名。</param>
    /// <param name="hour">本地小时（0-23 — 仅 auto/自适应分支消费）。</param>
    /// <returns>解析出的色板实例。</returns>
    public static Theme Resolve(string? name, int hour) =>
        Resolve(name, hour, null);

    /// <summary>
    /// 名称 → 色板（TASK416 — 终端深浅色注入重载）：auto/自适应分支优先按 terminalIsLight 判定，
    /// null 回退按 hour（<see cref="ResolveAutoName(int, bool?)"/>）；其余分支不消费两个参数。
    /// </summary>
    /// <param name="name">主题名。</param>
    /// <param name="hour">本地小时（0-23 — 仅 auto/自适应回退分支消费）。</param>
    /// <param name="terminalIsLight">终端背景是否浅色（null = 未知，回退按小时）。</param>
    /// <returns>解析出的色板实例。</returns>
    public static Theme Resolve(string? name, int hour, bool? terminalIsLight) =>
        name switch
        {
            AutoName => Resolve(ResolveAutoName(hour, terminalIsLight), hour, terminalIsLight),
            LightName => Theme.Light,
            LightDaltonizedName => Theme.LightDaltonized,
            DarkDaltonizedName => Theme.DarkDaltonized,
            LightAnsiName => Theme.LightAnsi,
            DarkAnsiName => Theme.DarkAnsi,
            CatppuccinName => ResolveAdaptive(Theme.CatppuccinMocha, Theme.CatppuccinLatte, hour, terminalIsLight),
            TokyoNightName => ResolveAdaptive(Theme.TokyoNight, Theme.TokyoNightDay, hour, terminalIsLight),
            NordName => ResolveAdaptive(Theme.Nord, Theme.NordLight, hour, terminalIsLight),
            RosePineName => ResolveAdaptive(Theme.RosePine, Theme.RosePineDawn, hour, terminalIsLight),
            GruvboxName => ResolveAdaptive(Theme.GruvboxDark, Theme.GruvboxLight, hour, terminalIsLight),
            _ => Theme.Dark,
        };

    /// <summary>自适应主题深浅变体选择 — 终端浅色/白天取亮变体，其余取暗变体（判定规则同 auto）。</summary>
    private static Theme ResolveAdaptive(Theme dark, Theme light, int hour, bool? terminalIsLight) =>
        ResolveAutoName(hour, terminalIsLight) == LightName ? light : dark;
}
