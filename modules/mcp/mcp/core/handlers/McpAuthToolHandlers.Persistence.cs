namespace McpToolDispatch;

/// <summary>
/// McpAuthToolHandlers 持久化方法 — partial class，分离文件 IO 逻辑。
/// 序列化到 ~/.jcc/mcp/auth.yml（YAML 为用户可见格式，DSG070），支持 CLI 无状态模式跨进程共享认证配置。
/// 包含敏感信息（API Key/Token/Password），因为 ~/.jcc/ 是用户私有目录。
/// </summary>
public sealed partial class McpAuthToolHandlers {
    private readonly IFileSystem? _authPersistenceFs;
    private readonly string? _authStateFilePath;
    private readonly FireAndForgetTask<Unit> _loadTask;

    /// <summary>
    /// 获取 MCP 认证状态文件路径: ~/.jcc/mcp/auth.yml
    /// </summary>
    private static string GetAuthStateFilePath() {
        return Path.Combine(
            AppDataConstants.Paths.McpDirectory,
            AppDataConstants.McpAuthFileName);
    }

    /// <summary>
    /// 从磁盘加载 MCP 认证配置。文件不存在或读取失败时静默跳过。
    /// </summary>
    private async Task LoadAuthStateAsync() {
        if (_authPersistenceFs is null || _authStateFilePath is null) return;

        try {
            // 用户可见格式 YAML（DSG070）；未迁移的旧 auth.json 仍可只读回退
            var sourcePath = _authPersistenceFs.FileExists(_authStateFilePath)
                ? _authStateFilePath
                : JoinCode.Abstractions.Tools.ConfigTextFormat.LegacyJsonPath(_authStateFilePath);
            if (!_authPersistenceFs.FileExists(sourcePath)) return;

            var text = await _authPersistenceFs.ReadAllText(sourcePath).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text)) return;

            var json = JoinCode.Abstractions.Tools.ConfigTextFormat.ToJson(_authStateFilePath, text);
            var data = RelaxedJsonSerializer.Deserialize(json, McpClientJsonContext.Default.McpAuthStateData);
            if (data?.AuthConfigs is null) return;

