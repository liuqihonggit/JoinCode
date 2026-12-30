namespace Core.Configuration;

/// <summary>
/// 供应商档案规则 — 字符串字段规范化与校验（TUI / GUI 共用，避免两端各写一套校验）。
/// </summary>
public static class VendorProfileRules {
    /// <summary>供应商标识保留字（子命令 / 内置托管协议），不能用作自定义供应商名。</summary>
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase) {
        "hub", "list", "ls", "set", "add", "test", "remove", "rm", "help", "status", "show",
    };

    /// <summary>合法协议字符串 → 规范协议值；别名（openai/claude/oai 等）自动归一；hub 不允许自定义。</summary>
    /// <param name="protocol">用户输入协议字符串。</param>
    /// <returns>规范协议值（ProtocolKind.ToValue()）。</returns>
    public static string NormalizeProtocol(string? protocol) {
        var raw = (protocol ?? string.Empty).Trim().ToLowerInvariant();
        if (raw.Length == 0) {
            throw new VendorValidationException("协议不能为空：常用值 openai-compatible（OpenAI 兼容）/ anthropic（Claude）/ responses。");
        }
        var alias = raw switch {
            "openai" or "oai" or "openai_compatible" => ProtocolKind.OpenAiCompatible.ToValue(),
            "claude" or "anthropic-messages" => ProtocolKind.Anthropic.ToValue(),
            "openai-responses" or "openai_responses" => ProtocolKind.OpenAiResponses.ToValue(),
            "azure-openai" or "azure_openai" => ProtocolKind.Azure.ToValue(),
            _ => raw,
        };
        var kind = ProtocolKindExtensions.FromValue(alias);
        if (kind is null) {
            throw new VendorValidationException(
                $"不支持的协议 '{protocol}'；可选值：openai-compatible、anthropic、azure、responses（也可简写 openai/claude）。");
        }
        if (kind == ProtocolKind.Hub) {
            throw new VendorValidationException("协议 hub 为本机 Hub 托管保留值，不能用于自定义供应商；请选择 openai-compatible / anthropic / azure / responses。");
        }
        return kind.Value.ToValue();
    }

    /// <summary>规范化思考深度；留空视为 auto，支持 xhigh→max 等别名。</summary>
    /// <param name="effort">用户输入思考深度字符串。</param>
    /// <returns>规范思考深度（low/medium/high/max/auto）。</returns>
    public static string NormalizeEffort(string? effort) {
        var raw = (effort ?? string.Empty).Trim();
        if (raw.Length == 0) return EffortLevel.Auto.ToValue();
        var parsed = EffortLevelHelper.ParseEffortLevel(raw.ToLowerInvariant());
        if (parsed is null) {
            throw new VendorValidationException($"不支持的思考深度 '{effort}'；可选值：low、medium、high、max、auto（留空默认 auto）。");
        }
        return parsed.Value.ToValue();
    }

    /// <summary>规范化供应商标识（去空白、小写）并校验字符集。</summary>
    /// <param name="vendor">用户输入供应商标识。</param>
    /// <returns>规范供应商标识。</returns>
    public static string NormalizeVendorName(string? vendor) {
        var name = (vendor ?? string.Empty).Trim().ToLowerInvariant();
        if (name.Length == 0) {
            throw new VendorValidationException("供应商标识不能为空，例如 my-deepseek（小写字母开头，可含数字、下划线、连字符）。");
        }
        if (name.Length > 48 || !Regex.IsMatch(name, "^[a-z][a-z0-9_-]*$")) {
            throw new VendorValidationException(
                $"供应商标识 '{vendor}' 不合法：须小写字母开头，只含小写字母、数字、下划线或连字符，最长 48 个字符（如 my-provider）。");
        }
        if (ReservedNames.Contains(name)) {
            throw new VendorValidationException($"供应商标识 '{name}' 是命令保留字，请换一个名称（如 my-{name}）。");
        }
        if (VendorProfileStore.IsPreset(name)) {
            throw new VendorValidationException($"'{name}' 是内置预设供应商，无需自定义；可直接 /vendor set {name}，或换一个自定义名称。");
        }
        return name;
    }

    /// <summary>校验接入点 URL 必须是 http(s) 绝对地址。</summary>
    /// <param name="endpoint">用户输入接入点。</param>
    /// <returns>去空白后的接入点。</returns>
    public static string NormalizeEndpoint(string? endpoint) {
        var trimmed = (endpoint ?? string.Empty).Trim();
        if (trimmed.Length == 0) {
            throw new VendorValidationException("接入点 endpoint 不能为空，例如 https://api.example.com/v1。");
        }
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host)) {
            throw new VendorValidationException($"接入点 '{endpoint}' 不是合法的 http(s) 地址，例如 https://api.example.com/v1。");
        }
        if (trimmed.Any(char.IsWhiteSpace)) {
            throw new VendorValidationException("接入点地址不能包含空白字符。");
        }
        return trimmed;
    }

    /// <summary>校验模型名称（必填、不含空白）。</summary>
    /// <param name="model">用户输入模型名称。</param>
    /// <returns>去空白后的模型名称。</returns>
    public static string NormalizeModel(string? model) {
        var trimmed = (model ?? string.Empty).Trim();
        if (trimmed.Length == 0) {
            throw new VendorValidationException("模型名称不能为空，例如 deepseek-chat 或 gpt-4o。");
        }
        if (trimmed.Any(char.IsWhiteSpace)) {
            throw new VendorValidationException($"模型名称 '{model}' 不能包含空白字符。");
        }
        return trimmed;
    }

    /// <summary>校验 API Key 环境变量名（合法环境变量标识）。</summary>
    /// <param name="envVar">用户输入环境变量名。</param>
    /// <returns>去空白后的环境变量名。</returns>
    public static string NormalizeApiKeyEnvVar(string? envVar) {
        var trimmed = (envVar ?? string.Empty).Trim();
        if (trimmed.Length == 0 || trimmed.Length > 96 || !Regex.IsMatch(trimmed, "^[A-Za-z_][A-Za-z0-9_]*$")) {
            throw new VendorValidationException($"API Key 环境变量名 '{envVar}' 不合法，须为字母/数字/下划线且不以数字开头（如 MY_API_KEY）。");
        }
        return trimmed;
    }

    /// <summary>由供应商标识派生默认 API Key 环境变量名（大写 + 非字母数字折下划线 + _API_KEY）。</summary>
    /// <param name="vendor">规范供应商标识。</param>
    /// <returns>环境变量名。</returns>
    public static string DeriveApiKeyEnvVar(string vendor) {
        var builder = new StringBuilder();
        foreach (var character in vendor.Trim().ToUpperInvariant()) {
            if (char.IsAsciiLetterOrDigit(character)) {
                builder.Append(character);
            } else if (builder.Length > 0 && builder[^1] != '_') {
                builder.Append('_');
            }
        }
        return builder.ToString().TrimEnd('_') + "_API_KEY";
    }

    /// <summary>校验可选的模型列表拉取相对路径（禁止绝对 URL / 空白）。</summary>
    /// <param name="modelsEndpoint">用户输入相对路径。</param>
    /// <returns>去空白后的相对路径；空串表示不自动拉取。</returns>
    public static string NormalizeModelsEndpoint(string? modelsEndpoint) {
        var trimmed = (modelsEndpoint ?? string.Empty).Trim().Trim('/');
        if (trimmed.Length == 0) return string.Empty;
        if (!Regex.IsMatch(trimmed, "^[A-Za-z0-9._/-]+$")) {
            throw new VendorValidationException($"models_endpoint '{modelsEndpoint}' 不合法：应为相对路径（如 models 或 v1/models），不要写完整 URL。");
        }
        return trimmed;
    }
}

