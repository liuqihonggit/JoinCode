namespace Core.Agents;

/// <summary>加载结论 — 成功时 <see cref="Config"/> 与 <see cref="Validation"/> 同时有效。</summary>
public sealed record MeetingConfigLoadResult {
    /// <summary>是否成功加载并通过校验。</summary>
    public bool Success => ErrorMessage is null && Validation.IsValid && Config is not null;
    /// <summary>实际读取的配置文件路径（解析后的绝对路径，便于诊断）。</summary>
    public required string Path { get; init; }
    /// <summary>解析出的配置（失败时为 null）。</summary>
    public MeetingConfig? Config { get; init; }
    /// <summary>校验结论（失败时含逐字段四要素）。</summary>
    public required MeetingConfigValidation Validation { get; init; }
    /// <summary>加载阶段错误（路径缺失/文件不存在/JSON 语法错误）；校验错误另见 Validation。</summary>
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// <c>meeting.json</c> 加载器 — 唯一做 IO 的位置：读文件 → 反序列化 → 交给纯校验器（DSG061）。
/// <para>IO 全部经注入的 <see cref="IFileSystem"/>（JCC9001 禁止直连 File.*），便于 0 磁盘单测。</para>
/// <para>路径来自 <c>JCC_MEETING_CONFIG</c>；未设置时返回明确错误而非静默走默认。</para>
/// </summary>
public sealed class MeetingConfigLoader {
    private readonly IFileSystem _fs;

    /// <summary>构造加载器。</summary>
    /// <param name="fs">文件系统抽象（禁止在此 new 物理实现）。</param>
    public MeetingConfigLoader(IFileSystem fs) {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
    }

    /// <summary>从环境变量 <c>JCC_MEETING_CONFIG</c> 取配置路径。</summary>
    /// <returns>配置路径；未设置时返回空串。</returns>
    public static string ResolvePath() =>
        Environment.GetEnvironmentVariable(JccEnvVar.MeetingConfig.ToValue())?.Trim() ?? string.Empty;

    /// <summary>
    /// 按环境变量加载配置。
    /// </summary>
    /// <param name="isProviderKnown">供应商已启用判定；null 表示跳过该项检查。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>加载结论。</returns>
    public Task<MeetingConfigLoadResult> LoadFromEnvironmentAsync(
        Func<string, bool>? isProviderKnown = null,
        CancellationToken cancellationToken = default) {
        var path = ResolvePath();
        if (path.Length == 0) {
            return Task.FromResult(Failure(string.Empty, $"未设置 JCC_MEETING_CONFIG（环境变量名: {JccEnvVar.MeetingConfig.ToValue()}）",
                "设置 JCC_MEETING_CONFIG 指向 meeting.json，或改用路径参数直接传入"));
        }
        return LoadAsync(path, isProviderKnown, cancellationToken);
    }

    /// <summary>
    /// 按显式路径加载配置。
    /// </summary>
    /// <param name="path">meeting.json 路径（相对路径按当前工作目录解析）。</param>
    /// <param name="isProviderKnown">供应商已启用判定；null 表示跳过该项检查。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>加载结论。</returns>
    public async Task<MeetingConfigLoadResult> LoadAsync(
        string path,
        Func<string, bool>? isProviderKnown = null,
        CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(path)) {
            return Failure(string.Empty, "配置路径为空", "传入 meeting.json 路径或设置 JCC_MEETING_CONFIG");
        }

        var fullPath = Path.GetFullPath(path.Trim());
        // 目录与「文件不存在」是两种错误：用户把目录当配置传进来时，提示拼写只会让他继续猜。
        if (_fs.DirectoryExists(fullPath)) {
            return Failure(fullPath, "路径是目录，不是 meeting.json 文件", "传入具体文件路径，如 .jcc/meeting.json");
        }
        if (!_fs.FileExists(fullPath)) {
            return Failure(fullPath, "配置文件不存在", "确认路径拼写；相对路径按当前工作目录解析");
        }

        MeetingConfig? config;
        try {
            var text = await _fs.ReadAllTextAsync(fullPath, cancellationToken).ConfigureAwait(false);
            config = JsonSerializer.Deserialize(text, MeetingConfigJsonContext.Default.MeetingConfig);
        } catch (JsonException ex) {
            // 用户看的是中文、能照着改的定位；英文原文只留给诊断日志。
            Diag.WriteLine($"[MEETING-CONFIG] JSON 解析失败: {ex.Message}");
            return Failure(fullPath, DescribeJsonError(ex), "检查逗号/引号/括号是否配对，字段名用 snake_case，值类型与模板一致");
        }

        if (config is null) {
            return Failure(fullPath, "JSON 解析结果为空", "确认文件内容是一份完整的 meeting 对象");
        }

        var validation = MeetingConfigValidator.Validate(config, isProviderKnown);
        Diag.WriteLine($"[MEETING-CONFIG] path={fullPath} members={config.Members.Count} valid={validation.IsValid} errors={validation.Errors.Count}");
        return new MeetingConfigLoadResult {
            Path = fullPath,
            Config = config,
            Validation = validation,
            ErrorMessage = validation.IsValid ? null : "配置校验未通过",
        };
    }

    /// <summary>把 System.Text.Json 的英文异常压成用户能照着改的中文定位。</summary>
    private static string DescribeJsonError(JsonException ex) {
        var line = ex.LineNumber is { } lineNumber ? $"第 {lineNumber + 1} 行" : string.Empty;
        var column = ex.BytePositionInLine is { } position ? $"第 {position + 1} 列" : string.Empty;
        var location = (line, column) switch {
            ("", "") => string.Empty,
            ("", _) => $"（{column}）",
            (_, "") => $"（{line}）",
            _ => $"（{line}{column}）",
        };
        return $"JSON 语法错误{location}：逗号、引号或花括号可能不配对，或字段值类型与模板不一致";
    }

    private static MeetingConfigLoadResult Failure(string path, string error, string fix) {
        Diag.WriteLine($"[MEETING-CONFIG] 加载失败: {error}；处置: {fix}");
        return new MeetingConfigLoadResult {
            Path = path,
            Validation = new MeetingConfigValidation {
                Errors = [new MeetingConfigError { Field = "meeting.json", Actual = error, Expected = "可加载的会议配置", Fix = fix }],
            },
            ErrorMessage = error,
        };
    }
}

/// <summary><c>meeting.json</c> 反序列化上下文 — 源生成，AOT 安全（禁止反射序列化）。</summary>
[JsonSerializable(typeof(MeetingConfig))]
internal sealed partial class MeetingConfigJsonContext : JsonSerializerContext;
