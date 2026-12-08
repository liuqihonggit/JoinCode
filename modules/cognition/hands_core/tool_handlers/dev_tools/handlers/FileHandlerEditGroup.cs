namespace Tools.Handlers;

/// <summary>文件工具 — 编辑/补丁相关依赖组。</summary>
public sealed record FileHandlerEditGroup {
    /// <summary>FileEditLogic 依赖。</summary>
    public FileEditLogic? FileEditLogic { get; init; }
    /// <summary>SnipLogic 依赖。</summary>
    public SnipLogic? SnipLogic { get; init; }
    /// <summary>ApplyPatchLogic 依赖。</summary>
    public ApplyPatchLogic? ApplyPatchLogic { get; init; }
    /// <summary>FileOperationConfig 依赖。</summary>
    public FileOperationConfig? FileOperationConfig { get; init; }
}
