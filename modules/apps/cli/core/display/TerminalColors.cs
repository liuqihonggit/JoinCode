
namespace JoinCode.Cli;

/// <summary>
/// 终端颜色常量 — CLI 模式下的 ANSI 颜色定义
/// </summary>
public static class TerminalColors {
    #region Brand

    /// <summary>JoinCode 品牌主色</summary>
    public static readonly RgbColor JoinCode = ToRgb(Theme.Dark.Claude);
    /// <summary>JoinCode 品牌主色微光色（高亮变体）</summary>
    public static readonly RgbColor JoinCodeShimmer = ToRgb(Theme.Dark.ClaudeShimmer);

    #endregion

    #region Spinner

    /// <summary>加载旋转器蓝色</summary>
    public static readonly RgbColor SpinnerBlue = ToRgb(Theme.Dark.ClaudeBlueForSystemSpinner);
    /// <summary>加载旋转器蓝色微光色（高亮变体）</summary>
    public static readonly RgbColor SpinnerBlueShimmer = ToRgb(Theme.Dark.ClaudeBlueShimmerForSystemSpinner);

    #endregion

    #region Permission / Suggestion

    /// <summary>权限提示颜色</summary>
    public static readonly RgbColor Permission = ToRgb(Theme.Dark.Permission);
    /// <summary>权限提示微光色（高亮变体）</summary>
    public static readonly RgbColor PermissionShimmer = ToRgb(Theme.Dark.PermissionShimmer);

    #endregion

    #region Semantic

    /// <summary>计划模式颜色</summary>
    public static readonly RgbColor PlanMode = ToRgb(Theme.Dark.PlanMode);
    /// <summary>IDE 集成模式颜色</summary>
    public static readonly RgbColor Ide = ToRgb(Theme.Dark.Ide);
    /// <summary>自动接受模式颜色</summary>
    public static readonly RgbColor AutoAccept = ToRgb(Theme.Dark.AutoAccept);
    /// <summary>合并模式颜色</summary>
    public static readonly RgbColor Merged = ToRgb(Theme.Dark.Merged);
    /// <summary>快速模式颜色</summary>
    public static readonly RgbColor FastMode = ToRgb(Theme.Dark.FastMode);
    /// <summary>快速模式微光色（高亮变体）</summary>
    public static readonly RgbColor FastModeShimmer = ToRgb(Theme.Dark.FastModeShimmer);

    #endregion

    #region Text

    /// <summary>默认文本颜色</summary>
    public static readonly RgbColor Text = ToRgb(Theme.Dark.Text);
    /// <summary>反色文本颜色</summary>
    public static readonly RgbColor InverseText = ToRgb(Theme.Dark.InverseText);
    /// <summary>非激活状态文本颜色</summary>
    public static readonly RgbColor Inactive = ToRgb(Theme.Dark.Inactive);
    /// <summary>非激活状态文本微光色（高亮变体）</summary>
    public static readonly RgbColor InactiveShimmer = ToRgb(Theme.Dark.InactiveShimmer);
    /// <summary>柔和文本颜色（低对比度）</summary>
    public static readonly RgbColor Subtle = ToRgb(Theme.Dark.Subtle);
    /// <summary>记忆提示文本颜色</summary>
    public static readonly RgbColor Remember = ToRgb(Theme.Dark.Remember);
    /// <summary>默认背景颜色</summary>
    public static readonly RgbColor Background = new(0, 0, 0);

    #endregion

    #region Status

    /// <summary>成功状态颜色</summary>
    public static readonly RgbColor StatusSuccess = ToRgb(Theme.Dark.Success);
    /// <summary>错误状态颜色</summary>
    public static readonly RgbColor StatusError = ToRgb(Theme.Dark.Error);
    /// <summary>警告状态颜色</summary>
    public static readonly RgbColor StatusWarning = ToRgb(Theme.Dark.Warning);
    /// <summary>警告状态微光色（高亮变体）</summary>
    public static readonly RgbColor StatusWarningShimmer = ToRgb(Theme.Dark.WarningShimmer);

    #endregion

    #region Prompt Border

    /// <summary>提示框边框颜色</summary>
    public static readonly RgbColor PromptBorder = ToRgb(Theme.Dark.PromptBorder);
    /// <summary>提示框边框微光色（高亮变体）</summary>
    public static readonly RgbColor PromptBorderShimmer = ToRgb(Theme.Dark.PromptBorderShimmer);

    #endregion

    #region Bash

    /// <summary>Bash 消息边框颜色</summary>
    public static readonly RgbColor BashBorder = ToRgb(Theme.Dark.BashBorder);
    /// <summary>Bash 消息背景颜色</summary>
    public static readonly RgbColor BashMessageBackground = ToRgb(Theme.Dark.BashMessageBackgroundColor);

