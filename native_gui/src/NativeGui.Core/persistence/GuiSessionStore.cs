namespace JoinCode.Gui.Persistence;

/// <summary>
/// GUI 会话持久化存储 — 读写同一 sessions 目录。
/// 若注入 ITranscriptService,走统一入口(.json + 每会话子目录,与 CLI --continue 共享);
/// 否则回退到每会话子目录 gui.json(测试隔离兼容)。
/// 通过 IFileSystem 抽象注入,生产用 PhysicalFileSystem,测试用 InMemoryFileSystem。
/// </summary>
public sealed class GuiSessionStore {
    private readonly IFileSystem _fs;
    private readonly string _sessionsDir;
    private ITranscriptService? _transcriptService;

    /// <summary>初始化 GuiSessionStore 实例</summary>
    public GuiSessionStore(IFileSystem fs, string? sessionsDir = null, ITranscriptService? transcriptService = null) {
        _fs = fs;
        _sessionsDir = sessionsDir ?? AppDataConstants.Paths.SessionsDirectory;
        _transcriptService = transcriptService;
    }

    /// <summary>当前会话目录路径</summary>
    public string SessionsDirectory => _sessionsDir;

    /// <summary>
    /// 后续注入 ITranscriptService — 引擎后台组装完成后由 AttachRealSession 调用,
    /// 切换到统一入口(.json + 子目录)。注入后需重新 ListSessions 刷新侧边栏。
    /// </summary>
    public void SetTranscriptService(ITranscriptService transcriptService) {
        _transcriptService = transcriptService;
    }

    /// <summary>
    /// 列出全部会话摘要（按最后修改时间降序）— 直接枚举会话目录，用 TranscriptService 获取标题。
    /// 不读 gui.json，直接读底层 CLI 会话存储。
    /// </summary>
    public async Task<IReadOnlyList<GuiSessionSummary>> ListSessionsAsync() {
        if (!_fs.DirectoryExists(_sessionsDir))
            return [];

        var result = new List<GuiSessionSummary>();
        foreach (var dir in _fs.EnumerateDirectories(_sessionsDir, "*", SearchOption.TopDirectoryOnly)) {
            var sessionId = System.IO.Path.GetFileName(dir);
            if (string.IsNullOrEmpty(sessionId))
                continue;
            var title = sessionId;
            if (_transcriptService is not null) {
                try {
                    var custom = await _transcriptService.GetCustomTitleAsync(SessionId.From(sessionId));
                    if (!string.IsNullOrWhiteSpace(custom))
                        title = custom;
                } catch (Exception ex) {
                    System.Diagnostics.Debug.WriteLine($"[GuiSessionStore] GetCustomTitle 失败 sid={sessionId}: {ex.Message}");
                }
            }
            var messageCount = 0;
            var sessionPath = GetSessionPath(sessionId);
            if (_fs.FileExists(sessionPath)) {
                try {
                    var json = await _fs.ReadAllText(sessionPath);
                    var data = RelaxedJsonSerializer.Deserialize(json, GuiJsonContext.Default.GuiSessionData);
                    messageCount = data?.Messages?.Count ?? 0;
                } catch (Exception ex) {
                    System.Diagnostics.Debug.WriteLine($"[GuiSessionStore] 读取会话消息数失败 sid={sessionId}: {ex.Message}");
                }
            }
            result.Add(new GuiSessionSummary {
                Id = sessionId,
                Title = title,
                CreatedAt = _fs.GetCreationTime(dir),
                LastModified = _fs.GetLastWriteTime(dir),
                MessageCount = messageCount
            });
        }
        ViewModelDiagnosticsLogger.WriteDebug($"ListSessions: 枚举到 {result.Count} 个会话目录: [{string.Join(", ", result.Select(s => s.Id))}]");
        return result.OrderByDescending(s => s.LastModified).ToList();
    }

    /// <summary>通过 ITranscriptService 列出会话(统一入口,.json + 子目录)</summary>
    private async Task<GuiSessionSummary[]> ListSessionsViaTranscriptServiceAsync() {
        if (_transcriptService is not { } ts)
            return [];
        var summaries = await ts.ListTranscriptsAsync(200);
        var result = new List<GuiSessionSummary>(summaries.Count);
        foreach (var s in summaries) {
            var title = s.SessionId.Value;
            try {
                var custom = await ts.GetCustomTitleAsync(s.SessionId);
                if (!string.IsNullOrWhiteSpace(custom))
                    title = custom;
            } catch (Exception ex) {
                System.Diagnostics.Debug.WriteLine($"[GuiSessionStore] ListSessions 读取 CustomTitle 失败 sid={s.SessionId}: {ex.Message}");
            }
            result.Add(new GuiSessionSummary {
                Id = s.SessionId.Value,
                Title = title,
                CreatedAt = s.CreatedAt,
                LastModified = s.LastModifiedAt,
                MessageCount = s.MessageCount
            });
        }
        return result.OrderByDescending(s => s.LastModified).ToArray();
    }

    /// <summary>读取指定会话的完整数据；不存在或损坏返回 null</summary>
    public async Task<GuiSessionData?> LoadAsync(string sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        if (_transcriptService is not null)
            return await LoadViaTranscriptServiceAsync(sessionId);

        var path = GetSessionPath(sessionId);
        if (!_fs.FileExists(path))
            return null;

        try {
            var json = await _fs.ReadAllText(path);
            return RelaxedJsonSerializer.Deserialize(json, GuiJsonContext.Default.GuiSessionData);
        } catch (Exception) {
            return null;
        }
    }

