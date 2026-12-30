
namespace JoinCode.Abstractions.Configuration.Llm;

/// <summary>
/// 模型配置查询服务 — 数据从 SettingsJson.Vendor 流入，不碰文件
/// 通过 ApplyProviders 接收数据，所有查询方法操作内存索引
/// </summary>
public sealed class ModelConfigLoader : IModelConfigLoader {
    /// <summary>
    /// 不可变模型配置索引 — 从 ModelConfigRoot 一次性构建的全部检索结构。
    /// 作为 ModelConfigLoader 的唯一数据源，通过 CAS 原子交换发布，查询端零锁读取，无死锁。
    /// </summary>
    private sealed class ModelConfigIndex {
        public readonly ModelConfigRoot Config;
        public readonly FrozenDictionary<string, ModelItemConfig> ModelById;
        public readonly FrozenDictionary<string, ModelItemConfig> ModelByMarker;
        public readonly FrozenDictionary<string, ModelEntry[]> ModelsByProvider;
        public readonly FrozenDictionary<string, FrozenDictionary<string, ModelItemConfig>> ModelByProviderAndId;
        public readonly FrozenDictionary<string, FrozenDictionary<string, string>> AliasByProviderAndInput;
        public readonly FrozenDictionary<string, string> ProviderByModelId;
        public readonly FrozenDictionary<string, string> ProviderByMarker;

        /// <summary>构建不可变配置索引 — 所有检索结构在同一调用中构建，保证相互一致。</summary>
        public ModelConfigIndex(
            ModelConfigRoot config,
            FrozenDictionary<string, ModelItemConfig> modelById,
            FrozenDictionary<string, ModelItemConfig> modelByMarker,
            FrozenDictionary<string, ModelEntry[]> modelsByProvider,
            FrozenDictionary<string, FrozenDictionary<string, ModelItemConfig>> modelByProviderAndId,
            FrozenDictionary<string, FrozenDictionary<string, string>> aliasByProviderAndInput,
            FrozenDictionary<string, string> providerByModelId,
            FrozenDictionary<string, string> providerByMarker) {
            Config = config;
            ModelById = modelById;
            ModelByMarker = modelByMarker;
            ModelsByProvider = modelsByProvider;
            ModelByProviderAndId = modelByProviderAndId;
            AliasByProviderAndInput = aliasByProviderAndInput;
            ProviderByModelId = providerByModelId;
            ProviderByMarker = providerByMarker;
        }

        public static readonly ModelConfigIndex Empty = new(
            new ModelConfigRoot(),
            FrozenDictionary<string, ModelItemConfig>.Empty,
            FrozenDictionary<string, ModelItemConfig>.Empty,
            FrozenDictionary<string, ModelEntry[]>.Empty,
            FrozenDictionary<string, FrozenDictionary<string, ModelItemConfig>>.Empty,
            FrozenDictionary<string, FrozenDictionary<string, string>>.Empty,
            FrozenDictionary<string, string>.Empty,
            FrozenDictionary<string, string>.Empty);

        /// <summary>从配置根一次性构建全部索引 — 唯一的构建入口。</summary>
        public static ModelConfigIndex Build(ModelConfigRoot config) {
            return new ModelConfigIndex(
                config,
                BuildModelById(config),
                BuildModelByMarker(config),
                BuildModelsByProvider(config),
                BuildModelByProviderAndId(config),
                BuildAliasByProviderAndInput(config),
                BuildProviderByModelId(config),
                BuildProviderByMarker(config));
        }

        private static FrozenDictionary<string, ModelItemConfig> BuildModelById(ModelConfigRoot config) {
            var candidates = new Dictionary<string, List<ModelItemConfig>>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in config.Providers) {
                if (provider.Value?.Models is null) continue;
                foreach (var model in provider.Value.Models) {
                    if (!candidates.TryGetValue(model.Id, out var list)) {
                        list = [];
                        candidates[model.Id] = list;
                    }
                    list.Add(model);
                }
            }
            // 裸 ID 仅在全局唯一时可作为查询入口；跨供应商同名模型必须使用 provider/modelId 标记
            return candidates
                .Where(static pair => pair.Value.Count == 1)
                .ToFrozenDictionary(static pair => pair.Key, static pair => pair.Value[0], StringComparer.OrdinalIgnoreCase);
        }

