namespace JoinCode.Abstractions.Tools;

/// <summary>
/// 配置文本格式判定 —— 用户可见格式统一 YAML，JSON 仅作为内部 DTO 绑定中间表示（ADR 0176）。
/// <para>
/// 只做「文本 ↔ 文本」的格式路由，不涉及文件 IO；需要读盘/迁移的调用方使用 guard 的
/// <c>Core.Configuration.ConfigFileFormat</c>（在其之上加读写与一次性迁移）。
/// </para>
/// <para>放在 Tools 契约层，使独立 CLI 节点 exe 与宿主共用同一份格式判定（ADR 0157 依赖墙）。</para>
/// </summary>
public static class ConfigTextFormat {
    /// <summary>是否为 YAML 扩展名（<c>.yml</c> / <c>.yaml</c>，大小写不敏感）。</summary>
    /// <param name="path">文件路径。</param>
    public static bool IsYaml(string path)
        => path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
           || path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);

    /// <summary>同名旧 JSON 路径（迁移窗口读取用）。</summary>
    /// <param name="path">YAML 文件路径。</param>
    public static string LegacyJsonPath(string path) => Path.ChangeExtension(path, ".json");

    /// <summary>磁盘文本转 JSON 文本：YAML 转成等价 JSON，其余原样返回。</summary>
    /// <param name="path">文件路径（决定格式）。</param>
    /// <param name="text">磁盘文本。</param>
    public static string ToJson(string path, string text)
        => IsYaml(path) ? YamlJsonBridge.YamlToJson(text, path) : text;

    /// <summary>JSON 文本转落盘文本：YAML 路径输出 YAML，其余原样返回。</summary>
    /// <param name="path">文件路径（决定格式）。</param>
    /// <param name="json">JSON 文本。</param>
    public static string FromJson(string path, string json)
        => IsYaml(path) ? YamlJsonBridge.JsonToYaml(json) : json;
}
