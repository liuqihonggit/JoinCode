namespace JoinCode.Abstractions.Interfaces;

public sealed record LineRangeEditRequest {
    /// <summary>获取文件路径。</summary>
    public string FilePath { get; }
    /// <summary>获取起始行号。</summary>
    public int StartLine { get; }
    /// <summary>获取结束行号。</summary>
    public int EndLine { get; }
    /// <summary>获取新内容。</summary>
    public string NewContent { get; }

    /// <summary>构造行号范围编辑请求。</summary>
    public LineRangeEditRequest(string filePath, int startLine, int endLine, string newContent) {
        FilePath = filePath;
        StartLine = startLine;
        EndLine = endLine;
        NewContent = newContent;
    }
}