            foreach (var entry in data.AuthConfigs) {
                RestoreAuthProvider(entry);
            }
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "加载 MCP 认证状态失败，将使用空状态启动");
        }
    }

    /// <summary>
    /// 根据持久化记录恢复认证提供者到内存字典。
    /// </summary>
    private void RestoreAuthProvider(McpAuthEntry entry) {
        IMcpAuthProvider? provider = null;

        switch (entry.AuthType) {
            case "ApiKey":
            if (!string.IsNullOrEmpty(entry.ApiKey))
                provider = new ApiKeyAuthProvider(entry.ApiKey, entry.HeaderName ?? "X-API-Key");
            break;

            case "Bearer":
            if (!string.IsNullOrEmpty(entry.Token))
                provider = new BearerAuthProvider(entry.Token);
            break;

            case "Basic":
            if (!string.IsNullOrEmpty(entry.Username) && entry.Password is not null)
                provider = new BasicAuthProvider(entry.Username, entry.Password);
            break;

            case "OAuth2":
            if (!string.IsNullOrEmpty(entry.ClientId) && !string.IsNullOrEmpty(entry.ClientSecret) && !string.IsNullOrEmpty(entry.TokenUrl)) {
                provider = new OAuth2AuthProvider(new OAuth2ProviderOptions {
                    ClientId = entry.ClientId,
                    ClientSecret = entry.ClientSecret,
                    TokenUrl = entry.TokenUrl,
                    Scopes = entry.Scopes ?? new List<string>(),
                    HttpClient = _httpClientProvider?.GetClient(),
                    Logger = _logger,
                });
            }
            break;
        }

        if (provider is not null) {
            SetProvider(entry.AuthName, provider);
        }
    }

    /// <summary>
    /// 保存单条认证配置到磁盘（增量更新）。
    /// </summary>
    private async Task SaveAuthEntryAsync(McpAuthEntry entry, CancellationToken ct) {
        if (_authPersistenceFs is null || _authStateFilePath is null) return;

        // 持久化失败必须向上抛出：调用方已返回 Error/ToolResult，AI 才能知道凭据没有真正落盘
        var data = await LoadAuthStateDataAsync().ConfigureAwait(false) ?? new McpAuthStateData();
        var existing = data.AuthConfigs.FirstOrDefault(x => x.AuthName == entry.AuthName);
        if (existing is not null) {
            data.AuthConfigs.Remove(existing);
        }
        data.AuthConfigs.Add(entry);

        await WriteAuthStateDataAsync(data, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 从磁盘移除单条认证配置。
    /// </summary>
    private async Task RemoveAuthEntryAsync(string authName, CancellationToken ct) {
        if (_authPersistenceFs is null || _authStateFilePath is null) return;

        var data = await LoadAuthStateDataAsync().ConfigureAwait(false);
        if (data is null) return;

        var existing = data.AuthConfigs.FirstOrDefault(x => x.AuthName == authName);
        if (existing is not null) {
            data.AuthConfigs.Remove(existing);
            await WriteAuthStateDataAsync(data, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 保存当前所有认证配置到磁盘（全量覆盖）。
    /// </summary>
    private async Task SaveAuthStateAsync(CancellationToken ct) {
        if (_authPersistenceFs is null || _authStateFilePath is null) return;

        try {
            var entries = new List<McpAuthEntry>();
            foreach (var (name, provider) in _authProviders) {
                var entry = BuildAuthEntryFromProvider(name, provider);
                if (entry is not null) entries.Add(entry);
            }

            var data = new McpAuthStateData { AuthConfigs = entries };
            await WriteAuthStateDataAsync(data, ct).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger?.LogWarning(ex, "保存 MCP 认证状态失败");
        }
    }

    /// <summary>
    /// 从内存 provider 构建持久化记录（仅限可提取属性的类型）。
    /// OAuth2 因属性私有，需在各方法中直接构建 entry 保存。
    /// </summary>
    private static McpAuthEntry? BuildAuthEntryFromProvider(string name, IMcpAuthProvider provider) {
        var authType = provider.AuthType.ToString();

        switch (provider) {
            case ApiKeyAuthProvider keyProvider:
            return new McpAuthEntry {
                AuthName = name,
                AuthType = authType,
                ApiKey = keyProvider.ApiKey,
                HeaderName = keyProvider.HeaderName
            };

            case BearerAuthProvider bearerProvider:
            return new McpAuthEntry {
                AuthName = name,
                AuthType = authType,
                Token = bearerProvider.Token
            };

            case BasicAuthProvider basicProvider:
            return new McpAuthEntry {
                AuthName = name,
                AuthType = authType,
                Username = basicProvider.Username,
                Password = basicProvider.Password
            };

            default:
            return null;
        }
    }

    private async Task<McpAuthStateData?> LoadAuthStateDataAsync() {
        if (_authPersistenceFs is null || _authStateFilePath is null) return null;
        var sourcePath = _authPersistenceFs.FileExists(_authStateFilePath)
            ? _authStateFilePath
            : JoinCode.Abstractions.Tools.ConfigTextFormat.LegacyJsonPath(_authStateFilePath);
        if (!_authPersistenceFs.FileExists(sourcePath)) return null;

        var text = await _authPersistenceFs.ReadAllText(sourcePath).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(text)) return null;

        var json = JoinCode.Abstractions.Tools.ConfigTextFormat.ToJson(_authStateFilePath, text);
        return RelaxedJsonSerializer.Deserialize(json, McpClientJsonContext.Default.McpAuthStateData);
    }

    private async Task WriteAuthStateDataAsync(McpAuthStateData data, CancellationToken ct) {
        if (_authPersistenceFs is null || _authStateFilePath is null) return;

        var json = RelaxedJsonSerializer.Serialize(data, McpClientJsonContext.Default);
        var text = JoinCode.Abstractions.Tools.ConfigTextFormat.FromJson(_authStateFilePath, json);
        var dir = Path.GetDirectoryName(_authStateFilePath);
        if (!string.IsNullOrEmpty(dir) && !_authPersistenceFs.DirectoryExists(dir)) {
            _authPersistenceFs.CreateDirectory(dir);
        }

        await _authPersistenceFs.WriteAllText(_authStateFilePath, text).ConfigureAwait(false);
    }
}