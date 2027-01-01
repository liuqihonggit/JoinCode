namespace NativeTui.Core.Terminal;

/// <summary>
/// 终端背景色判定（TASK416 — 对齐 Kimi Code 2.11 主题 auto 跟随终端深浅色）：
/// 解析 OSC 11 背景色应答负载（形如 <c>11;rgb:rrrr/gggg/bbbb</c>，通道 1-4 位十六进制）→
/// 按 ITU-R BT.709 相对亮度加权判定浅色/深色背景。非法负载返回 null（调用方回退按小时解析）。
/// </summary>
public static class TerminalBackground
{
    /// <summary>浅色背景亮度阈值（0-1 相对亮度；&gt; 0.5 视为浅色背景 → light 色板）。</summary>
    private const double LightLuminanceThreshold = 0.5;

    /// <summary>判定 OSC 11 应答负载是否为浅色背景：true = 浅色背景（light 主题），false = 深色背景（dark 主题），
    /// null = 负载缺失/非法（无法判定，调用方回退按小时解析）。</summary>
    /// <param name="payload">OSC 应答文本段（可带 "11;" 前缀，如 "11;rgb:0000/0000/0000"）。</param>
    /// <returns>是否浅色背景；无法解析为 null。</returns>
    public static bool? TryIsLight(string? payload)
    {
        if (TryParseRgb(payload) is not var (red, green, blue))
        {
            return null;
        }

        // BT.709 亮度加权（红 0.2126 / 绿 0.7152 / 蓝 0.0722 — 与常见终端背景色感知一致）
        var luminance = (0.2126 * red) + (0.7152 * green) + (0.0722 * blue);
        return luminance > LightLuminanceThreshold;
    }

    /// <summary>解析 "rgb:r/g/b" 三通道为 0-1 归一化值；形态不符返回 null。</summary>
    private static (double Red, double Green, double Blue)? TryParseRgb(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return null;
        }

        var text = payload.Trim().TrimEnd('\u0007', '\u001b', '\\');
        var rgbIndex = text.IndexOf("rgb:", StringComparison.OrdinalIgnoreCase);
        if (rgbIndex < 0)
        {
            return null;
        }

        var parts = text[(rgbIndex + 4)..].Split('/');
        if (parts.Length != 3
            || !TryParseChannel(parts[0], out var red)
            || !TryParseChannel(parts[1], out var green)
            || !TryParseChannel(parts[2], out var blue))
        {
            return null;
        }

        return (red, green, blue);
    }

    /// <summary>单通道十六进制 → 0-1 归一化（1-4 位；按位宽最大值归一，如 ff→1、ffff→1、80→0.502）。</summary>
    private static bool TryParseChannel(string raw, out double value)
    {
        value = 0;
        var hex = raw.Trim();
        if (hex.Length is < 1 or > 4)
        {
            return false;
        }

        if (!int.TryParse(hex, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var digits))
        {
            return false;
        }

        var max = (1 << (4 * hex.Length)) - 1;
        value = (double)digits / max;
        return true;
    }
}
