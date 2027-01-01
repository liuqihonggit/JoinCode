namespace NativeTui.Core.Repl;

/// <summary>工作区标签页类型（TASK407 — 文档/代码/图片/子代理转录）。</summary>
public enum WorkspaceTabKind
{
    /// <summary>文档。</summary>
    Document,
    /// <summary>代码。</summary>
    Code,
    /// <summary>图片（PNG 解码后以真彩色半块字符预览）。</summary>
    Image,
    /// <summary>子代理转录并排视图。</summary>
    Subagent,
}

/// <summary>工作区图片数据（RGBA 像素，row-major）。</summary>
/// <param name="Width">像素宽。</param>
/// <param name="Height">像素高。</param>
/// <param name="Rgba">RGBA 字节数组（长度 = Width*Height*4）。</param>
public sealed record WorkspaceImageData(int Width, int Height, byte[] Rgba);

/// <summary>工作区标签页（同一文件重复打开复用既有页面）。</summary>
/// <param name="Title">标题（文件名或子代理名）。</param>
/// <param name="Kind">页面类型。</param>
/// <param name="SourcePath">来源路径（子代理页为 null）。</param>
/// <param name="Lines">文本行（文档/代码/子代理转录；图片页为空）。</param>
/// <param name="Image">图片像素（仅图片页）。</param>
/// <param name="Message">错误/提示文案（为 null 时正常显示内容）。</param>
public sealed record WorkspaceTab(
    string Title,
    WorkspaceTabKind Kind,
    string? SourcePath = null,
    IReadOnlyList<string>? Lines = null,
    WorkspaceImageData? Image = null,
    string? Message = null);

/// <summary>工作区文件加载结果（宿主注入回调返回 — Core 不做 IO）。</summary>
/// <param name="Success">是否加载成功。</param>
/// <param name="IsCode">是否按代码页呈现（扩展名/内容启发式由调用方决定）。</param>
/// <param name="Text">文本内容（非图片）。</param>
/// <param name="Image">图片像素（PNG）。</param>
/// <param name="Error">失败原因。</param>
public sealed record WorkspaceFileLoadResult(
    bool Success,
    bool IsCode = false,
    string? Text = null,
    WorkspaceImageData? Image = null,
    string? Error = null);

/// <summary>工作区渲染数据投影（ReplShell 每帧从 WorkspaceController 投影）。</summary>
/// <param name="Tabs">全部标签页标题。</param>
/// <param name="ActiveIndex">当前活动页索引。</param>
/// <param name="Title">当前页标题。</param>
/// <param name="Kind">当前页类型。</param>
/// <param name="Lines">当前页已按面板宽度折行的文本行。</param>
/// <param name="Image">当前页图片。</param>
/// <param name="Message">提示/错误文案（非 null 时替代内容渲染）。</param>
/// <param name="ScrollOffset">当前页滚动偏移。</param>
/// <param name="MaxScroll">当前页最大滚动偏移。</param>
public sealed record WorkspaceScreenData(
    IReadOnlyList<string> Tabs,
    int ActiveIndex,
    string Title,
    WorkspaceTabKind Kind,
    IReadOnlyList<string> Lines,
    WorkspaceImageData? Image,
    string? Message,
    int ScrollOffset,
    int MaxScroll);
