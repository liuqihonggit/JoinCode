namespace NativeTui.Host;

/// <summary>工作区文件加载器（TASK407 — 宿主侧 IO：读文本/代码、解码 PNG 图片；Core 只消费结果）。</summary>
internal static class WorkspaceFileLoader
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".ico",
    };

    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".py", ".json", ".yml", ".yaml",
        ".xml", ".css", ".scss", ".html", ".htm", ".sh", ".ps1", ".psm1", ".bat", ".cmd",
        ".cpp", ".cc", ".c", ".h", ".hpp", ".java", ".kt", ".go", ".rs", ".rb", ".php",
        ".sql", ".toml", ".ini", ".cfg", ".csproj", ".props", ".targets", ".sln", ".lua",
    };

    /// <summary>按路径加载工作区文件预览内容。</summary>
    public static WorkspaceFileLoadResult Load(string argument)
    {
        if (string.IsNullOrWhiteSpace(argument))
        {
            return new WorkspaceFileLoadResult(false, Error: "路径为空");
        }

        string resolved;
        try
        {
            resolved = Path.GetFullPath(argument);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new WorkspaceFileLoadResult(false, Error: $"路径非法：{ex.Message}");
        }

        if (!File.Exists(resolved))
        {
            return new WorkspaceFileLoadResult(false, Error: $"文件不存在：{argument}");
        }

        var suffix = Path.GetExtension(resolved);
        if (ImageExtensions.Contains(suffix))
        {
            return LoadImage(resolved, suffix);
        }

        try
        {
            var info = new FileInfo(resolved);
            var maxTextBytes = WorkspaceController.MaxTextBytes;
            if (info.Length > maxTextBytes)
            {
                return new WorkspaceFileLoadResult(false, Error: $"文件过大（{info.Length / 1024} KB，文本预览上限 {maxTextBytes / 1024} KB）");
            }
            var bytes = File.ReadAllBytes(resolved);
            if (Array.IndexOf(bytes, (byte)0) >= 0)
            {
                return new WorkspaceFileLoadResult(false, Error: "二进制文件不支持文本预览（仅支持 PNG 图片与 UTF-8 文本）");
            }
            var text = Encoding.UTF8.GetString(bytes);
            if (text.Length > 0 && text[0] == '\uFEFF')
            {
                text = text[1..];
            }
            return new WorkspaceFileLoadResult(true, IsCode: CodeExtensions.Contains(suffix), Text: text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new WorkspaceFileLoadResult(false, Error: ex.Message);
        }
    }

    private static WorkspaceFileLoadResult LoadImage(string resolved, string suffix)
    {
        if (!string.Equals(suffix, ".png", StringComparison.OrdinalIgnoreCase))
        {
            return new WorkspaceFileLoadResult(false, Error: $"暂不支持 {suffix} 图片预览（当前支持 PNG）");
        }

        try
        {
            var info = new FileInfo(resolved);
            var maxImageBytes = WorkspaceController.MaxImageBytes;
            if (info.Length > maxImageBytes)
            {
                return new WorkspaceFileLoadResult(false, Error: $"图片过大（{info.Length / 1024} KB，上限 {maxImageBytes / 1024} KB）");
            }
            var bytes = File.ReadAllBytes(resolved);
            var image = WorkspacePngDecoder.TryDecode(bytes, out var error);
            return image is null
                ? new WorkspaceFileLoadResult(false, Error: error ?? "PNG 解码失败")
                : new WorkspaceFileLoadResult(true, Image: image);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new WorkspaceFileLoadResult(false, Error: ex.Message);
        }
    }
}