    #endregion

    #region Diff

    /// <summary>差异对比中新增行的颜色</summary>
    public static readonly RgbColor DiffAdded = ToRgb(Theme.Dark.DiffAdded);
    /// <summary>差异对比中删除行的颜色</summary>
    public static readonly RgbColor DiffRemoved = ToRgb(Theme.Dark.DiffRemoved);
    /// <summary>差异对比中新增行的暗色（未聚焦变体）</summary>
    public static readonly RgbColor DiffAddedDimmed = ToRgb(Theme.Dark.DiffAddedDimmed);
    /// <summary>差异对比中删除行的暗色（未聚焦变体）</summary>
    public static readonly RgbColor DiffRemovedDimmed = ToRgb(Theme.Dark.DiffRemovedDimmed);
    /// <summary>差异对比中新增单词的颜色（行内高亮）</summary>
    public static readonly RgbColor DiffAddedWord = ToRgb(Theme.Dark.DiffAddedWord);
    /// <summary>差异对比中删除单词的颜色（行内高亮）</summary>
    public static readonly RgbColor DiffRemovedWord = ToRgb(Theme.Dark.DiffRemovedWord);

    #endregion

    #region SubAgent

    /// <summary>子代理红色标识</summary>
    public static readonly RgbColor SubAgentRed = ToRgb(Theme.Dark.RedForSubagentsOnly);
    /// <summary>子代理蓝色标识</summary>
    public static readonly RgbColor SubAgentBlue = ToRgb(Theme.Dark.BlueForSubagentsOnly);
    /// <summary>子代理绿色标识</summary>
    public static readonly RgbColor SubAgentGreen = ToRgb(Theme.Dark.GreenForSubagentsOnly);
    /// <summary>子代理黄色标识</summary>
    public static readonly RgbColor SubAgentYellow = ToRgb(Theme.Dark.YellowForSubagentsOnly);
    /// <summary>子代理紫色标识</summary>
    public static readonly RgbColor SubAgentPurple = ToRgb(Theme.Dark.PurpleForSubagentsOnly);
    /// <summary>子代理橙色标识</summary>
    public static readonly RgbColor SubAgentOrange = ToRgb(Theme.Dark.OrangeForSubagentsOnly);
    /// <summary>子代理粉色标识</summary>
    public static readonly RgbColor SubAgentPink = ToRgb(Theme.Dark.PinkForSubagentsOnly);
    /// <summary>子代理青色标识</summary>
    public static readonly RgbColor SubAgentCyan = ToRgb(Theme.Dark.CyanForSubagentsOnly);

    #endregion

    #region Rainbow

    /// <summary>彩虹色系 — 红色</summary>
    public static readonly RgbColor RainbowRed = ToRgb(Theme.Dark.RainbowRed);
    /// <summary>彩虹色系 — 橙色</summary>
    public static readonly RgbColor RainbowOrange = ToRgb(Theme.Dark.RainbowOrange);
    /// <summary>彩虹色系 — 黄色</summary>
    public static readonly RgbColor RainbowYellow = ToRgb(Theme.Dark.RainbowYellow);
    /// <summary>彩虹色系 — 绿色</summary>
    public static readonly RgbColor RainbowGreen = ToRgb(Theme.Dark.RainbowGreen);
    /// <summary>彩虹色系 — 蓝色</summary>
    public static readonly RgbColor RainbowBlue = ToRgb(Theme.Dark.RainbowBlue);
    /// <summary>彩虹色系 — 靛色</summary>
    public static readonly RgbColor RainbowIndigo = ToRgb(Theme.Dark.RainbowIndigo);
    /// <summary>彩虹色系 — 紫色</summary>
    public static readonly RgbColor RainbowViolet = ToRgb(Theme.Dark.RainbowViolet);
    /// <summary>彩虹色系 — 红色微光色（高亮变体）</summary>
    public static readonly RgbColor RainbowRedShimmer = ToRgb(Theme.Dark.RainbowRedShimmer);
    /// <summary>彩虹色系 — 橙色微光色（高亮变体）</summary>
    public static readonly RgbColor RainbowOrangeShimmer = ToRgb(Theme.Dark.RainbowOrangeShimmer);
    /// <summary>彩虹色系 — 黄色微光色（高亮变体）</summary>
    public static readonly RgbColor RainbowYellowShimmer = ToRgb(Theme.Dark.RainbowYellowShimmer);
    /// <summary>彩虹色系 — 绿色微光色（高亮变体）</summary>
    public static readonly RgbColor RainbowGreenShimmer = ToRgb(Theme.Dark.RainbowGreenShimmer);
    /// <summary>彩虹色系 — 蓝色微光色（高亮变体）</summary>
    public static readonly RgbColor RainbowBlueShimmer = ToRgb(Theme.Dark.RainbowBlueShimmer);
    /// <summary>彩虹色系 — 靛色微光色（高亮变体）</summary>
    public static readonly RgbColor RainbowIndigoShimmer = ToRgb(Theme.Dark.RainbowIndigoShimmer);
    /// <summary>彩虹色系 — 紫色微光色（高亮变体）</summary>
    public static readonly RgbColor RainbowVioletShimmer = ToRgb(Theme.Dark.RainbowVioletShimmer);

