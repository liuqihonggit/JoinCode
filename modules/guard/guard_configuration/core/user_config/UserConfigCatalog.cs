namespace Core.Configuration;

/// <summary>
/// 用户配置目录条目 —— 一个公开配置键给用户看的全部事实（ADR 0262）。
/// <para>元数据来自 <see cref="ConfigKeyRegistry"/>，当前值与写入来自 <see cref="IConfigurationService"/>，
/// 路径来自 <see cref="AppDataPaths"/>；TUI <c>/config guide</c> 与 GUI <c>config/*</c> 共用本形状。</para>
/// </summary>
public sealed record UserConfigEntry(
    string Key,
    string Type,
    string Description,
    IReadOnlyList<string> Options,
    string? CurrentValue,
    string FilePath,
    string FieldPath);

/// <summary>配置写入/移除的结果（公开签名必须使用具名 DTO，JCC10011）。</summary>
public sealed record UserConfigResult(bool Ok, string Message);

/// <summary>配置项的手改位置（文件绝对路径 + 文件内字段路径）。</summary>
public sealed record UserConfigLocation(string FilePath, string FieldPath);

/// <summary>
/// 通用用户配置中心共享目录（L1 <c>Guard.Configuration</c>，ADR 0262）。
/// <para>把 <c>settings.yml</c> 公开键的元数据、校验、读写与手改路径收敛到一处，供 TUI 与 GUI 消费；
/// 写入口委托 <see cref="IConfigurationService"/>，自带写后重读自证（ADR 0256）。</para>
/// </summary>
public sealed class UserConfigCatalog {
    private readonly IConfigurationService _config;
    private readonly AppDataPaths _paths;

    /// <summary>构造共享配置目录。</summary>
    /// <param name="config">共享配置服务（统一写 settings.yml 并回读自证）。</param>
    /// <param name="paths">应用数据路径（决定手改文件路径文案；默认取进程配置）。</param>
    public UserConfigCatalog(IConfigurationService config, AppDataPaths? paths = null) {
        _config = config;
        _paths = paths ?? AppDataPaths.Default;
    }

    /// <summary>按公开档清单产出目录（LINQ 链式装配，顺序即展示顺序）。</summary>
    public async Task<IReadOnlyList<UserConfigEntry>> DescribeAsync(CancellationToken cancellationToken = default) {
        var ordered = ConfigKeyRegistry.PublicKeys
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToArray();
        var profile = await _config.GetAsync(ConfigKeys.Profile, cancellationToken).ConfigureAwait(false);
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, _) in ordered) {
            values[key] = await _config.GetAsync(key, cancellationToken).ConfigureAwait(false);
        }
        return ordered
            .Select(pair => BuildEntry(pair.Key, pair.Value, values[pair.Key], profile))
            .ToArray();
    }

    /// <summary>构造单条目录项；字段路径与 <c>/config where</c> 同口径，<c>{profile}</c> 展开为当前供应商。</summary>
    private UserConfigEntry BuildEntry(string key, ConfigSetting setting, string? value, string? profile) =>
        new(
            key,
            setting.Type,
            setting.Description,
            ConfigKeyRegistry.OptionsOf(key) ?? [],
            value,
            _paths.SettingsFilePath,
            ResolveFieldPath(setting, profile));

    /// <summary>文件内字段路径（<c>{profile}</c> 有当前供应商时展开，否则保留占位符）。</summary>
    public static string ResolveFieldPath(ConfigSetting setting, string? profile) {
        var segments = setting.Path is { Length: > 0 }
            ? setting.Path
            : ["current", setting.Key];
        return string.Join('.', segments.Select(segment =>
            segment == ConfigKeyRegistry.ProfilePlaceholder
                ? (string.IsNullOrWhiteSpace(profile) ? "{当前供应商}" : profile)
                : segment));
    }

    /// <summary>校验输入并归一为规范值；返回用户可直接阅读的失败原因。</summary>
    public static bool TryValidate(string key, string rawValue, out string canonical, out string error) {
        canonical = rawValue;
        error = string.Empty;
        if (!ConfigKeyRegistry.IsPublic(key)) {
            var hint = string.Join(", ", ConfigKeyRegistry.Suggest(key));
            error = $"配置项 '{key}' 不在公开清单" + (hint.Length > 0 ? $"；你是不是想用: {hint}？" : "；用 /config list 查看可写键");
            return false;
        }
        if (ConfigKeyRegistry.Get(key) is not { } setting) {
            error = $"配置项 '{key}' 不存在";
            return false;
        }
        if (string.Equals(setting.Type, "boolean", StringComparison.OrdinalIgnoreCase)) {
            var lower = rawValue.Trim().ToLowerInvariant();
            if (lower is not ("true" or "false")) {
                error = $"无效取值: {key} = {rawValue}（可选: true/false）";
                return false;
            }
            canonical = lower;
            return true;
        }
        var options = ConfigKeyRegistry.OptionsOf(key);
        if (options is { Length: > 0 }) {
            var matched = options.FirstOrDefault(option => string.Equals(option, rawValue.Trim(), StringComparison.OrdinalIgnoreCase));
            if (matched is null) {
                error = $"无效取值: {key} = {rawValue}（可选: {string.Join('/', options)}）";
                return false;
            }
            canonical = matched;
        }
        return true;
    }

    /// <summary>写入公开键；经共享服务落盘并回读自证，返回面向用户的说明。</summary>
    public async Task<UserConfigResult> SetAsync(string key, string rawValue, CancellationToken cancellationToken = default) {
        if (!TryValidate(key, rawValue, out var canonical, out var error)) {
            return new UserConfigResult(false, error);
        }
        var saved = await _config.SetAsync(key, canonical, cancellationToken).ConfigureAwait(false);
        if (!saved) {
            return new UserConfigResult(false, $"写入失败: {key}（settings.yml 落盘或回读不一致，请检查磁盘写入权限后重试）");
        }
        return new UserConfigResult(true, $"已设置: {key} = {canonical}");
    }

    /// <summary>移除公开键（恢复默认）；未设置时视为幂等成功。</summary>
    public async Task<UserConfigResult> RemoveAsync(string key, CancellationToken cancellationToken = default) {
        if (!ConfigKeyRegistry.IsPublic(key)) {
            return new UserConfigResult(false, $"配置项 '{key}' 不在公开清单");
        }
        var current = await _config.GetAsync(key, cancellationToken).ConfigureAwait(false);
        if (current is null) {
            return new UserConfigResult(true, $"已恢复默认: {key}（当前未设置）");
        }
        var removed = await _config.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
        return removed
            ? new UserConfigResult(true, $"已恢复默认: {key}")
            : new UserConfigResult(false, $"移除失败: {key}（settings.yml 回读仍含旧值，请检查磁盘写入权限后重试）");
    }

    /// <summary>手改位置文案（键 → 文件 + 字段）。</summary>
    public async Task<UserConfigLocation> DescribeLocationAsync(string key, CancellationToken cancellationToken = default) {
        var profile = await _config.GetAsync(ConfigKeys.Profile, cancellationToken).ConfigureAwait(false);
        var setting = ConfigKeyRegistry.Get(key);
        return setting is null
            ? new UserConfigLocation(_paths.SettingsFilePath, $"current.{key}")
            : new UserConfigLocation(_paths.SettingsFilePath, ResolveFieldPath(setting, profile));
    }
}
