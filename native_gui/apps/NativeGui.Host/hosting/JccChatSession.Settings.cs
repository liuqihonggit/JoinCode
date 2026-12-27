namespace JoinCode.Gui.Hosting;

internal sealed partial class JccChatSession {
    /// <summary>settings.json 变更转发 — theme 键变更时解析为 ThemeKind 并触发 ThemeChanged</summary>
    private void OnSettingChanged(object? sender, SettingChangeEventArgs e) {
        if (e.Key == ConfigKeys.Theme && e.NewValue is not null) {
            var theme = ThemeKindExtensions.FromValue(e.NewValue) ?? ThemeKind.Auto;
            ThemeChanged?.Invoke(this, theme);
        }
    }


    /// <summary>当前供应商名称（deepseek/openai/azure/anthropic/agnes/sensenova）</summary>
    public string CurrentVendor => _config.Provider.Vendor;

    /// <summary>当前启用的模型 ID</summary>
    public string CurrentModelId => _config.Provider.ModelId;

    /// <summary>配置文件驱动的供应商→模型列表映射（改 settings.json vendor 自动驱动下拉）</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> VendorModelMap { get; private set; }

    /// <summary>刷新 VendorModelMap（热重载入口）</summary>
    public void RefreshVendorModelMap() {
        VendorModelMap = BuildVendorModelMap();
    }

    /// <summary>切换会话 — 通过 IChatContextManager.SwitchSession 按 sessionId 隔离对话历史</summary>
    public void SwitchSession(string sessionId) {
        var ctxMgr = _services.GetService<IChatContextManager>();
        ctxMgr?.SwitchSession(SessionId.From(sessionId));
    }

    /// <summary>
    /// 轮内注入（B11）— 投递到引擎的 steer 邮箱，由查询循环在下一 step 开头落成用户消息。
    /// 邮箱是单例（按会话寻址），因此投递与会话切换顺序无关。
    /// </summary>
    /// <param name="sessionId">目标会话</param>
    /// <param name="text">用户输入文本</param>
    /// <returns>投递成功 true；引擎未装配邮箱返回 false（调用方据此回 session/steer-unavailable）</returns>
    public bool TrySteerInput(string sessionId, string text) {
        if (_services.GetService<ISteerInputMailbox>() is not { } mailbox) {
            return false;
        }
        mailbox.Enqueue(SessionId.From(sessionId), text);
        return true;
    }

    /// <summary>
    /// 从持久化历史灌入底层对话上下文 — GUI 新进程 StateService 内存为空，
    /// 先 ClearMessagesAsync 清空当前桶，再逐条灌入历史消息到 IChatContextManager。
    /// 对齐 CLI /resume 的 LoadContextAsync 语义。
    /// </summary>
    public async Task LoadHistoryAsync(IReadOnlyList<EngineHistoryMessage> messages, CancellationToken cancellationToken = default) {
        var ctxMgr = _services.GetService<IChatContextManager>();
        if (ctxMgr is null)
            return;

        await ctxMgr.ClearMessagesAsync(cancellationToken);
        foreach (var (role, content) in messages) {
            if (string.IsNullOrWhiteSpace(content))
                continue;
            switch (role) {
                case MessageRole.User:
                await ctxMgr.AddUserMessageAsync(content, cancellationToken: cancellationToken);
                break;
                case MessageRole.Assistant:
                await ctxMgr.AddAssistantMessageAsync(content, cancellationToken);
                break;
                case MessageRole.Tool:
                await ctxMgr.AddToolResultMessageAsync(content, new Dictionary<string, JsonElement>(), cancellationToken);
                break;
            }
        }
    }