        private static FrozenDictionary<string, ModelItemConfig> BuildModelByMarker(ModelConfigRoot config) {
            var dict = new Dictionary<string, ModelItemConfig>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in config.Providers) {
                if (provider.Value?.Models is null) continue;
                foreach (var model in provider.Value.Models) {
                    var marker = ModelMarker.Create(provider.Key, model.Id);
                    dict[marker.Value] = model;
                }
            }
            return dict.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        }

        private static FrozenDictionary<string, string> BuildProviderByMarker(ModelConfigRoot config) {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in config.Providers) {
                if (provider.Value?.Models is null) continue;
                foreach (var model in provider.Value.Models) {
                    var marker = ModelMarker.Create(provider.Key, model.Id);
                    dict[marker.Value] = provider.Key;
                }
            }
            return dict.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        }

        private static FrozenDictionary<string, ModelEntry[]> BuildModelsByProvider(ModelConfigRoot config) {
            var dict = new Dictionary<string, ModelEntry[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in config.Providers) {
                var models = provider.Value?.Models;
                if (models is null) {
                    dict[provider.Key] = [];
                    continue;
                }
                var entries = new ModelEntry[models.Count];
                for (var i = 0; i < models.Count; i++) {
                    var m = models[i];
                    entries[i] = new ModelEntry(m.Id, m.DisplayName, m.ContextWindow, m.Description);
                }
                dict[provider.Key] = entries;
            }
            return dict.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>两层嵌套 provider → (modelId → config)，消除复合 key 拼接，零分配 O(1) 查找。</summary>
        private static FrozenDictionary<string, FrozenDictionary<string, ModelItemConfig>> BuildModelByProviderAndId(ModelConfigRoot config) {
            var outer = new Dictionary<string, FrozenDictionary<string, ModelItemConfig>>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in config.Providers) {
                var inner = new Dictionary<string, ModelItemConfig>(StringComparer.OrdinalIgnoreCase);
                if (provider.Value?.Models is not null) {
                    foreach (var model in provider.Value.Models) {
                        inner[model.Id] = model;
                    }
                }
                outer[provider.Key] = inner.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
            }
            return outer.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>两层嵌套 provider → (alias → modelId)，消除复合 key 拼接，零分配 O(1) 查找。</summary>
        private static FrozenDictionary<string, FrozenDictionary<string, string>> BuildAliasByProviderAndInput(ModelConfigRoot config) {
            var outer = new Dictionary<string, FrozenDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in config.Providers) {
                var inner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (provider.Value?.Models is not null) {
                    foreach (var model in provider.Value.Models) {
                        if (model.Aliases is null) continue;
                        foreach (var alias in model.Aliases) {
                            inner[alias] = model.Id;
                        }
                    }
                }
                outer[provider.Key] = inner.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
            }
            return outer.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>modelId → providerName 索引，供 FindProviderByModelId O(1) 查找（仅保留全局无歧义的裸 ID）。</summary>
        private static FrozenDictionary<string, string> BuildProviderByModelId(ModelConfigRoot config) {
            var candidates = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var provider in config.Providers) {
                if (provider.Value?.Models is null) continue;
                foreach (var model in provider.Value.Models) {
                    if (!candidates.TryGetValue(model.Id, out var list)) {
                        list = [];
                        candidates[model.Id] = list;
                    }
                    list.Add(provider.Key);
                }
            }
            return candidates
                .Where(static pair => pair.Value.Count == 1)
                .ToFrozenDictionary(static pair => pair.Key, static pair => pair.Value[0], StringComparer.OrdinalIgnoreCase);
        }
    }

    private ModelConfigIndex _index = ModelConfigIndex.Empty;

    public ModelConfigLoader() { }

    /// <summary>获取当前模型配置根节点。</summary>
    public ModelConfigRoot Config => Volatile.Read(ref _index).Config;

    /// <summary>
    /// 从 SettingsJson.Vendor 构建的 providers 数据灌入 — 唯一的数据入口
    /// 由 Core 层在加载 settings.json 后调用，热重载时再次调用
    /// <para>当 DefaultModelId 为空时，自动取 Models 列表第一个模型的 ID 作为默认值</para>
    /// </summary>
    public void ApplyProviders(Dictionary<string, ModelProviderConfig> providers) {
        ArgumentNullException.ThrowIfNull(providers);
        var normalized = new Dictionary<string, ModelProviderConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawProviderName, rawConfig) in providers) {
            if (rawConfig is null) continue;
            var providerName = rawProviderName.Trim();
            var models = NormalizeModels(providerName, rawConfig.Models);
            if (string.IsNullOrEmpty(providerName) && models.Count > 0)
                throw new InvalidOperationException("模型配置非法: 供应商标识不能为空（模型唯一标记格式为 provider/modelId）。");

            var modelsById = new Dictionary<string, ModelItemConfig>(StringComparer.OrdinalIgnoreCase);
            foreach (var model in models) modelsById.TryAdd(model.Id, model);
            var fastDefault = models.FirstOrDefault(static m => m.Capabilities?.FastMode == true) ?? models.FirstOrDefault();
            var defaultModelId = ResolveDefaultModelId(rawConfig.DefaultModelId, modelsById, fastDefault);
            var defaultFastModelId = ResolveDefaultModelId(rawConfig.DefaultFastModelId, modelsById, fastDefault);
            normalized[providerName] = rawConfig with {
                DefaultModelId = defaultModelId,
                DefaultFastModelId = defaultFastModelId,
                Models = models,
            };
        }
        var newIndex = ModelConfigIndex.Build(new ModelConfigRoot { Providers = normalized });
        Interlocked.Exchange(ref _index, newIndex);
    }

    /// <summary>规范化并校验模型列表 — 每个模型只保留 Id 这一个唯一标记，CanonicalId 归一为 Id，重复标记直接拒绝。</summary>
    private static List<ModelItemConfig> NormalizeModels(string providerName, List<ModelItemConfig>? models) {
        if (models is null || models.Count == 0) return [];
        var result = new List<ModelItemConfig>(models.Count);
        var seenMarkers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var model in models) {
            if (!ModelMarker.TryCreate(providerName, model.Id, out var marker)) {
                throw new InvalidOperationException(
                    $"模型配置非法: provider='{providerName}', modelId='{model.Id}'。模型唯一标记必须形如 provider/modelId，且不能为空、包含空白或控制字符，供应商不能含 '/'。");
            }
            if (!seenMarkers.Add(marker.Value))
                throw new InvalidOperationException($"模型标记重复: {marker.Value}（同一供应商下每个模型只能有唯一标记）。");
            result.Add(model with { Id = marker.ModelId, CanonicalId = marker.ModelId });
        }
        return result;
    }

    private static string ResolveDefaultModelId(string? configured, Dictionary<string, ModelItemConfig> modelsById, ModelItemConfig? fallback) {
        if (string.IsNullOrWhiteSpace(configured)) return fallback?.Id ?? string.Empty;
        var trimmed = configured.Trim();
        var match = modelsById.GetValueOrDefault(trimmed);
        return match?.Id ?? trimmed;
    }

    /// <summary>按供应商名称获取供应商配置。</summary>
    public ModelProviderConfig? GetProviderConfig(string providerName) {
        return Volatile.Read(ref _index).Config.Providers.GetValueOrDefault(providerName);
    }

    /// <summary>获取指定供应商的默认模型 ID。</summary>
    public string GetDefaultModelId(string providerName) {
        return GetProviderConfig(providerName)?.DefaultModelId ?? string.Empty;
    }

    /// <summary>获取指定供应商的默认快速模型 ID。</summary>
    public string GetDefaultFastModelId(string providerName) {
        return GetProviderConfig(providerName)?.DefaultFastModelId ?? string.Empty;
    }

    /// <summary>获取指定供应商的所有模型条目。</summary>
    public ModelEntry[] GetModels(string providerName) {
        return Volatile.Read(ref _index).ModelsByProvider.GetValueOrDefault(providerName) ?? [];
    }

    /// <summary>解析用户输入 — 支持完整模型标记 provider/modelId、别名与精确 model id；不再接受任意子串。</summary>
    public string? ResolveAlias(string providerName, string input) {
        var idx = Volatile.Read(ref _index);
        if (ModelMarker.TryParse(input, out var marker)) {
            if (!marker.Provider.Equals(providerName, StringComparison.OrdinalIgnoreCase)) return null;
            return idx.ModelByMarker.ContainsKey(marker.Value) ? marker.ModelId : null;
        }
        var alias = idx.AliasByProviderAndInput.GetValueOrDefault(providerName)?.GetValueOrDefault(input);
        if (!string.IsNullOrEmpty(alias)) return alias;
        return idx.ModelByProviderAndId.GetValueOrDefault(providerName)?.GetValueOrDefault(input)?.Id;
    }

    /// <summary>判断指定模型是否支持快速模式。</summary>
    public bool SupportsFastMode(string providerName, string modelId) {
        var model = FindModel(providerName, modelId);
        return model?.Capabilities?.FastMode ?? true;
    }

    /// <summary>判断指定模型是否支持努力级别。</summary>
    public bool SupportsEffort(string providerName, string modelId) {
        var model = FindModel(providerName, modelId);
        return model?.Capabilities?.Effort ?? false;
    }

    /// <summary>判断指定模型是否支持最大努力级别。</summary>
    public bool SupportsMaxEffort(string providerName, string modelId) {
        var model = FindModel(providerName, modelId);
        return model?.Capabilities?.MaxEffort ?? false;
    }

    /// <summary>判断指定模型是否支持思考模式。</summary>
    public bool SupportsThinkingMode(string providerName, string modelId) {
        var model = FindModel(providerName, modelId);
        return model?.Capabilities?.ThinkingMode ?? false;
    }

    /// <summary>判断指定模型是否支持给定模态。</summary>
    public bool SupportsModality(string providerName, string modelId, ModelModalityKind modality) {
        var modalities = GetModalities(providerName, modelId);
        return modalities.HasFlag(modality);
    }

    /// <summary>获取指定模型的模态能力标志。</summary>
    public ModelModalityKind GetModalities(string providerName, string modelId) {
        var model = FindModel(providerName, modelId);
        return model?.Capabilities?.Modalities ?? ModelModalityKind.Text;
    }

    /// <summary>获取模型规范名称 — 只接受完整标记或全局唯一精确 ID，未知输入原样返回（不再做子串模糊匹配）。</summary>
    public string GetCanonicalName(string fullModelName) {
        if (string.IsNullOrWhiteSpace(fullModelName)) return fullModelName;
        var idx = Volatile.Read(ref _index);
        if (ModelMarker.TryParse(fullModelName, out var marker)) {
            var byMarker = idx.ModelByMarker.GetValueOrDefault(marker.Value);
            return byMarker?.Id ?? fullModelName;
        }
        var exact = idx.ModelById.GetValueOrDefault(fullModelName);
        return exact?.Id ?? fullModelName;
    }

    /// <summary>按供应商名称和模型 ID 查找模型配置。</summary>
    public ModelItemConfig? FindModel(string providerName, string modelId) {
        return Volatile.Read(ref _index).ModelByProviderAndId.GetValueOrDefault(providerName)?.GetValueOrDefault(modelId);
    }

    /// <summary>获取所有模型 ID 集合。</summary>
    public IReadOnlyCollection<string> GetAllModelIds() {
        return Volatile.Read(ref _index).ModelById.Keys;
    }

    /// <summary>按模型标记或裸 ID 查找所属供应商名称 — 跨供应商同名裸 ID 返回 null，必须传 provider/modelId。</summary>
    public string? FindProviderByModelId(string modelId) {
        var idx = Volatile.Read(ref _index);
        if (ModelMarker.TryParse(modelId, out var marker))
            return idx.ProviderByMarker.GetValueOrDefault(marker.Value);
        return idx.ProviderByModelId.GetValueOrDefault(modelId);
    }

    /// <summary>按模型标记或全局唯一裸 ID 精确查找模型配置（取消子串模糊匹配）。</summary>
    public ModelItemConfig? FindModelByModelId(string modelId) {
        var idx = Volatile.Read(ref _index);
        if (ModelMarker.TryParse(modelId, out var marker))
            return idx.ModelByMarker.GetValueOrDefault(marker.Value);
        return idx.ModelById.GetValueOrDefault(modelId);
    }

    /// <summary>获取全部模型唯一标记（provider/modelId，按配置插入顺序）。</summary>
    public IReadOnlyCollection<string> GetAllModelMarkers() {
        var idx = Volatile.Read(ref _index);
        return idx.ModelByMarker.Keys.ToArray();
    }
}