/// <summary>
/// 供应商档案存储 — 读写 <c>~/.jcc/vendors.yml</c>（自定义定义，字符串字段 yml）、
/// 保存 API Key 到共享 <c>auth.yml</c>（DPAPI 加密）并投影到 settings.yml 消费链（ADR 0255）。
/// </summary>
public static class VendorProfileStore {
    /// <summary>自定义供应商定义文件名（位于 jcc 用户目录）。</summary>
    public const string VendorsFileName = "vendors.yml";

    /// <summary>内置预设清单（来自 vendor_inferences.yml，按 yml 顺序）。</summary>
    public static IReadOnlyList<VendorProfile> Presets { get; } = BuildPresets();

    private static readonly FrozenDictionary<string, VendorProfile> PresetIndex = BuildPresetIndex(Presets);

    private static FrozenDictionary<string, VendorProfile> BuildPresetIndex(IReadOnlyList<VendorProfile> presets) {
        var map = new Dictionary<string, VendorProfile>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in presets) map.TryAdd(profile.Vendor, profile);
        return map.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>获取自定义供应商定义文件路径（默认 <c>~/.jcc/vendors.yml</c>）。</summary>
    /// <param name="paths">应用数据路径；null 取进程默认。</param>
    public static string GetVendorsFilePath(AppDataPaths? paths = null)
        => Path.Combine((paths ?? AppDataConstants.Paths).JccDirectory, VendorsFileName);

