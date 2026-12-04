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
        var swIndex = JoinCode.Abstractions.Utils.PerfTimer.Start("      Parts.IndexEmbedded(资源读取)");
        var sources = IndexEmbedded(asm);
        swIndex?.Stop();
        var externalUsed = 0;

        var directory = externalDirectory ?? Environment.GetEnvironmentVariable(JccEnvVar.ServicesDir.ToValue());
        if (!string.IsNullOrWhiteSpace(directory)) {
            var overridden = ApplyExternal(directory, fileSystem ?? new IO.FileSystem.PhysicalFileSystem(), sources);
            externalUsed = overridden;
        }

        var swParse = JoinCode.Abstractions.Utils.PerfTimer.Start("      Parts.Parse(43 份 YAML)");
        var documents = sources
            .OrderBy(static kv => kv.Key, StringComparer.Ordinal)
            .Select(static kv => Parse(kv.Key, kv.Value))
            .ToArray();
        swParse?.Stop();

        var swValidate = JoinCode.Abstractions.Utils.PerfTimer.Start("      Parts.ValidateAgainstCatalog");
        ValidateAgainstCatalog(documents);
        swValidate?.Stop();

        var swLoad = JoinCode.Abstractions.Utils.PerfTimer.Start("      Parts.Policy.Load");
        // 一次合并全部文档，而不是逐份 Load：后者每次都要复制全量条目再冻结（O(N²)）。
        JoinCode.Abstractions.Parts.ServicePartPolicy.LoadMany(documents);
        swLoad?.Stop();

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

    /// <summary>
    /// 校验「没有 type: 的条目」的 <c>service/*</c> ID 是否真实存在，防止外部覆盖文件写错 ID 变成静默失效。
    /// <para>
    /// 带 <c>type:</c> 的条目由编译期生成器校验（JCC4030/4031/4032）：ID 必须能对上实现的接口/基类短名，
    /// 写错直接编译失败，比运行期查询更早更准，因此这里跳过。
    /// </para>
    /// <para>
    /// 零件目录只覆盖 Composition 的最宽闭包（ADR 0178 D1），Engine / CLI 这类宿主程序集自注册的服务
    /// 不在目录里（ADR 0180 §2.7）—— 它们必然带 <c>type:</c>，不会走到这里。
    /// </para>
    /// </summary>
    /// <param name="documents">已解析的全部清单。</param>
    /// <exception cref="InvalidOperationException">存在目录里没有的 ID（消息带来源文件与最相似候选）。</exception>
    private static void ValidateAgainstCatalog(IReadOnlyList<JoinCode.Abstractions.Parts.ServicePartDocument> documents) {
        // 这里只需要「Id 在不在目录里」，用纯字符串清单而不是 PartDescriptor 目录：
        // 后者每个条目都带 typeof，materialize 一遍会触发大批程序集加载（实测 63ms → 1ms）。
        var known = new HashSet<string>(PartCatalogContribution.ServicePartIds, StringComparer.Ordinal);

        var unknown = new List<(string Id, string Source)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var document in documents) {
            foreach (var part in document.Parts) {
                // type: / factory: / instance: 三种声明都由编译期生成器校验（JCC4030–JCC4035），
                // 且声明所在程序集可能不在 Composition 的目录闭包里（如 Pipelines，见 ADR 0182 D7），
                // 因此运行期只复查「没有任何注册声明」的条目。
                if (part.Type is not null || part.HasExpression) continue;
                if (!part.Id.StartsWith("service/", StringComparison.Ordinal)) continue;
                if (known.Contains(part.Id)) continue;
                if (seen.Add(part.Id)) unknown.Add((part.Id, document.Source));
            }
        }
        if (unknown.Count == 0) return;

        var detail = string.Join("；", unknown.Take(5).Select(u => {
            var candidates = Suggest(u.Id, known);
            var hint = candidates.Count == 0 ? "无可推荐候选" : $"最相似候选: {string.Join(", ", candidates)}";
            return $"'{u.Id}'（{u.Source}；{hint}）";
        }));
        var more = unknown.Count > 5 ? $"（另有 {unknown.Count - 5} 条同类问题）" : string.Empty;
        throw new InvalidOperationException(
            $"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} 服务零件清单引用了不存在的 ID: {detail}{more}。" +
            " 处置: 改成候选 ID，或删掉这条配置 —— 运行期永远不会查询不存在的 ID（ADR 0179）。");
    }

    /// <summary>
    /// 为写错的 ID 找候选：按编辑距离在接口段（<c>service/</c> 后的第一段）与实现段（末段）上取最相近的 3 个。
    /// <para>
    /// 用编辑距离而不是「包含」：单字符拼错（<c>ISandboxProvidr</c>）与旧的两层形态
    /// （<c>service/ISandboxProvider/BubblewrapSandboxProvider</c>）都能给出可操作候选。
    /// </para>
    /// </summary>
    /// <param name="id">写错的 ID。</param>
    /// <param name="known">目录里的全部服务 ID。</param>
    /// <returns>候选 ID 列表（按距离升序，最多 3 个；无足够相近项时为空）。</returns>
    private static List<string> Suggest(string id, IReadOnlyCollection<string> known) {
        const int MaxSuggestions = 3;
        const string Prefix = "service/";
        var rest = id.StartsWith(Prefix, StringComparison.Ordinal) ? id[Prefix.Length..] : id;
        var segments = rest.Split('/');
        var contract = segments[0];
        var leaf = segments[^1];
        var limit = Math.Max(2, Math.Max(contract.Length, leaf.Length) / 3);

        return known
            .Select(candidate => {
                var candidateRest = candidate.StartsWith(Prefix, StringComparison.Ordinal)
                    ? candidate[Prefix.Length..]
                    : candidate;
                var candidateContract = candidateRest.Split('/')[0];
                var distance = Math.Min(EditDistance(contract, candidateContract), EditDistance(leaf, candidateRest));
                return (Id: candidate, Distance: distance);
            })
            .Where(s => s.Distance <= limit)
            .OrderBy(static s => s.Distance)
            .ThenBy(static s => s.Id, StringComparer.Ordinal)
            .Take(MaxSuggestions)
            .Select(static s => s.Id)
            .ToList();
    }

    /// <summary>经典 Levenshtein 编辑距离（两行滚动数组，大小写敏感）。</summary>
    /// <param name="left">字符串一。</param>
    /// <param name="right">字符串二。</param>
    /// <returns>最小编辑次数。</returns>
    private static int EditDistance(string left, string right) {
        if (left.Length == 0) return right.Length;
        if (right.Length == 0) return left.Length;
        var previous = new int[right.Length + 1];
        var current = new int[right.Length + 1];
        for (var j = 0; j <= right.Length; j++) previous[j] = j;
        for (var i = 1; i <= left.Length; i++) {
            current[0] = i;
            for (var j = 1; j <= right.Length; j++) {
                var cost = left[i - 1] == right[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }
            (previous, current) = (current, previous);
        }
        return previous[right.Length];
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
                $"{JoinCode.Abstractions.Parts.PartDiagTags.Compose} 环境变量 {JccEnvVar.ServicesDir.ToValue()} 指向的目录不存在: {directory}。" +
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
            // style-allow: sync-block — 启动期一次性读小 YAML，IFileSystem 只给异步 API，改异步要把整条 DI 装配链 async 化
            sources[name] = fileSystem.ReadAllTextAsync(path).GetAwaiter().GetResult();
            overridden++;
        }
        return overridden;
    }

    /// <summary>
    /// 解析一份服务零件清单（严格子集：<c>schema</c> / <c>default</c> / <c>parts[{id, type, factory, instance, envSwitch, envValue, whenMatch, whenMiss, service, scenarios, enabled, lifetime, reason}]</c>）。
    /// 未知顶层字段与未知条目字段直接报错 —— 拼错 <c>enable</c> 静默生效是最难查的一类故障。
    /// <c>type</c> 由编译期生成器消费（ADR 0180），运行期只记录它：带 type 的条目 ID 已由编译器校验，
    /// 无需再查零件目录。未知字段仍然 fail-closed。
    /// </summary>
    private static JoinCode.Abstractions.Parts.ServicePartDocument Parse(string relative, string text) {
        var source = $"services/{relative}";
        int? schema = null;
        bool? defaultEnabled = null;
        var parts = new List<JoinCode.Abstractions.Parts.ServicePartEntry>();
        string? id = null;
        string? type = null;
        var hasExpression = false;
        bool? enabled = null;
        string? lifetime = null;
        string? reason = null;
        var inParts = false;

        void Flush() {
            if (id is null) return;
            parts.Add(new JoinCode.Abstractions.Parts.ServicePartEntry(id, enabled, lifetime, reason, type, hasExpression));
            id = null;
            type = null;
            hasExpression = false;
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
                // type 是编译期生成器的输入（ADR 0180）；运行期只记录它，用于跳过「已由编译器校验」的 ID 复查。
                case "type": type = value; break;
                // service 只是生成器的显式服务类型覆盖，运行期无意义。
                case "service": break;
                // 场景标签只由编译期生成器消费（最小容器按场景取子集），运行期仅承认字段存在。
                case "scenarios": break;
                // 工厂/实例零件（ADR 0182）由编译期生成器展开成注册表达式，运行期只记录「已声明」。
                case "factory": hasExpression = true; break;
                case "instance": hasExpression = true; break;
                // 环境切换条目（ADR 0184）同样由编译期展开成运行期选择表达式。
                case "envSwitch": hasExpression = true; break;
                case "envValue": break;
                case "whenMatch": break;
                case "whenMiss": break;
                case "enabled": enabled = ParseBool(value, file, number); break;
                case "lifetime": lifetime = value; break;
                case "reason": reason = value; break;
                default: throw Fail(file, number, $"未知条目字段 '{key}'（允许 id / type / factory / instance / envSwitch / envValue / whenMatch / whenMiss / service / scenarios / enabled / lifetime / reason）");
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