    private IReadOnlyDictionary<string, IReadOnlyList<string>> BuildVendorModelMap() {
        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in _modelConfigLoader.Config.Providers) {
            map[kvp.Key] = kvp.Value.Models.Select(m => m.Id).ToArray();
        }
        return map;
    }

    /// <summary>
    /// 切换当前模型 — 回写 WorkflowConfig + 持久化 vendor[profile].model 到 settings.json
    /// </summary>
    public async Task SetModelAsync(string modelId, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(modelId))
            throw new System.ArgumentException("模型 ID 不能为空", nameof(modelId));
        _config.Provider.ModelId = modelId;

        // 双写：平铺键 "model" 对齐 CLI ModelCommand.ApplyModelSwitchAsync（configService 缓存+磁盘，
        // DoctorCommand 等跨前端消费方可见）；嵌套键 vendor[profile].model 是 SettingsMapper
        // 启动读取的唯一模型来源，两者缺一不可。
        var configService = _services.GetService<IConfigurationService>();
        if (configService is not null)
            await configService.SetAsync("model", modelId, cancellationToken);

        await UpdateVendorProfileModelAsync(modelId, cancellationToken);
    }

    /// <summary>
    /// 切换当前供应商 — 回写 WorkflowConfig + 持久化 profile 到 settings.json。
    /// <para>装配了共享 <see cref="IProviderSwitchService"/> 时先重载供应商定义再整组切换
    /// （协议/端点/凭据/定义/默认模型一起换，ADR 0170），否则退回只改 Vendor 的降级路径；
    /// 重载让运行期新增的自定义供应商（vendors.yml）立即可切换（ADR 0254）。</para>
    /// </summary>
    public async Task SetVendorAsync(string vendor, CancellationToken cancellationToken = default) {
        if (string.IsNullOrWhiteSpace(vendor))
            throw new System.ArgumentException("供应商名称不能为空", nameof(vendor));

        var registry = _services.GetService<IProviderDefinitionRegistry>();
        if (registry is not null) {
            await Core.Configuration.Providers.ProviderDefinitionRegistry.ReloadIfSupportedAsync(registry);
        }
        var switchService = _services.GetService<IProviderSwitchService>();
        if (switchService is not null && switchService.SwitchTo(vendor).Applied) {
            var persistService = _services.GetService<IConfigurationService>();
            if (persistService is not null) {
                await persistService.SetAsync("profile", vendor, cancellationToken);
            }
            if (!string.IsNullOrEmpty(_config.Provider.ModelId))
                await UpdateVendorProfileModelAsync(vendor, _config.Provider.ModelId, cancellationToken);
            RefreshVendorModelMap();
            return;
        }

        _config.Provider.Vendor = vendor;

        var defaultModelId = _modelConfigLoader.GetDefaultModelId(vendor);
        if (!string.IsNullOrEmpty(defaultModelId))
            _config.Provider.ModelId = defaultModelId;

        var configService = _services.GetService<IConfigurationService>();
        if (configService is not null) {
            await configService.SetAsync("profile", vendor, cancellationToken);
        }

        if (!string.IsNullOrEmpty(defaultModelId))
            await UpdateVendorProfileModelAsync(vendor, defaultModelId, cancellationToken);
    }

    /// <summary>
    /// 更新供应商密钥的运行时副本 — 模型页 set/unset 后调用；只改当前供应商，其他供应商下次切换时读 auth.json。
    /// </summary>
    public Task SetCredentialAsync(string provider, string? value, CancellationToken cancellationToken = default) {
        if (string.Equals(provider, _config.Provider.Vendor, StringComparison.OrdinalIgnoreCase)) {
            _config.Provider.ApiKey = value ?? "";
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// 更新 settings.json 的 vendor[profile].model — 直接用 JsonNode 操作嵌套键
    /// </summary>
    private async Task UpdateVendorProfileModelAsync(string profileName, string modelId, CancellationToken ct) {
        var fs = _services.GetService<IFileSystem>() ?? new IO.FileSystem.PhysicalFileSystem();
        var path = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            AppDataConstants.AppDataFolder,
            AppDataConstants.SettingsFileName);
        if (!fs.FileExists(path)) return;
        try {
            await fs.EditFileAsync<bool>(path, async (bytes, cancellationToken) => {
                var (content, encoding) = FileEncodingDetector.DecodeBytes(bytes);
                var node = System.Text.Json.Nodes.JsonNode.Parse(content);
                if (node is null) return new EditFileTransformResult<bool>(null, false);
                var vendorNode = node["vendor"];
                if (vendorNode is null) {
                    vendorNode = new System.Text.Json.Nodes.JsonObject();
                    node["vendor"] = vendorNode;
                }
                var profileNode = vendorNode[profileName];
                if (profileNode is null) {
                    profileNode = new System.Text.Json.Nodes.JsonObject();
                    vendorNode[profileName] = profileNode;
                }
                profileNode["model"] = modelId;
                var newJson = node.ToJsonString();
                var newBytes = FileEncodingDetector.EncodeString(newJson, encoding);
                return new EditFileTransformResult<bool>(newBytes, true);
            }, ct);
        } catch (Exception ex) {
            System.Console.Error.WriteLine($"更新 vendor profile model 失败: {profileName} - {ex.Message}");
        }
    }

    /// <summary>
    /// 更新当前 profile 的 model — 用 _config.CurrentProfile 推导 profile 名
    /// </summary>
    private Task UpdateVendorProfileModelAsync(string modelId, CancellationToken ct) {
        var profile = _config.CurrentProfile;
        if (string.IsNullOrEmpty(profile))
            profile = _config.Provider.Vendor;
        if (string.IsNullOrEmpty(profile))
            return Task.CompletedTask;
        return UpdateVendorProfileModelAsync(profile, modelId, ct);
    }

    /// <summary>
    /// 当前推理力度 — 经共享 IExecutionSettingsProvider 读取（默认 Auto）。
    /// 未注册时回退 Auto（对齐 CLI ShowCurrentEffort 的 fallback 语义）。
    /// </summary>
    public EffortLevel EffortLevel => _executionSettings?.EffortLevel ?? EffortLevel.Auto;

    /// <summary>
    /// 设置推理力度并持久化 — 对齐 CLI EffortCommand.PersistEffortAsync：
    /// auto 移除 effortLevel 键，其它级别写入 settings.json。
    /// </summary>
    public async Task SetEffortLevelAsync(EffortLevel effortLevel, CancellationToken cancellationToken = default) {
        if (_executionSettings is not null) {
            _executionSettings.EffortLevel = effortLevel;
        }

        var configService = _services.GetService<IConfigurationService>();
        if (configService is not null) {
            if (effortLevel is EffortLevel.Auto) {
                await configService.RemoveAsync(ConfigKeys.EffortLevel, cancellationToken);
            } else {
                await configService.SetAsync(ConfigKeys.EffortLevel, effortLevel.ToValue(), cancellationToken);
            }
        }
    }

    /// <summary>初始化会话 — 引擎会话无需额外初始化，空实现</summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    /// <summary>
    /// 当前温度 — 经共享 IExecutionSettingsProvider 读取（未设置返回 null → 引擎回退 LlmParameters.Chat）。
    /// </summary>
    public float? Temperature => _executionSettings?.Temperature;

    /// <summary>
    /// 当前最大长度 — 经共享 IExecutionSettingsProvider 读取（未设置返回 null → 引擎回退 LlmParameters.Chat）。
    /// </summary>
    public int? MaxTokens => _executionSettings?.MaxTokens;

    /// <summary>
    /// 设置温度并即时生效 — 写入共享 ExecutionSettingsProvider，ChatOptionsFactory 下次创建即覆盖默认值。
    /// </summary>
    public Task SetTemperatureAsync(float temperature, CancellationToken cancellationToken = default) {
        if (_executionSettings is not null) {
            _executionSettings.Temperature = temperature;
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// 设置最大长度并即时生效 — 写入共享 ExecutionSettingsProvider，ChatOptionsFactory 下次创建即覆盖默认值。
    /// </summary>
    public Task SetMaxTokensAsync(int maxTokens, CancellationToken cancellationToken = default) {
        if (_executionSettings is not null) {
            _executionSettings.MaxTokens = maxTokens;
        }
        return Task.CompletedTask;
    }
}