    /// <summary>供应商是否为内置预设。</summary>
    /// <param name="vendor">供应商标识。</param>
    public static bool IsPreset(string? vendor)
        => !string.IsNullOrWhiteSpace(vendor) && PresetIndex.ContainsKey(vendor.Trim());

    /// <summary>按名称查询内置预设。</summary>
    /// <param name="vendor">供应商标识。</param>
    public static VendorProfile? TryGetPreset(string? vendor) {
        if (string.IsNullOrWhiteSpace(vendor)) return null;
        return PresetIndex.GetValueOrDefault(vendor.Trim());
    }

    /// <summary>加载合并后的供应商目录（内置预设 + 用户自定义，自定义解析失败的条目跳过并记日志）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="paths">应用数据路径；null 取进程默认。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="logger">可选日志。</param>
    public static async Task<VendorProfileCatalog> LoadCatalogAsync(
        IFileSystem fs, AppDataPaths? paths = null, CancellationToken cancellationToken = default, ILogger? logger = null) {
        var custom = await LoadCustomAsync(fs, paths, cancellationToken, logger).ConfigureAwait(false);
        return new VendorProfileCatalog(Presets, custom);
    }

    /// <summary>加载用户自定义供应商清单。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="paths">应用数据路径；null 取进程默认。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="logger">可选日志。</param>
    public static Task<IReadOnlyList<VendorProfile>> LoadCustomAsync(
        IFileSystem fs, AppDataPaths? paths = null, CancellationToken cancellationToken = default, ILogger? logger = null)
        => LoadCustomFromDirectoryAsync(fs, (paths ?? AppDataConstants.Paths).JccDirectory, cancellationToken, logger);

    /// <summary>从指定 jcc 目录加载用户自定义供应商清单（SettingsLoader 按 baseDir 合并时使用）。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="baseDir">jcc 目录（含 vendors.yml）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="logger">可选日志。</param>
    public static async Task<IReadOnlyList<VendorProfile>> LoadCustomFromDirectoryAsync(
        IFileSystem fs, string baseDir, CancellationToken cancellationToken = default, ILogger? logger = null) {
        var path = Path.Combine(baseDir, VendorsFileName);
        var (file, exists) = await ReadVendorsFileAsync(fs, path, cancellationToken).ConfigureAwait(false);
        if (!exists || file.Vendors.Count == 0) return [];

        var profiles = new List<VendorProfile>(file.Vendors.Count);
        foreach (var (name, entry) in file.Vendors) {
            try {
                profiles.Add(ToProfile(name, entry));
            } catch (VendorValidationException ex) {
                logger?.LogWarning("vendors.yml 条目 {Vendor} 无效，已跳过：{Message}", name, ex.Message);
            }
        }
        return profiles;
    }

