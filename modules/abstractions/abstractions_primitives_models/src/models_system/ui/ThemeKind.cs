namespace JoinCode.Abstractions.UI;

/// <summary>
/// UI 主题种类 — 对齐 TS ThemePicker.tsx themeOptions
///
/// 主题值映射:
/// - Auto: 跟随终端默认主题
/// - Dark/Light: 基础明暗主题
/// - DarkDaltonized/LightDaltonized: 色盲友好主题
/// - DarkAnsi/LightAnsi: 仅 ANSI 颜色主题(兼容性回退)
/// - Catppuccin/TokyoNight/Nord/RosePine/Gruvbox: 自适应深浅主题(终端深浅/时段选变体)
///
/// 使用说明:
/// - 通过 <see cref="ThemeKindExtensions.ToValue"/> 获取字符串
/// - 通过 <see cref="ThemeKindExtensions.FromValue"/> 解析字符串
/// - 通过 <see cref="ThemeKindExtensions.IsDefined"/> 验证枚举值
/// </summary>
public enum ThemeKind {
    /// <summary>跟随终端默认主题</summary>
    [EnumValue("auto")] Auto,

    /// <summary>深色模式</summary>
    [EnumValue("dark")] Dark,

    /// <summary>浅色模式</summary>
    [EnumValue("light")] Light,

    /// <summary>深色模式(色盲友好)</summary>
    [EnumValue("dark-daltonized")] DarkDaltonized,

    /// <summary>浅色模式(色盲友好)</summary>
    [EnumValue("light-daltonized")] LightDaltonized,

    /// <summary>深色模式(仅 ANSI 颜色)</summary>
    [EnumValue("dark-ansi")] DarkAnsi,

    /// <summary>浅色模式(仅 ANSI 颜色)</summary>
    [EnumValue("light-ansi")] LightAnsi,

    /// <summary>Catppuccin 自适应主题(暗 Mocha / 亮 Latte)</summary>
    [EnumValue("catppuccin")] Catppuccin,

    /// <summary>Tokyo Night 自适应主题(暗 Tokyo Night / 亮 Day)</summary>
    [EnumValue("tokyo-night")] TokyoNight,

    /// <summary>Nord 自适应主题(暗 Polar Night / 亮 Snow Storm)</summary>
    [EnumValue("nord")] Nord,

    /// <summary>Rosé Pine 自适应主题(暗 Main / 亮 Dawn)</summary>
    [EnumValue("rose-pine")] RosePine,

    /// <summary>Gruvbox 自适应主题(暗 Dark / 亮 Light)</summary>
    [EnumValue("gruvbox")] Gruvbox,
}