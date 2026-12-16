namespace JoinCode.ChatCommands;

/// <summary>
/// 诚实模块用户可见文案 — 从内嵌 <c>resources/honesty/notice.yml</c> 读取。
/// <para>提示语与方向选项改动只改 yml，本类只做解析与占位符渲染；解析失败即抛错（fail-closed）。</para>
/// </summary>
internal sealed class HonestyNoticeText {
    /// <summary>内嵌资源名。</summary>
    internal const string ResourceName = "JoinCode.Slash.honesty.notice.yml";

    private static readonly Lazy<HonestyNoticeText> SharedLazy = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private HonestyNoticeText(string header, string directionPrompt, IReadOnlyList<string> directionOptions) {
        Header = header;
        DirectionPrompt = directionPrompt;
        DirectionOptions = directionOptions;
    }

    /// <summary>内嵌默认文案。</summary>
    internal static HonestyNoticeText Default => SharedLazy.Value;

    /// <summary>标题模板（含 <c>{{modelId}}</c>）。</summary>
    internal string Header { get; }

    /// <summary>方向确认提示模板（含 <c>{{options}}</c>）。</summary>
    internal string DirectionPrompt { get; }

    /// <summary>方向选项原文（按展示顺序）。</summary>
    internal IReadOnlyList<string> DirectionOptions { get; }

    /// <summary>渲染标题。</summary>
    /// <param name="modelId">切换后的模型 id。</param>
    /// <returns>用户可见标题。</returns>
    internal string RenderHeader(string modelId) => Header.Replace("{{modelId}}", modelId, StringComparison.Ordinal);

    /// <summary>渲染方向确认提示（选项以空格连接）。</summary>
    /// <returns>用户可见提示语。</returns>
    internal string RenderDirectionPrompt() =>
        DirectionPrompt.Replace("{{options}}", string.Join(" ", DirectionOptions), StringComparison.Ordinal);

    /// <summary>解析 yml（纯内存，便于单测）。</summary>
    /// <param name="yaml">YAML 文本。</param>
    /// <param name="source">来源标识（资源名或文件路径）。</param>
    /// <returns>解析结果。</returns>
    internal static HonestyNoticeText Parse(string yaml, string source) {
        var root = SimpleYaml.ParseRoot(yaml, source);
        var header = SimpleYaml.RequireScalar(root, "header", source);
        var directionPrompt = SimpleYaml.RequireScalar(root, "direction_prompt", source);
        var options = SimpleYaml.GetScalarList(root, "direction_options", source);
        if (options.Count == 0) {
            throw SimpleYaml.Fail(source, root, "缺少必填字段 'direction_options'（不允许为空）");
        }
        return new HonestyNoticeText(header, directionPrompt, options);
    }

    private static HonestyNoticeText Load() {
        var assembly = typeof(HonestyNoticeText).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"[YAML-RESOURCE-MISSING] 未找到内嵌资源 '{ResourceName}'；检查 Slash.csproj 的 EmbeddedResource 声明");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd(), "embedded:" + ResourceName);
    }
}
