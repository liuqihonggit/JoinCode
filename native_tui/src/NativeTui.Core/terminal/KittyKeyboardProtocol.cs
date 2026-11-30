namespace NativeTui.Core.Terminal;

/// <summary>
/// Kitty 键盘协议（CSI u）启用策略 — Windows Terminal 在缺省编码下把 ctrl+shift+字母
/// 折叠成 ctrl+字母（命令面板/查找解绑也到不了应用），物理 ctrl+shift+p / ctrl+shift+f
/// 快捷键不可达。kitty 协议 flags=1（消歧义）让 WT 以 CSI-u 上报带修饰的按键，
/// KeyPressParser 已支持该形态（TASK147 ConPTY 直喂同序列验证）。
/// 仅 WT（WT_SESSION 非空）启用，其余终端保持旧编码零变化。
/// </summary>
public static class KittyKeyboardProtocol
{
    /// <summary>push flags=1（消歧义）— 进入 raw 模式后发射。</summary>
    public const string EnableDisambiguate = "\u001b[>1u";

    /// <summary>pop — 退出/崩溃兜底路径对称关闭。</summary>
    public const string Disable = "\u001b[<u";

    /// <summary>是否启用（纯函数 — 宿主从环境取值注入，Core 不读环境）。</summary>
    public static bool ShouldEnable(string? wtSession) => !string.IsNullOrEmpty(wtSession);
}