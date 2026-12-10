namespace NativeTui.Core.Repl;

/// <summary>对话框逐行渲染的布局辅助 — 把 frame 的某一行切成 1 行高的子矩形。</summary>
internal static class DialogLayout {
    internal static Rect RowFrame(Rect frame, int row) => frame with { Y = row, Height = 1 };
}