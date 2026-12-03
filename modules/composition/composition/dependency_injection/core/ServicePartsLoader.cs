namespace Core.DependencyInjection;

/// <summary>
/// 服务零件清单加载器 — 把 <c>resources/composition/services/*.yaml</c> 读进
/// <see cref="JoinCode.Abstractions.Parts.ServicePartPolicy"/>。
/// <para>
/// ADR 0178 D5 / TASK167：服务零件默认全开，YAML 只写例外（禁用 / 生命周期覆盖）。
/// 装配入口在建容器之前调用一次；未调用时策略「未加载=全开」，测试宿主与旧入口零改动。
/// </para>
/// <para>
/// 外部覆盖用 <c>JCC_SERVICES_DIR</c>：同名文件整体替换内嵌版本，新名字新增。
/// 目录不存在、目录里没有 YAML、schema 非法、未知字段一律 fail-closed（带 <c>[COMPOSE]</c> 与路径），
/// 不做「读不到就当没配」的静默降级 —— 那会让一次禁用变成一次无从排查的「功能莫名消失」。
/// </para>
/// </summary>
internal static class ServicePartsLoader {
    /// <summary>外部服务清单目录的环境变量名。</summary>
    /// <remarks>
    /// 有意写成字面量而不是扩 <c>JccEnvVar</c>：该枚举在 <c>abstractions_primitives_configuration</c>，
    /// 不在本轮施工边界内。登记为后续跟进项（TASK167 §7 未覆盖路径），届时一并迁入枚举。
    /// </remarks>
    private const string ServicesDirEnvVar = "JCC_SERVICES_DIR";

    /// <summary>内嵌资源逻辑名前缀（见 <c>Composition.csproj</c> 的 <c>LogicalName</c>）。</summary>
    private const string ResourcePrefix = "JoinCode.Composition.Services.";

    /// <summary>禁用了就必须启动失败的服务零件 —— 缺了它们启动路径根本走不下去。</summary>
    private static readonly string[] EssentialPartIds = [
        "service/IFileSystem",
        "service/ILoggerFactory"
    ];