    #endregion

    #region TUI V2 / Message Backgrounds

    /// <summary>Clawd 主体颜色</summary>
    public static readonly RgbColor ClawdBody = ToRgb(Theme.Dark.ClawdBody);
    /// <summary>Clawd 背景颜色</summary>
    public static readonly RgbColor ClawdBackground = ToRgb(Theme.Dark.ClawdBackground);
    /// <summary>用户消息背景颜色</summary>
    public static readonly RgbColor UserMessageBackground = ToRgb(Theme.Dark.UserMessageBackground);
    /// <summary>用户消息背景悬停颜色（高亮变体）</summary>
    public static readonly RgbColor UserMessageBackgroundHover = ToRgb(Theme.Dark.UserMessageBackgroundHover);
    /// <summary>消息操作区背景颜色</summary>
    public static readonly RgbColor MessageActionsBackground = ToRgb(Theme.Dark.MessageActionsBackground);
    /// <summary>选中文本背景颜色</summary>
    public static readonly RgbColor SelectionBackground = ToRgb(Theme.Dark.SelectionBg);
    /// <summary>记忆面板背景颜色</summary>
    public static readonly RgbColor MemoryBackground = ToRgb(Theme.Dark.MemoryBackgroundColor);

    #endregion

    #region Rate Limit

    /// <summary>速率限制进度条已用部分颜色</summary>
    public static readonly RgbColor RateLimitFill = ToRgb(Theme.Dark.RateLimitFill);
    /// <summary>速率限制进度条剩余部分颜色</summary>
    public static readonly RgbColor RateLimitEmpty = ToRgb(Theme.Dark.RateLimitEmpty);

    #endregion

    #region Brief Labels

    /// <summary>简要标签"你"（用户）的颜色</summary>
    public static readonly RgbColor BriefLabelYou = ToRgb(Theme.Dark.BriefLabelYou);
    /// <summary>简要标签"Claude"（助手）的颜色</summary>
    public static readonly RgbColor BriefLabelClaude = ToRgb(Theme.Dark.BriefLabelClaude);

    #endregion

    #region Search

    /// <summary>搜索匹配项高亮颜色</summary>
    public static readonly RgbColor SearchMatch = new(255, 215, 0);
    /// <summary>搜索当前匹配项高亮颜色</summary>
    public static readonly RgbColor SearchMatchCurrent = new(255, 165, 0);

    #endregion

    #region Misc

    /// <summary>专业风格蓝色</summary>
    public static readonly RgbColor ProfessionalBlue = ToRgb(Theme.Dark.ProfessionalBlue);
    /// <summary>Chrome 风格黄色</summary>
    public static readonly RgbColor ChromeYellow = ToRgb(Theme.Dark.ChromeYellow);

    #endregion

    #region Backward-Compatible String Properties

    /// <summary>主色 ANSI 前景转义字符串</summary>
    public static string Primary => JoinCode.ToAnsiFg();
    /// <summary>强调色 ANSI 前景转义字符串</summary>
    public static string Accent => Permission.ToAnsiFg();
    /// <summary>次要色 ANSI 前景转义字符串</summary>
    public static string Secondary => Permission.ToAnsiFg();
    /// <summary>分隔线 ANSI 前景转义字符串</summary>
    public static string Divider => Subtle.ToAnsiFg();
    /// <summary>柔和色 ANSI 前景转义字符串</summary>
    public static string Muted => Inactive.ToAnsiFg();
    /// <summary>成功色 ANSI 前景转义字符串</summary>
    public static string Success => StatusSuccess.ToAnsiFg();
    /// <summary>警告色 ANSI 前景转义字符串</summary>
    public static string Warning => StatusWarning.ToAnsiFg();
    /// <summary>错误色 ANSI 前景转义字符串</summary>
    public static string Error => StatusError.ToAnsiFg();
    /// <summary>信息色 ANSI 前景转义字符串</summary>
    public static string Info => PlanMode.ToAnsiFg();

    #endregion

    /// <summary>NativeTui 颜色 → CLI RgbColor — 色值唯一来源为 Theme.Dark。</summary>
    private static RgbColor ToRgb(Color color) => new(color.R, color.G, color.B);
}
