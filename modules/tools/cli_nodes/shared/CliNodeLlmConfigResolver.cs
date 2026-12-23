// 二级模型调用配置解析 — 与宿主保持同一真相：settings.yml（缺失回退旧 settings.json）+ providers_llm/<vendor>/config.yml 覆盖。
// 解析顺序与宿主 SettingsLoader 一致：子文件覆盖内联 vendor；密钥只从供应商声明的环境变量读取，不内置任何品牌默认值。
namespace JoinCode.CliNode.Llm;

internal static class CliNodeLlmConfigResolver {
    /// <summary>应用数据目录下的 settings.yml；目录名读 JCC_APP_DATA_FOLDER，文件名读 JCC_SETTINGS_FILE_NAME。</summary>
    public static string SettingsPath() {
        var folder = Environment.GetEnvironmentVariable("JCC_APP_DATA_FOLDER");
        if (string.IsNullOrWhiteSpace(folder)) folder = ".jcc";
        var directory = Path.IsPathRooted(folder)
            ? folder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), folder);
        var fileName = Environment.GetEnvironmentVariable("JCC_SETTINGS_FILE_NAME");
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "settings.yml";
        return Path.Combine(directory, fileName);
    }

    public static CliNodeLlmConfig Resolve() {
        var settingsPath = SettingsPath();
        var legacyPath = ConfigTextFormat.LegacyJsonPath(settingsPath);
        var actualPath = File.Exists(settingsPath) ? settingsPath : File.Exists(legacyPath) ? legacyPath : null;
        if (actualPath is null)
            throw new ArgumentException($"未找到 LLM 配置 {settingsPath}。请先运行 jcc 完成模型配置");

        var doc = DeserializeSettings(actualPath);
        var profile = doc.Current?.Profile ?? "";
        var vendorName = profile.Split('/')[0];
        if (vendorName.Length == 0 || doc.Vendor is null)
            throw new ArgumentException($"LLM 配置里的 current profile '{profile}' 没有对应的 vendor 配置。");
        if (!TryGetVendor(doc.Vendor, vendorName, out var vendor) || vendor is null)
            throw new ArgumentException($"LLM 配置里的 current profile '{profile}' 没有对应的 vendor 配置。");

        vendor = MergeProviderConfig(Path.GetDirectoryName(Path.GetFullPath(actualPath)) ?? "", vendorName, vendor);

        var protocol = (vendor.Protocol ?? "").Trim().ToLowerInvariant();
        if (protocol.Length == 0) protocol = CliNodeLlmProtocols.OpenAiCompatible;
        var endpoint = (vendor.Endpoint ?? "").TrimEnd('/');
        var model = vendor.Model ?? "";
        if (endpoint.Length == 0 || model.Length == 0)
            throw new ArgumentException($"vendor '{vendorName}' 缺少 endpoint/model 配置。");

        var envVar = (vendor.ApiKeyEnvVar ?? "").Trim();
        if (envVar.Length == 0) envVar = DeriveApiKeyEnvVar(vendorName);
        var apiKey = Environment.GetEnvironmentVariable(envVar) ?? "";
        if (apiKey.Length == 0)
            throw new ArgumentException($"未设置环境变量 {envVar}（vendor '{vendorName}' 的 API key），二级模型调用不可用。");
        return new CliNodeLlmConfig(vendorName, protocol, endpoint, model, apiKey);
    }

    private static SettingsDoc DeserializeSettings(string actualPath) {
        try {
            var text = File.ReadAllText(actualPath).TrimStart('\uFEFF');
            return JsonSerializer.Deserialize(
                ConfigTextFormat.ToJson(actualPath, text),
                CliNodeLlmJsonContext.Default.SettingsDoc)
                ?? throw new ArgumentException($"LLM 配置为空: {actualPath}");
        } catch (JsonException ex) {
            throw new ArgumentException($"LLM 配置解析失败: {ex.Message}");
        }
    }

    private static bool TryGetVendor(Dictionary<string, VendorCfg> vendors, string vendorName, out VendorCfg? vendor) {
        if (vendors.TryGetValue(vendorName, out vendor)) return true;
        foreach (var pair in vendors) {
            if (string.Equals(pair.Key, vendorName, StringComparison.OrdinalIgnoreCase)) {
                vendor = pair.Value;
                return true;
            }
        }
        vendor = null;
        return false;
    }

    private static VendorCfg MergeProviderConfig(string appDirectory, string vendorName, VendorCfg inline) {
        var configPath = Path.Combine(appDirectory, "providers_llm", vendorName, "config.yml");
        if (!File.Exists(configPath)) return inline;
        try {
            var text = File.ReadAllText(configPath).TrimStart('\uFEFF');
            var sub = JsonSerializer.Deserialize(
                ConfigTextFormat.ToJson(configPath, text),
                CliNodeLlmJsonContext.Default.VendorCfg);
            if (sub is null) return inline;
            return new VendorCfg {
                Provider = string.IsNullOrWhiteSpace(sub.Provider) ? inline.Provider : sub.Provider,
                Protocol = string.IsNullOrWhiteSpace(sub.Protocol) ? inline.Protocol : sub.Protocol,
                Endpoint = string.IsNullOrWhiteSpace(sub.Endpoint) ? inline.Endpoint : sub.Endpoint,
                Model = string.IsNullOrWhiteSpace(sub.Model) ? inline.Model : sub.Model,
                ApiKeyEnvVar = string.IsNullOrWhiteSpace(sub.ApiKeyEnvVar) ? inline.ApiKeyEnvVar : sub.ApiKeyEnvVar,
            };
        } catch (JsonException) {
            return inline;
        }
    }

    private static string DeriveApiKeyEnvVar(string vendorName)
        => vendorName.ToUpperInvariant().Replace('-', '_').Replace('.', '_') + "_API_KEY";
}