    /// <summary>加载内嵌清单（可被外部目录覆盖）并应用到策略。</summary>
    /// <param name="assembly">内嵌资源所在程序集（默认本程序集）。</param>
    /// <param name="fileSystem">外部目录用的文件系统抽象；未提供时按 <see cref="IO.FileSystem.PhysicalFileSystem"/> 建一个（仅当指定了外部目录才会用到）。</param>
    /// <param name="externalDirectory">外部目录；为 <see langword="null"/> 时读环境变量。</param>
    /// <returns>加载的条目数。</returns>
    /// <exception cref="InvalidOperationException">资源缺失、解析失败、禁用启动必需服务。</exception>
    public static int LoadAndApply(
        IFileSystem? fileSystem = null,
        System.Reflection.Assembly? assembly = null,
        string? externalDirectory = null) {
        var asm = assembly ?? typeof(ServicePartsLoader).Assembly;
        var sources = IndexEmbedded(asm);
        var externalUsed = 0;

        var directory = externalDirectory ?? Environment.GetEnvironmentVariable(ServicesDirEnvVar);
        if (!string.IsNullOrWhiteSpace(directory)) {
            var overridden = ApplyExternal(directory, fileSystem ?? new IO.FileSystem.PhysicalFileSystem(), sources);
            externalUsed = overridden;
        }

        foreach (var (relative, text) in sources.OrderBy(static kv => kv.Key, StringComparer.Ordinal)) {
            JoinCode.Abstractions.Parts.ServicePartPolicy.Load(Parse(relative, text));
        }

        foreach (var essential in EssentialPartIds) {
            if (!JoinCode.Abstractions.Parts.ServicePartPolicy.IsExplicitlyDisabled(essential)) continue;
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} 服务零件 '{essential}' 被禁用，但它是启动必需项" +
                $"（原因: {JoinCode.Abstractions.Parts.ServicePartPolicy.ReasonOf(essential) ?? "未写"}）。" +
                "启动必需服务不能通过 YAML 关闭 —— 要么保留它，要么删掉这条配置。");
        }

        var policy = JoinCode.Abstractions.Parts.ServicePartPolicy.IsLoaded
            ? $"{JoinCode.Abstractions.Parts.ServicePartPolicy.LoadedCount}"
            : "0";
        JoinCode.Abstractions.Utils.Diagnostics.Diag.WriteLine(
            $"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} services loaded={policy} files={sources.Count} " +
            $"disabled={JoinCode.Abstractions.Parts.ServicePartPolicy.DisabledCount} " +
            $"lifetimeOverrides={JoinCode.Abstractions.Parts.ServicePartPolicy.LifetimeOverrideCount} " +
            $"source={(string.IsNullOrWhiteSpace(directory) ? "embedded" : $"external({externalUsed} overridden)")}");

        return JoinCode.Abstractions.Parts.ServicePartPolicy.LoadedCount;
    }

    private static Dictionary<string, string> IndexEmbedded(System.Reflection.Assembly asm) {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in asm.GetManifestResourceNames()) {
            if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal)) continue;
            if (!name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)) continue;
            using var stream = asm.GetManifestResourceStream(name);
            if (stream is null) continue;
            using var reader = new StreamReader(stream);
            result[name.Substring(ResourcePrefix.Length)] = reader.ReadToEnd();
        }
        return result;
    }

    private static int ApplyExternal(string directory, IFileSystem fileSystem, Dictionary<string, string> sources) {
        if (!fileSystem.DirectoryExists(directory)) {
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} 环境变量 {ServicesDirEnvVar} 指向的目录不存在: {directory}。" +
                "处置: 建目录并放入服务零件 YAML，或删掉该环境变量回到内嵌清单。");
        }

        var files = fileSystem.GetFiles(directory, "*.yaml", SearchOption.TopDirectoryOnly);
        if (files.Length == 0) {
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} 外部服务清单目录里没有任何 .yaml: {directory}。" +
                "处置: 放入清单文件，或删掉该环境变量。");
        }

        var overridden = 0;
        foreach (var path in files.OrderBy(static p => p, StringComparer.Ordinal)) {
            var name = Path.GetFileName(path);
            // IFileSystem 只提供异步读；此处是启动期一次性读小文件，阻塞等待比把整条装配链改成异步更划算。
            sources[name] = fileSystem.ReadAllTextAsync(path).GetAwaiter().GetResult();
            overridden++;
        }
        return overridden;
    }

    /// <summary>
    /// 解析一份服务零件清单（严格子集：<c>schema</c> / <c>default</c> / <c>parts[{id, enabled, lifetime, reason}]</c>）。
    /// 未知顶层字段与未知条目字段直接报错 —— 拼错 <c>enable</c> 静默生效是最难查的一类故障。
    /// </summary>
    private static JoinCode.Abstractions.Parts.ServicePartDocument Parse(string relative, string text) {
        var source = $"services/{relative}";
        int? schema = null;
        bool? defaultEnabled = null;
        var parts = new List<JoinCode.Abstractions.Parts.ServicePartEntry>();
        string? id = null;
        bool? enabled = null;
        string? lifetime = null;
        string? reason = null;
        var inParts = false;

        void Flush() {
            if (id is null) return;
            parts.Add(new JoinCode.Abstractions.Parts.ServicePartEntry(id, enabled, lifetime, reason));
            id = null;
            enabled = null;
            lifetime = null;
            reason = null;
        }

        var lineNumber = 0;
        foreach (var raw in text.Split('\n')) {
            lineNumber++;
            var line = raw.TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal)) continue;

            if (!line.StartsWith(" ", StringComparison.Ordinal)) {
                Flush();
                var colon = line.IndexOf(':');
                if (colon <= 0) {
                    throw Fail(source, lineNumber, $"无法解析的行 '{trimmed}'");
                }
                var key = line.Substring(0, colon).Trim();
                var value = line.Substring(colon + 1).Trim();
                switch (key) {
                    case "schema":
                        schema = int.TryParse(value, out var parsedSchema)
                            ? parsedSchema
                            : throw Fail(source, lineNumber, $"schema 必须是整数，实际 '{value}'");
                        break;
                    case "default":
                        defaultEnabled = value switch {
                            "enabled" => true,
                            "disabled" => false,
                            _ => throw Fail(source, lineNumber, $"default 只能是 enabled|disabled，实际 '{value}'")
                        };
                        break;
                    case "parts":
                        inParts = true;
                        break;
                    default:
                        throw Fail(source, lineNumber, $"未知字段 '{key}'（允许 schema / default / parts）");
                }
                continue;
            }

            if (!inParts) {
                throw Fail(source, lineNumber, $"parts 段之外的缩进行 '{trimmed}'");
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal)) {
                Flush();
                Assign(trimmed.Substring(2), source, lineNumber);
                continue;
            }

            Assign(trimmed, source, lineNumber);
        }
        Flush();

        if (schema != 1) {
            throw new InvalidOperationException(
                $"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} {source} 的 schema 必须是 1，实际 {(schema?.ToString() ?? "缺失")}。");
        }

        return new JoinCode.Abstractions.Parts.ServicePartDocument(source, defaultEnabled, parts);

        void Assign(string text, string file, int number) {
            var colon = text.IndexOf(':');
            if (colon <= 0) throw Fail(file, number, $"无法解析的条目行 '{text}'");
            var key = text.Substring(0, colon).Trim();
            var value = text.Substring(colon + 1).Trim().Trim('"');
            switch (key) {
                case "id": id = value; break;
                case "enabled": enabled = ParseBool(value, file, number); break;
                case "lifetime": lifetime = value; break;
                case "reason": reason = value; break;
                default: throw Fail(file, number, $"未知条目字段 '{key}'（允许 id / enabled / lifetime / reason）");
            }
        }
    }

    private static bool ParseBool(string value, string file, int line) => value switch {
        "true" or "yes" or "1" => true,
        "false" or "no" or "0" => false,
        _ => throw Fail(file, line, $"enabled 只能是 true|false，实际 '{value}'")
    };

    private static InvalidOperationException Fail(string file, int line, string message) =>
        new($"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} 服务零件清单解析失败: {file}:{line}: {message}。" +
            " 处置: 修好这一行再启动 —— 装配期不做「读不懂就跳过」的降级。");
}
