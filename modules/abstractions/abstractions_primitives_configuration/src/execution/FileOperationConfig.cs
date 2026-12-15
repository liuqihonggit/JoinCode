namespace JoinCode.Abstractions.Configuration.Execution;

/// <summary>
/// 文件操作配置
/// </summary>
/// <remarks>
/// 手动注册（有自定义验证逻辑），不使用 [RegisterOptions]
/// </remarks>
public sealed record FileOperationConfig {
    /// <summary>
    /// 最大读取大小（字节，默认 256KB，与 TS 对齐）
    /// </summary>
    [Range(1024, 1024L * 1024 * 1024, ErrorMessage = "MaxReadSize must be between 1KB and 1GB")]
    public long MaxReadSize { get; init; } = 256 * 1024;

    /// <summary>
    /// 最大读取Token数（默认 25000，与 TS 对齐）
    /// TS: DEFAULT_MAX_OUTPUT_TOKENS = 25000
    /// 读取后按token估算截断，防止超大文件消耗全部上下文
    /// </summary>
    [Range(1000, 500000, ErrorMessage = "MaxReadTokens must be between 1000 and 500000")]
    public int MaxReadTokens { get; init; } = 25000;

    /// <summary>
    /// 最大写入大小（字节，默认 10MB）
    /// </summary>
    [Range(1024, 1024 * 1024 * 1024, ErrorMessage = "MaxWriteSize must be between 1KB and 1GB")]
    public int MaxWriteSize { get; init; } = 10 * 1024 * 1024;

    /// <summary>
    /// 缓冲区大小（字节，默认 8KB）
    /// </summary>
    [Range(512, 1024 * 1024, ErrorMessage = "BufferSize must be between 512 bytes and 1MB")]
    public int BufferSize { get; init; } = 8 * 1024;

    /// <summary>
    /// 二进制文件检测缓冲区大小（字节，默认 8KB）
    /// </summary>
    [Range(1024, 64 * 1024, ErrorMessage = "BinaryDetectionBufferSize must be between 1KB and 64KB")]
    public int BinaryDetectionBufferSize { get; init; } = 8 * 1024;

    /// <summary>
    /// 是否启用紧凑行号前缀格式（行号 + 制表符 + 内容，如 "1\tcontent"）。
    /// 对齐 TS: isCompactLinePrefixEnabled / getFeatureValue_CACHED_MAY_BE_STALE('tengu_compact_line_prefix_killswitch', false)。
    /// 默认启用（true）：cat -n 风格，LLM 训练数据匹配度高，每行省 ~5 空格 token。
    /// 关闭（false）时使用宽格式：行号右对齐到 ≥6 位 + 箭头 → + 内容（如 "     1→content"）。
    /// 官方实测：宽格式每行 9 字节开销，占未缓存输入 2.18%；compact 无 Edit 错误回归（6.29% vs 6.86%）。
    /// </summary>
    public bool CompactLinePrefix { get; init; } = true;

    #region 图像限制（对齐 TS: constants/apiLimits.ts）

    /// <summary>
    /// API 最大 base64 编码图像大小（5MB）。
    /// API 拒绝超过此值的 base64 字符串。
    /// 注意：这是 base64 长度，不是原始字节数。Base64 增加约 33% 大小。
    /// TS: API_IMAGE_MAX_BASE64_SIZE = 5 * 1024 * 1024
    /// </summary>
    public static readonly int ApiImageMaxBase64Size = FeatureFlagCatalog.GetInt("FileOperationConfig.ApiImageMaxBase64Size"); // yaml默认 5242880

    /// <summary>
    /// 目标原始图像大小（3.75MB），确保 base64 编码后不超过上限。
    /// Base64 编码增加 4/3 大小：raw_size * 4/3 = base64_size → raw_size = base64_size * 3/4
    /// TS: IMAGE_TARGET_RAW_SIZE = (API_IMAGE_MAX_BASE64_SIZE * 3) / 4
    /// </summary>
    public static readonly int ImageTargetRawSize = FeatureFlagCatalog.GetInt("FileOperationConfig.ImageTargetRawSize"); // yaml默认 3932160

    /// <summary>
    /// 客户端最大图像宽度（像素）。
    /// API 内部会调整超过 1568px 的图像（服务端处理），
    /// 客户端限制稍大以保留质量。
    /// TS: IMAGE_MAX_WIDTH = 2000
    /// </summary>
    public static readonly int ImageMaxWidth = FeatureFlagCatalog.GetInt("FileOperationConfig.ImageMaxWidth"); // yaml默认 2000

    /// <summary>
    /// 客户端最大图像高度（像素）。
    /// TS: IMAGE_MAX_HEIGHT = 2000
    /// </summary>
    public static readonly int ImageMaxHeight = FeatureFlagCatalog.GetInt("FileOperationConfig.ImageMaxHeight"); // yaml默认 2000

    #endregion

    #region PDF 限制（对齐 TS: constants/apiLimits.ts）

    /// <summary>
    /// PDF 目标原始大小（20MB）。
    /// API 有 32MB 总请求限制，base64 编码增加约 33%，
    /// 20MB 原始 → ~27MB base64，留余量给对话上下文。
    /// TS: PDF_TARGET_RAW_SIZE = 20 * 1024 * 1024
    /// </summary>
    public static readonly int PdfTargetRawSize = FeatureFlagCatalog.GetInt("FileOperationConfig.PdfTargetRawSize"); // yaml默认 20 * 1024 * 1024

    /// <summary>
    /// PDF 提取大小阈值（3MB）。
    /// 超过此大小的 PDF 需要提取页面而非整文件发送。
    /// TS: PDF_EXTRACT_SIZE_THRESHOLD = 3 * 1024 * 1024
    /// </summary>
    public static readonly int PdfExtractSizeThreshold = FeatureFlagCatalog.GetInt("FileOperationConfig.PdfExtractSizeThreshold"); // yaml默认 3 * 1024 * 1024

    /// <summary>
    /// PDF 单次读取最大页数。
    /// 对齐 TS: PDF_MAX_PAGES_PER_READ = 20
    /// </summary>
    public static readonly int PdfMaxPagesPerRead = FeatureFlagCatalog.GetInt("FileOperationConfig.PdfMaxPagesPerRead"); // yaml默认 20

    /// <summary>
    /// PDF 内联读取最大页数。
    /// 超过此页数的 PDF 必须使用 pages 参数指定范围，不允许一次性读取。
    /// TS: PDF_AT_MENTION_INLINE_THRESHOLD = 10
    /// </summary>
    public static readonly int PdfMaxInlinePageCount = FeatureFlagCatalog.GetInt("FileOperationConfig.PdfMaxInlinePageCount"); // yaml默认 10

    #endregion
}