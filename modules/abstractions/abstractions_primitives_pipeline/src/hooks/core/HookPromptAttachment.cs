namespace JoinCode.Abstractions.Hooks;

/// <summary>UserPromptSubmit hook 输入里的附件 — 随 prompt 发送的图片 / 文档（图片带文件路径）。</summary>
/// <param name="Name">附件名（文件名或显示名）。</param>
/// <param name="Media">媒体类别（image / document 等）。</param>
/// <param name="FileReference">图片的本地文件路径（文档可为 null）。</param>
public sealed record HookPromptAttachment(string Name, string Media, string? FileReference);