    /// <summary>
    /// 保存（新建或更新）自定义供应商：写 vendors.yml、写 auth.yml（API Key 非空时）、
    /// 返回规范化后的档案供调用方激活或测试连接。
    /// </summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="input">自定义输入（全部字符串字段）。</param>
    /// <param name="paths">应用数据路径；null 取进程默认。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="logger">可选日志。</param>
    public static async Task<VendorProfile> SaveCustomAsync(
        IFileSystem fs, VendorProfileInput input, AppDataPaths? paths = null, CancellationToken cancellationToken = default, ILogger? logger = null) {
        var path = GetVendorsFilePath(paths);
        var (file, _) = await ReadVendorsFileAsync(fs, path, cancellationToken).ConfigureAwait(false);

        var vendor = VendorProfileRules.NormalizeVendorName(input.Vendor);
        var protocol = VendorProfileRules.NormalizeProtocol(input.Protocol);
        var endpoint = VendorProfileRules.NormalizeEndpoint(input.Endpoint);
        var model = VendorProfileRules.NormalizeModel(input.Model);
        var effort = VendorProfileRules.NormalizeEffort(input.Effort);
        var modelsEndpoint = VendorProfileRules.NormalizeModelsEndpoint(input.ModelsEndpoint);

        file.Vendors.TryGetValue(vendor, out var oldEntry);
        var oldEnvVar = oldEntry?.ApiKeyEnvVar;
        var oldDisplayName = oldEntry?.DisplayName;
        var apiKeyEnvVar = string.IsNullOrWhiteSpace(input.ApiKeyEnvVar)
            ? (!string.IsNullOrWhiteSpace(oldEnvVar) ? oldEnvVar.Trim() : VendorProfileRules.DeriveApiKeyEnvVar(vendor))
            : VendorProfileRules.NormalizeApiKeyEnvVar(input.ApiKeyEnvVar);
        var displayName = string.IsNullOrWhiteSpace(input.DisplayName)
            ? (!string.IsNullOrWhiteSpace(oldDisplayName) ? oldDisplayName.Trim() : vendor)
            : input.DisplayName.Trim();

        var apiKey = (input.ApiKey ?? string.Empty).Trim();
        if (apiKey.Length > 0 && apiKey.Any(char.IsControl)) {
            throw new VendorValidationException("API Key 包含不可见控制字符，请重新从供应商控制台复制。");
        }
        if (apiKey.Length == 0 && oldEntry is null) {
            var fromEnv = Environment.GetEnvironmentVariable(apiKeyEnvVar);
            if (string.IsNullOrEmpty(fromEnv)) {
                throw new VendorValidationException(
                    $"API Key 不能为空：请填写供应商控制台签发的 API Key（或先设置环境变量 {apiKeyEnvVar}）。");
            }
        }

        var entry = new VendorProfileEntry {
            DisplayName = displayName,
            Protocol = protocol,
            ApiKeyEnvVar = apiKeyEnvVar,
            Endpoint = endpoint,
            Model = model,
            Effort = effort,
            ModelsEndpoint = modelsEndpoint.Length == 0 ? null : modelsEndpoint,
            SignupUrl = oldEntry?.SignupUrl,
            EndpointHint = oldEntry?.EndpointHint,
        };
        file.Vendors[vendor] = entry;
        var profile = ToProfile(vendor, entry);
        await WriteVendorsFileAsync(fs, path, file, cancellationToken).ConfigureAwait(false);
        await VerifyPersistedProfileAsync(fs, paths, profile, cancellationToken).ConfigureAwait(false);
        if (apiKey.Length > 0) {
            await SaveApiKeyOrExplainAsync(vendor, apiKey, fs, cancellationToken, logger, paths).ConfigureAwait(false);
        }
        return profile;
    }

    /// <summary>移除自定义供应商定义与 auth.yml 中的对应凭据；内置预设不可移除。</summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="vendor">供应商标识。</param>
    /// <param name="paths">应用数据路径；null 取进程默认。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>确实移除了定义返回 true。</returns>
    public static async Task<bool> RemoveCustomAsync(
        IFileSystem fs, string vendor, AppDataPaths? paths = null, CancellationToken cancellationToken = default) {
        var name = (vendor ?? string.Empty).Trim().ToLowerInvariant();
        if (name.Length == 0) throw new VendorValidationException("供应商标识不能为空。");
        if (IsPreset(name)) {
            throw new VendorValidationException($"'{name}' 是内置预设供应商，不能删除；如需停用请切换到其他供应商。");
        }
        var path = GetVendorsFilePath(paths);
        var (file, exists) = await ReadVendorsFileAsync(fs, path, cancellationToken).ConfigureAwait(false);
        if (!exists || !file.Vendors.Remove(name)) return false;

        await WriteVendorsFileAsync(fs, path, file, cancellationToken).ConfigureAwait(false);
        await VerifyRemovedAsync(fs, paths, name, cancellationToken).ConfigureAwait(false);
        await ConfigLoader.RemoveApiKeyFromJccAsync(name, fs, cancellationToken, paths).ConfigureAwait(false);
        return true;
    }