    /// <summary>通过 ITranscriptService 加载会话(统一入口,TranscriptEntry → GuiSessionMessage)</summary>
    private async Task<GuiSessionData?> LoadViaTranscriptServiceAsync(string sessionId) {
        if (_transcriptService is not { } ts)
            return null;
        try {
            var entries = await ts.LoadTranscriptAsync(SessionId.From(sessionId));
            if (entries.Count == 0)
                return null;

            var messages = new List<GuiSessionMessage>(entries.Count);
            foreach (var e in entries) {
                // 过滤 Type 非空的非消息条目(custom-title/agent-name 等元数据)
                if (!string.IsNullOrEmpty(e.Type))
                    continue;
                if (string.IsNullOrEmpty(e.Role))
                    continue;
                messages.Add(new GuiSessionMessage {
                    Role = e.Role,
                    Content = e.Content,
                    Timestamp = e.Timestamp
                });
            }

            var info = await ts.GetSessionInfoAsync(SessionId.From(sessionId));
            var customTitle = string.Empty;
            try {
                customTitle = await ts.GetCustomTitleAsync(SessionId.From(sessionId)) ?? string.Empty;
            } catch (Exception ex) {
                System.Diagnostics.Debug.WriteLine($"[GuiSessionStore] Load 读取 CustomTitle 失败 sid={sessionId}: {ex.Message}");
            }

            return new GuiSessionData {
                Id = sessionId,
                ProjectPath = info?.ProjectPath ?? string.Empty,
                CustomTitle = customTitle,
                CreatedAt = info?.CreatedAt ?? DateTime.UtcNow,
                Messages = messages
            };
        } catch (Exception) {
            return null;
        }
    }

    /// <summary>保存会话到磁盘（目录不存在则创建），写入成功返回 true</summary>
    public async Task<bool> SaveAsync(GuiSessionData session) {
        ArgumentNullException.ThrowIfNull(session);
        if (string.IsNullOrWhiteSpace(session.Id))
            throw new ArgumentException("会话 Id 不能为空", nameof(session));

        if (_transcriptService is not null)
            return await SaveViaTranscriptServiceAsync(session);

        var path = GetSessionPath(session.Id);
        var dir = Path.GetDirectoryName(path);
        if (dir is not null && !_fs.DirectoryExists(dir))
            _fs.CreateDirectory(dir);

        var json = RelaxedJsonSerializer.Serialize(session, GuiJsonContext.Default);
        await _fs.WriteAllText(path, json);
        return true;
    }

    /// <summary>
    /// 通过 ITranscriptService 保存会话（T8 收敛语义：只存元数据，不写消息）。
    /// 消息落盘由引擎 TranscriptPersistMiddleware 增量写入 {sessionId}/transcript.json，
    /// 此前本方法的 Delete+Append 全量覆盖与引擎增量并存会产生重复条目（双写根因）。
    /// </summary>
    private async Task<bool> SaveViaTranscriptServiceAsync(GuiSessionData session) {
        if (_transcriptService is not { } ts)
            return false;
        try {
            // 保存会话元数据
            await ts.SaveSessionInfoAsync(SessionId.From(session.Id), new SessionInfo {
                Id = session.Id,
                ProjectPath = session.ProjectPath,
                ModelId = session.ModelId,
                Vendor = session.Vendor,
                CreatedAt = session.CreatedAt == default ? DateTime.UtcNow : session.CreatedAt
            });

            // 保存自定义标题(非空时)
            if (!string.IsNullOrWhiteSpace(session.CustomTitle))
                await ts.SaveCustomTitleAsync(SessionId.From(session.Id), session.CustomTitle);

            return true;
        } catch (Exception ex) {
            System.Diagnostics.Debug.WriteLine($"[GuiSessionStore] SaveViaTranscriptService 失败: {ex.Message}");
            return false;
        }
    }

    /// <summary>删除指定会话文件；不存在返回 false</summary>
    public async Task<bool> DeleteAsync(string sessionId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        if (_transcriptService is not null)
            return await _transcriptService.DeleteTranscriptAsync(SessionId.From(sessionId));

        var path = GetSessionPath(sessionId);
        if (!_fs.FileExists(path))
            return false;

        _fs.DeleteFile(path);
        return true;
    }

    private string GetSessionPath(string sessionId) => _fs.CombinePath(_sessionsDir, sessionId, "gui.json");

    /// <summary>枚举主会话的子会话(subagents/agent-xxx/) — 用目录名作子会话Id</summary>
    public IReadOnlyList<SubSessionSummary> ListSubSessions(SessionId parentSessionId) {
        var subAgentsDir = _fs.CombinePath(_sessionsDir, parentSessionId.Value, "subagents");
        if (!_fs.DirectoryExists(subAgentsDir))
            return [];
        var result = new List<SubSessionSummary>();
        foreach (var dir in _fs.EnumerateDirectories(subAgentsDir, "*", SearchOption.TopDirectoryOnly)) {
            var agentId = System.IO.Path.GetFileName(dir);
            if (string.IsNullOrEmpty(agentId))
                continue;
            result.Add(new SubSessionSummary(agentId, agentId));
        }
        return result;
    }
}

/// <summary>
/// 子会话摘要 — 子代理会话标识与其展示标题（当前均取目录名）。
/// </summary>
/// <param name="Id">子会话标识。</param>
/// <param name="Title">展示标题。</param>
public sealed record SubSessionSummary(string Id, string Title);