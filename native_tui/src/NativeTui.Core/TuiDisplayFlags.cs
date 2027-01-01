namespace NativeTui.Core;

/// <summary>启动 banner 样式档位（<see cref="TuiDisplayFlags.BannerStyle"/> 的取值）。</summary>
public enum BannerLogoStyle
{
    /// <summary>半块像素字标「JCC」，行色沿主题渐变（默认）。</summary>
    Wordmark,

    /// <summary>旧的 clawd 图形（象限块）。</summary>
    Classic,

    /// <summary>不画 logo，信息列从最左开始。</summary>
    Off,
}

/// <summary>输入框边框样式档位（<see cref="TuiDisplayFlags.InputBorderStyle"/> 的取值，TASK418 P-06）。</summary>
public enum InputBorderStyle
{
    /// <summary>plain（默认）：上下全宽 ─ 规则线，左右无竖线（现状字节形态）。</summary>
    Plain,

    /// <summary>round：完整圆角框 ╭─╮│╰╯，左右各 1 列，文本区缩进 1 列。</summary>
    Round,
}

/// <summary>
/// TUI 显示层开关门面 — 仅服务渲染/输入宿主（鼠标追踪、hover、点击展开）。
/// <para>
/// 这些开关是终端渲染框架的局部配置，不是跨层功能开关：跨层开关统一走
/// <c>JoinCode.Abstractions.Configuration.FeatureFlags.JccFeatureFlags</c>。
/// NativeTui.Core 保持零 ProjectReference，因此不引用 abstractions。
/// </para>
/// <para>
/// 三态语义：1/true/yes/on=启用，0/false/no/off=关闭，未设置取默认值。
/// 默认启用鼠标追踪 — 应用内选区高亮（反色叠加，不需要 Shift）+ hover 高亮 + 点击进第二屏。
/// <c>JCC_NO_MOUSE_TRACKING=1</c> 禁用追踪走 OSC 8 超链接模式（终端原生选区 + OSC 8 hover/点击）。
/// </para>
/// </summary>
public static class TuiDisplayFlags
{
    /// <summary>鼠标追踪模式（DEC 1000/1002/1003/1006）启用。
    /// 默认启用；<c>JCC_NO_MOUSE_TRACKING=1</c> 禁用（OSC 8 模式）；
    /// <c>JCC_FORCE_MOUSE_TRACKING=1</c> 强制启用（与 JCC_NO_MOUSE_TRACKING 互斥，FORCE 优先）。</summary>
    public static bool MouseTrackingEnabled
    {
        get
        {
            if (IsFlagSet("JCC_FORCE_MOUSE_TRACKING")) return true;
            if (IsFlagSet("JCC_NO_MOUSE_TRACKING")) return false;
            return true;
        }
    }

    /// <summary>hover 高亮启用。
    /// OSC 8 模式：终端原生下划线（常量链接标识）；鼠标追踪模式：Move 事件驱动 IsHovered。
    /// <c>JCC_NO_HOVER</c> 设置时禁用。默认启用。</summary>
    public static bool HoverHighlightEnabled => !IsFlagSet("JCC_NO_HOVER");

    /// <summary>点击展开 PromptContextItem 第二屏启用（鼠标追踪模式 — Press 事件分派）。
    /// <c>JCC_NO_CLICK_EXPAND</c> 设置时禁用。默认启用。</summary>
    public static bool ClickExpandEnabled => !IsFlagSet("JCC_NO_CLICK_EXPAND");

    /// <summary>spinner 行阶段状态提示（压缩进行中等）启用。
    /// <c>JCC_NO_STATUS_MESSAGE=1</c> 设置时禁用；事件仍被消费，只是不改 spinner 文案。默认启用。</summary>
    public static bool StatusMessageEnabled => !IsFlagSet("JCC_NO_STATUS_MESSAGE");

    /// <summary>启动 banner 样式（<c>JCC_TUI_BANNER</c>）：wordmark（默认，半块字标）/ classic（旧 clawd 图形）/ off（不画 logo）。
    /// 未设置或无法识别取默认。</summary>
    public static BannerLogoStyle BannerStyle
    {
        get
        {
            var value = Environment.GetEnvironmentVariable("JCC_TUI_BANNER")?.Trim().ToLowerInvariant();
            return value switch
            {
                "classic" => BannerLogoStyle.Classic,
                "off" or "none" => BannerLogoStyle.Off,
                _ => BannerLogoStyle.Wordmark,
            };
        }
    }

    /// <summary>字标行渐变启用。<c>JCC_NO_LOGO_GRADIENT=1</c> 设置时禁用（全行单色 ClawdBody）。默认启用。</summary>
    public static bool LogoGradientEnabled => !IsFlagSet("JCC_NO_LOGO_GRADIENT");

    /// <summary>输入框边框样式档（<c>JCC_TUI_INPUT_BORDER</c>，TASK418 P-06）：plain（默认，现状上下横线）/ round（完整圆角框，左右各 1 列）。
    /// 未设置或无法识别取默认 plain；高度公式不变（视觉行数 + 2），round 档仅左右各占 1 列宽。</summary>
    public static InputBorderStyle InputBorderStyle
    {
        get
        {
            var value = Environment.GetEnvironmentVariable("JCC_TUI_INPUT_BORDER")?.Trim().ToLowerInvariant();
            return value == "round" ? InputBorderStyle.Round : InputBorderStyle.Plain;
        }
    }

    /// <summary>启动摘要详细档（<c>JCC_TUI_VERBOSE_STARTUP=1</c>）：在字标下方展开配置入口 / 扩展目录 / 状态缓存 / README 地图四行摘要。
    /// 默认档（TASK417）：首屏字标上方零说明行；配置/地图入口收进 footer 右下常驻短提示（「配置 /config · 配置地图 /config guide」）。</summary>
    public static bool StartupSummaryVerbose => IsFlagSet("JCC_TUI_VERBOSE_STARTUP");

    /// <summary>启动 banner 上留白启用。<c>JCC_NO_BANNER_MARGIN=1</c> 设置时关闭（banner 顶格，回到旧行为）。默认启用。</summary>
    public static bool BannerMarginEnabled => !IsFlagSet("JCC_NO_BANNER_MARGIN");

    private static bool IsFlagSet(string envVar)
    {
        var value = Environment.GetEnvironmentVariable(envVar);
        if (string.IsNullOrEmpty(value)) return false;
        return value.Equals("1", StringComparison.Ordinal)
            || value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }
}
