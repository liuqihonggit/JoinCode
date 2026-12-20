namespace JoinCode.Gui.Persistence;

/// <summary>
/// GUI 偏好持久化存储 — 读写 ~/.jcc/gui-preferences.yml（DSG070 外部配置统一 YAML；
/// 旧 gui-preferences.json 由 ConfigMigrationRunner v3 迁移归档，未迁移时仍可只读回退），
/// 通过 IFileSystem 抽象注入，生产用 PhysicalFileSystem，测试用 InMemoryFileSystem。
/// 文件不存在或损坏时返回默认 <see cref="GuiPreferences"/>，不阻塞 UI 启动。
/// </summary>
public sealed class GuiPreferencesStore {
    private readonly IFileSystem _fs;
    private readonly string _filePath;

    /// <summary>初始化 GuiPreferencesStore 实例</summary>
    public GuiPreferencesStore(IFileSystem fs, string? filePath = null) {
        _fs = fs;
        _filePath = filePath ?? AppDataConstants.Paths.GuiPreferencesFilePath;
    }

    /// <summary>偏好文件完整路径</summary>
    public string FilePath => _filePath;

    /// <summary>底层文件系统抽象 — 生产 PhysicalFileSystem，测试 InMemoryFileSystem。
    /// 供 MainViewModel 派生 ConfigurationService，保证测试不读写真实 ~/.jcc/settings.json。</summary>
    public IFileSystem FileSystem => _fs;

    /// <summary>加载偏好；文件不存在或损坏返回默认值，不抛异常（不阻塞 UI 启动）</summary>
    public async Task<GuiPreferences> LoadAsync() {
        try {
            var sourcePath = _fs.FileExists(_filePath)
                ? _filePath
                : JoinCode.Abstractions.Tools.ConfigTextFormat.LegacyJsonPath(_filePath);
            if (!_fs.FileExists(sourcePath))
                return new GuiPreferences();

            var text = await _fs.ReadAllText(sourcePath);
            var json = JoinCode.Abstractions.Tools.ConfigTextFormat.ToJson(_filePath, text);
            return RelaxedJsonSerializer.Deserialize(json, GuiJsonContext.Default.GuiPreferences)
                ?? new GuiPreferences();
        } catch (Exception) {
            return new GuiPreferences();
        }
    }

    /// <summary>保存偏好到磁盘（目录不存在则创建）</summary>
    public async Task SaveAsync(GuiPreferences preferences) {
        ArgumentNullException.ThrowIfNull(preferences);

        var dir = _fs.GetParentPath(_filePath);
        if (!string.IsNullOrEmpty(dir) && !_fs.DirectoryExists(dir))
            _fs.CreateDirectory(dir);

        var json = RelaxedJsonSerializer.Serialize(preferences, GuiJsonContext.Default);
        var text = JoinCode.Abstractions.Tools.ConfigTextFormat.FromJson(_filePath, json);
        await _fs.WriteAllText(_filePath, text);
    }
}