    /// <summary>解析指定供应商的 API Key — 环境变量优先，其次 auth.yml 存储值。</summary>
    /// <param name="profile">供应商档案。</param>
    /// <param name="fs">文件系统。</param>
    /// <param name="paths">应用数据路径；null 取进程默认。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static async Task<string?> ResolveApiKeyAsync(
        VendorProfile profile, IFileSystem fs, AppDataPaths? paths = null, CancellationToken cancellationToken = default) {
        if (!string.IsNullOrWhiteSpace(profile.ApiKeyEnvVar)
            && Environment.GetEnvironmentVariable(profile.ApiKeyEnvVar) is { Length: > 0 } fromEnv) {
            return fromEnv;
        }
        var stored = await ConfigLoader.LoadStoredApiKeyAsync(profile.Vendor, fs, cancellationToken, paths).ConfigureAwait(false);
        return string.IsNullOrEmpty(stored) ? null : stored;
    }

    /// <summary>
    /// 把自定义供应商投影进 SettingsJson.Vendor（低优先级：settings.yml 内联与 providers_llm 子文件可覆盖），
    /// 让 SettingsMapper / ProviderDefinitionRegistry / GUI 模型目录同源消费（ADR 0255）。
    /// </summary>
    /// <param name="fs">文件系统。</param>
    /// <param name="baseDir">jcc 目录。</param>
    /// <param name="settings">已加载的 settings.yml（可为 null）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <param name="logger">可选日志。</param>
    public static async Task<SettingsJson?> MergeCustomVendorsAsync(
        IFileSystem fs, string baseDir, SettingsJson? settings, CancellationToken cancellationToken = default, ILogger? logger = null) {
        var custom = await LoadCustomFromDirectoryAsync(fs, baseDir, cancellationToken, logger).ConfigureAwait(false);
        if (custom.Count == 0) return settings;
        var vendor = new Dictionary<string, ProfileSettings>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in custom) {
            vendor[profile.Vendor] = profile.ToProfileSettings();
        }
        return SettingsJson.Merge(new SettingsJson { Vendor = vendor }, settings);
    }

    private static IReadOnlyList<VendorProfile> BuildPresets() {
        var presets = new List<VendorProfile>();
        foreach (var (vendor, info) in VendorInferencesData.Default.VendorInferences) {
            presets.Add(new VendorProfile {
                Vendor = vendor,
                DisplayName = info.DisplayName ?? vendor,
                Protocol = info.Protocol.ToValue(),
                ApiKeyEnvVar = info.ApiKeyEnvVar ?? string.Empty,
                Endpoint = info.DefaultEndpoint ?? string.Empty,
                SignupUrl = info.SignupUrl,
                EndpointHint = info.EndpointHint,
                IsPreset = true,
            });
        }
        return presets;
    }

    private static VendorProfile ToProfile(string name, VendorProfileEntry entry) {
        var vendor = VendorProfileRules.NormalizeVendorName(name);
        var protocol = VendorProfileRules.NormalizeProtocol(entry.Protocol);
        var endpoint = VendorProfileRules.NormalizeEndpoint(entry.Endpoint);
        var model = VendorProfileRules.NormalizeModel(entry.Model);
        var effort = VendorProfileRules.NormalizeEffort(entry.Effort);
        var envVar = string.IsNullOrWhiteSpace(entry.ApiKeyEnvVar)
            ? VendorProfileRules.DeriveApiKeyEnvVar(vendor)
            : VendorProfileRules.NormalizeApiKeyEnvVar(entry.ApiKeyEnvVar);
        var modelsEndpoint = VendorProfileRules.NormalizeModelsEndpoint(entry.ModelsEndpoint);
        return new VendorProfile {
            Vendor = vendor,
            DisplayName = string.IsNullOrWhiteSpace(entry.DisplayName) ? vendor : entry.DisplayName.Trim(),
            Protocol = protocol,
            ApiKeyEnvVar = envVar,
            Endpoint = endpoint,
            Model = model,
            Effort = effort,
            ModelsEndpoint = modelsEndpoint,
            SignupUrl = entry.SignupUrl,
            EndpointHint = entry.EndpointHint,
            IsPreset = false,
        };
    }

    private static async Task<(VendorsFile File, bool Exists)> ReadVendorsFileAsync(
        IFileSystem fs, string path, CancellationToken cancellationToken) {
        var sourcePath = path;
        if (!fs.FileExists(sourcePath)) {
            var legacy = ConfigFileFormat.LegacyJsonPath(path);
            if (!fs.FileExists(legacy)) return (new VendorsFile(), false);
            sourcePath = legacy;
        }

        var text = await fs.ReadAllTextAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        try {
            var json = ConfigFileFormat.ToJson(path, text);
            var file = RelaxedJsonSerializer.Deserialize(json, ConfigJsonContext.Default.VendorsFile) ?? new VendorsFile();
            var normalized = new Dictionary<string, VendorProfileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in file.Vendors ?? []) {
                if (string.IsNullOrWhiteSpace(key)) continue;
                normalized[key.Trim()] = value ?? new VendorProfileEntry();
            }
            file.Vendors = normalized;
            return (file, true);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            throw new VendorValidationException(
                $"读取 {sourcePath} 失败：{ex.Message}。请修正该 YAML 文件后重试（结构：version: 1 + vendors: {{名称: {{protocol/endpoint/model/effort/...}}}}）。", ex);
        }
    }

    private static async Task WriteVendorsFileAsync(IFileSystem fs, string path, VendorsFile file, CancellationToken cancellationToken) {
        var json = RelaxedJsonSerializer.SerializeIndented(file, ConfigIndentedJsonContext.Default);
        await ConfigFileFormat.WriteAsync(fs, path, json, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 写后重读自证 — 用生产读路径 <see cref="LoadCustomFromDirectoryAsync"/> 读回刚写的档案，
    /// 确保「保存成功」等于「下次启动读得回来」（写序列化与读反序列化不对称时当场失败，而不是静默丢档案）。
    /// </summary>
    private static async Task VerifyPersistedProfileAsync(
        IFileSystem fs, AppDataPaths? paths, VendorProfile expected, CancellationToken cancellationToken) {
        var jccDir = (paths ?? AppDataConstants.Paths).JccDirectory;
        var persisted = (await LoadCustomFromDirectoryAsync(fs, jccDir, cancellationToken).ConfigureAwait(false))
            .FirstOrDefault(profile => string.Equals(profile.Vendor, expected.Vendor, StringComparison.OrdinalIgnoreCase));
        if (persisted is null) {
            throw new VendorValidationException(
                $"保存供应商 {expected.Vendor} 后回读 {GetVendorsFilePath(paths)} 找不到该条目：磁盘内容与读回格式不一致，请检查文件是否被其他程序占用或损坏。");
        }
        var mismatch = FirstMismatch(expected, persisted);
        if (mismatch is not null) {
            throw new VendorValidationException(
                $"保存供应商 {expected.Vendor} 后回读 {GetVendorsFilePath(paths)} 的 {mismatch} 与写入值不一致：写入未真正生效，请检查磁盘是否可写后重试。");
        }
    }

    private static string? FirstMismatch(VendorProfile expected, VendorProfile actual) {
        if (!string.Equals(expected.DisplayName, actual.DisplayName, StringComparison.Ordinal)) return "display_name";
        if (!string.Equals(expected.Protocol, actual.Protocol, StringComparison.Ordinal)) return "protocol";
        if (!string.Equals(expected.ApiKeyEnvVar, actual.ApiKeyEnvVar, StringComparison.Ordinal)) return "api_key_env_var";
        if (!string.Equals(expected.Endpoint, actual.Endpoint, StringComparison.Ordinal)) return "endpoint";
        if (!string.Equals(expected.Model, actual.Model, StringComparison.Ordinal)) return "model";
        if (!string.Equals(expected.Effort, actual.Effort, StringComparison.Ordinal)) return "effort";
        if (!string.Equals(expected.ModelsEndpoint, actual.ModelsEndpoint, StringComparison.Ordinal)) return "models_endpoint";
        return null;
    }

    /// <summary>删除后重读自证 — 回读自定义清单确认该供应商已消失，避免「提示已删、重启还在」。</summary>
    private static async Task VerifyRemovedAsync(
        IFileSystem fs, AppDataPaths? paths, string vendor, CancellationToken cancellationToken) {
        var jccDir = (paths ?? AppDataConstants.Paths).JccDirectory;
        var stillThere = (await LoadCustomFromDirectoryAsync(fs, jccDir, cancellationToken).ConfigureAwait(false))
            .Any(profile => string.Equals(profile.Vendor, vendor, StringComparison.OrdinalIgnoreCase));
        if (stillThere) {
            throw new VendorValidationException(
                $"删除供应商 {vendor} 后回读 {GetVendorsFilePath(paths)} 仍存在该条目：删除未真正生效，请检查文件是否被其他程序占用后重试。");
        }
    }

    /// <summary>密钥写入失败时补上「档案已保存」的上下文，避免只看到 auth.yml 报错而以为整次保存没发生。</summary>
    private static async Task SaveApiKeyOrExplainAsync(
        string vendor, string apiKey, IFileSystem fs, CancellationToken cancellationToken, ILogger? logger, AppDataPaths? paths) {
        try {
            await ConfigLoader.SaveApiKeyToJccAsync(vendor, apiKey, fs, cancellationToken, logger, paths).ConfigureAwait(false);
        } catch (Exception ex) when (ex is not OperationCanceledException) {
            throw new VendorValidationException(
                $"供应商 {vendor} 的定义已写入 vendors.yml，但 API Key 写入 auth.yml 后回读不一致：{ex.Message}", ex);
        }
    }
}
