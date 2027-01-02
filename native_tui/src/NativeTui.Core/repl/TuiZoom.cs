namespace NativeTui.Core.Repl;

/// <summary>
/// TUI 界面密度缩放控制器（TASK426 — Ctrl+鼠标滚轮）：Windows Terminal 在鼠标上报开启后把
/// Ctrl+滚轮以 SGR b=80/81（带 Ctrl 位 0x10）转发给应用，不会自行缩放字体；应用据此调整「内容密度」。
/// 终端 cell 网格无法逐段改真实字号，故缩放体现为既有 <see cref="TuiSpacing"/> 留白栅格的统一档位变化
/// （紧凑 ↔ 宽松），不伪造字体大小。运行期偏移为会话级（不落盘），初始基准读 <c>Zoom.DensityLevel</c>。
/// </summary>
public static class TuiZoom
{
    /// <summary>档位下界（极紧凑）。</summary>
    public static int MinLevel => -2;

    /// <summary>档位上界（超宽松）。</summary>
    public static int MaxLevel => 2;

    private static int _offset;

    /// <summary>基准档位（Zoom.DensityLevel，默认 0；环境变量可覆盖初始密度）。</summary>
    public static int BaseLevel => Math.Clamp(TuiParams.GetInt("Zoom.DensityLevel"), MinLevel, MaxLevel);

    /// <summary>当前生效档位 = 基准 + 会话偏移，钳制在 [-2, 2]（全局静态 — 输入事件与渲染线程必须看到同一档位）。</summary>
    public static int Level => Math.Clamp(BaseLevel + Volatile.Read(ref _offset), MinLevel, MaxLevel);

    /// <summary>当前密度对 <see cref="TuiSpacing"/> 各 token 的统一偏移量（标准档 = 0）。</summary>
    public static int DensityOffset => Level;

    /// <summary>Ctrl+滚轮密度缩放开关（Interaction.CtrlWheelZoom，默认 1；0 = 回退旧行为：Ctrl+滚轮当普通滚轮滚动主视图）。</summary>
    public static bool CtrlWheelEnabled => TuiParams.GetInt("Interaction.CtrlWheelZoom") == 1;

    /// <summary>当前档位的中文名称（提示条用）。</summary>
    public static string LevelLabel => Level switch
    {
        <= -2 => "极紧凑",
        -1 => "紧凑",
        0 => "标准",
        1 => "宽松",
        _ => "超宽松",
    };

    /// <summary>按步进方向调整档位（+1 = 滚轮上/放大留白，-1 = 滚轮下/收紧留白）；达到边界返回 false。</summary>
    public static bool Step(int delta)
    {
        var baseLevel = BaseLevel;
        var current = Math.Clamp(baseLevel + Volatile.Read(ref _offset), MinLevel, MaxLevel);
        var next = Math.Clamp(current + delta, MinLevel, MaxLevel);
        Volatile.Write(ref _offset, next - baseLevel);
        return next != current;
    }

    /// <summary>把当前会话偏移复位到基准档（测试与未来的重置入口使用）。</summary>
    public static void Reset() => Volatile.Write(ref _offset, 0);

    /// <summary>当前密度调整后的提示条文案。</summary>
    public static string StepNotice()
    {
        var level = Level;
        var sign = level > 0 ? $"+{level}" : level.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return level == 0
            ? "界面密度 · 标准（0）"
            : $"界面密度 · {LevelLabel}（{sign}）";
    }
}
