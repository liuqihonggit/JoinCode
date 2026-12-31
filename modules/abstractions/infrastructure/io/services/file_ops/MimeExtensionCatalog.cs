namespace Infrastructure.IO.Services.FileOps;

/// <summary>
/// MIME类型到文件扩展名映射边界适配器 — 委托 <see cref="MimeType"/> / <see cref="FileExtension"/> 的单数据源映射，
/// 覆盖PDF、Office全家桶、音视频、图片、压缩包等常见类型，未知返回 bin。
/// 所有消费方必须委托本类，禁止本地硬编码映射表。
/// </summary>
public static class MimeExtensionCatalog {
    /// <summary>
    /// 根据MIME类型获取文件扩展名（不含点号）
    /// </summary>
    /// <param name="mimeType">MIME 类型字符串，可包含 charset 参数。大小写不敏感。</param>
    /// <returns>对应的文件扩展名（不含点号），未知或空类型返回 "bin"。</returns>
    public static string GetExtension(string? mimeType) {
        if (!TryGetExtension(mimeType, out var ext))
            return "bin";
        return ext;
    }

    /// <summary>
    /// 从强类型 MIME 推断扩展名；未知类型返回兜底扩展名 "bin"。
    /// </summary>
    public static FileExtension GetExtension(MimeType mimeType) =>
        mimeType.TryGetExtension(out var extension) ? extension : FileExtension.Parse("bin");

    /// <summary>
    /// 尝试根据MIME类型获取文件扩展名（不含点号） — 消费方可据此区分命中与未知，再决定回退策略
    /// </summary>
    /// <param name="mimeType">MIME 类型字符串，可包含 charset 参数。大小写不敏感。</param>
    /// <param name="extension">命中时输出对应扩展名（不含点号），未命中输出 "bin"。</param>
    /// <returns>命中已知映射返回 true，空或未知类型返回 false。</returns>
    public static bool TryGetExtension(string? mimeType, out string extension) {
        extension = "bin";
        if (!MimeType.TryParse(mimeType, out var mime))
            return false;
        if (!mime.TryGetExtension(out var known))
            return false;
        extension = known.Value;
        return true;
    }
}
