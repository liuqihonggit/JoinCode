namespace JoinCode.Gui.WebHost;

/// <summary>
/// 通用用户配置中心 RPC（ADR 0262）— config/catalog|set|remove|openDocument。
/// <para>目录、校验与写盘全部委托 L1 共享 <see cref="UserConfigCatalog"/>（与 TUI <c>/config guide</c> 同源），
/// 本类只做开关判定、参数编排与打开配置文件动作。</para>
/// </summary>
internal sealed class DshConfigRpcHandlers {
    private readonly DshHostServices _services;
    private readonly UserConfigCatalog _catalog;

    /// <summary>打开配置文件的系统动作（默认交给 shell；测试可替换）。</summary>
    internal Func<string, (bool Opened, string? Error)> OpenFile { get; set; } = OpenWithShell;

    /// <summary>构造处理器。</summary>
    internal DshConfigRpcHandlers(DshHostServices services) {
        _services = services;
        // 与 ConfigurationService / ConfigLoader / TUI /config 共用同一根解析点（ADR 0262）：
        // 展示的 FilePath 必须等于实际写入路径，不能因注入的 AppDataPaths 不同而分叉。
        _catalog = new UserConfigCatalog(new ConfigurationService(services.FileSystem), AppDataConstants.Paths);
    }

    /// <summary>config/catalog：公开键目录 + 真实 settings.yml 路径。</summary>
    public async Task<DshRpcResult> CatalogAsync(JsonElement args, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.UnifiedConfigCenterEnabled) return Disabled();
        var entries = await _catalog.DescribeAsync(cancellationToken).ConfigureAwait(false);
        var view = new DshConfigCatalogView {
            Enabled = true,
            OpenDocumentEnabled = JccFeatureFlags.UnifiedConfigCenterOpenDocumentEnabled,
            FilePath = _services.Paths.SettingsFilePath,
            Entries = [.. entries.Select(entry => new DshConfigEntry {
                Key = entry.Key,
                Type = entry.Type,
                Description = entry.Description,
                Options = [.. entry.Options],
                CurrentValue = entry.CurrentValue,
                FilePath = entry.FilePath,
                FieldPath = entry.FieldPath,
            })],
        };
        return DshRpcResults.Ok(JsonSerializer.SerializeToElement(view, DshJsonContext.Default.DshConfigCatalogView));
    }

    /// <summary>config/set：经共享目录校验、落盘与回读自证。</summary>
    public async Task<DshRpcResult> SetAsync(JsonElement args, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.UnifiedConfigCenterEnabled) return Disabled();
        var request = ReadArgs(args, "config/set", out var error);
        if (request is null) return DshRpcResults.Fail("config/rejected", error);
        var result = await _catalog.SetAsync(request.Value.Key, request.Value.Value ?? string.Empty, cancellationToken).ConfigureAwait(false);
        if (!result.Ok) return DshRpcResults.Fail("config/rejected", result.Message);
        return OkString(result.Message);
    }

    /// <summary>config/remove：恢复默认（未设置时幂等成功）。</summary>
    public async Task<DshRpcResult> RemoveAsync(JsonElement args, CancellationToken cancellationToken) {
        if (!JccFeatureFlags.UnifiedConfigCenterEnabled) return Disabled();
        var request = ReadArgs(args, "config/remove", out var error);
        if (request is null) return DshRpcResults.Fail("config/rejected", error);
        var result = await _catalog.RemoveAsync(request.Value.Key, cancellationToken).ConfigureAwait(false);
        if (!result.Ok) return DshRpcResults.Fail("config/rejected", result.Message);
        return OkString(result.Message);
    }

    /// <summary>config/openDocument：打开真实主配置 settings.yml（子开关控制）。</summary>
    public DshRpcResult OpenDocument(JsonElement args) {
        if (!JccFeatureFlags.UnifiedConfigCenterEnabled) return Disabled();
        if (!JccFeatureFlags.UnifiedConfigCenterOpenDocumentEnabled) {
            return DshRpcResults.Fail("config/open-disabled",
                "打开配置文件已关闭（JCC_UNIFIED_CONFIG_CENTER_OPEN_DOCUMENT=false）：面板仅展示文件路径，可直接用编辑器打开");
        }
        var path = _services.Paths.SettingsFilePath;
        var (opened, error) = OpenFile(path);
        return opened
            ? OkString($"已打开配置文件: {path}")
            : DshRpcResults.Fail("config/open-failed", $"{error ?? "无法启动系统默认程序"}。请在文件管理器中直接打开 {path}。");
    }

    /// <summary>解析 key/value 参数并给出面向用户的格式引导。</summary>
    private static (string Key, string? Value)? ReadArgs(JsonElement args, string method, out string error) {
        error = string.Empty;
        DshConfigKeyArgs? request;
        try {
            request = args.Deserialize(DshJsonContext.Default.DshConfigKeyArgs);
        } catch (System.Text.Json.JsonException ex) {
            error = $"{method} 参数无法解析：{ex.Message}";
            return null;
        }
        var key = request?.Key?.Trim();
        if (string.IsNullOrEmpty(key)) {
            error = $"{method} 需要 key（config/set 另需 value）；收到空参数";
            return null;
        }
        return (key, request?.Value);
    }

    private static (bool Opened, string? Error) OpenWithShell(string path) {
        try {
            using var process = Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            return (true, null);
        } catch (Exception ex) {
            return (false, $"config/openDocument 启动默认程序失败：{ex.Message}");
        }
    }

    private static DshRpcResult OkString(string message) =>
        DshRpcResults.Ok(JsonSerializer.SerializeToElement(message, DshJsonContext.Default.String));

    private static DshRpcResult Disabled() =>
        DshRpcResults.Fail("config/disabled", "通用用户配置中心已关闭（JCC_UNIFIED_CONFIG_CENTER=false）；请设置该环境变量后重启，或直接使用 /config 命令");
}
