namespace Infrastructure.Diagnostics;

/// <summary>
/// 运行时人工通知器（DSG072）— 规则命中后直接写邮件，不经 LLM/工具调用。
/// <para>总是写 RFC 5322 <c>.eml</c> 到 outbox 便于审计与无凭据环境验证；若配置了
/// <c>email-channel.json</c> 且启用 SMTP，则同时发送。失败只写 Diag，不影响主流程。</para>
/// </summary>
public sealed class RuntimeNotifier {
    private static readonly Lazy<RuntimeNotifier> s_default = new(static () =>
        new RuntimeNotifier(
            Path.Combine(AppDataPaths.Default.JccDirectory, "environment"),
            FileSystemFactory.Create()));

    private readonly IFileSystem _fs;
    private readonly EmailChannelConfig _emailConfig;
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>状态目录。</summary>
    public string DirectoryPath { get; }

    /// <summary>outbox 目录（.eml 输出）。</summary>
    public string OutboxPath => Path.Combine(DirectoryPath, "outbox");

    /// <summary>通知冷却状态文件。</summary>
    public string StatePath => Path.Combine(DirectoryPath, "notify-state.json");

    /// <summary>可选 SMTP 配置文件。</summary>
    public string ConfigPath => Path.Combine(DirectoryPath, "email-channel.json");

    /// <summary>默认实例（~/.jcc/environment）。</summary>
    public static RuntimeNotifier Default => s_default.Value;

    /// <summary>按目录/文件系统/可选配置创建实例（测试可注入 clock 与配置）。</summary>
    public RuntimeNotifier(string directoryPath, IFileSystem fileSystem, EmailChannelConfig? emailConfig = null, Func<DateTimeOffset>? clock = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentNullException.ThrowIfNull(fileSystem);
        DirectoryPath = directoryPath;
        _fs = fileSystem;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _emailConfig = emailConfig ?? LoadConfig();
    }

    /// <summary>按规则发送人工通知；冷却期内或发送失败返回 false。</summary>
    public bool NotifyHuman(EnvironmentEvent evt, RuntimeEventRule rule) {
        if (!rule.Email) return false;
        if (!TryAcquireCooldown(evt)) return false;
        return SendEmail(evt);
    }

    private bool TryAcquireCooldown(EnvironmentEvent evt) {
        try {
            var cooldown = TimeSpan.FromMinutes(RuntimeEventSettings.NotifyCooldownMinutes);
            var now = _clock();
            var nowSec = now.ToUnixTimeSeconds();
            var state = ReadState();
            var key = DedupeKey(evt);
            var lastSentAt = state.LastSent.TryGetValue(key, out var last)
                ? DateTimeOffset.FromUnixTimeSeconds(last)
                : (DateTimeOffset?)null;
            // 冷却门控状态机（DSG074）：Ready 才可发送，冷却中停留 Cooldown 返回 false
            var gate = new EnvironmentNotifyGate(now, lastSentAt, cooldown);
            if (!gate.TrySend())
                return false;
            PruneState(state.LastSent, nowSec);
            state.LastSent[key] = nowSec;
            WriteState(state);
            return true;
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-NOTIFY] cooldown failed: {ex.GetType().Name}: {ex.Message}");
            return true;
        }
    }

    private bool SendEmail(EnvironmentEvent evt) {
        var ok = false;
        try {
            _fs.CreateDirectory(OutboxPath);
            var now = _clock();
            var emlPath = Path.Combine(OutboxPath, BuildFileName(evt, now));
            _fs.WriteAllText(emlPath, BuildEml(evt, now)).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步通知契约: NotifyHuman 同步返回结果，outbox 落盘随之
            ok = true;
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-NOTIFY] outbox write failed: {ex.GetType().Name}: {ex.Message}");
        }
        ok |= TrySendSmtp(evt);
        return ok;
    }

    private bool TrySendSmtp(EnvironmentEvent evt) {
        if (!_emailConfig.Enabled || string.IsNullOrWhiteSpace(_emailConfig.SmtpHost) || string.IsNullOrWhiteSpace(_emailConfig.To))
            return false;
        try {
            using var message = new MailMessage {
                From = new MailAddress(SanitizeHeader(_emailConfig.From)),
                Subject = BuildSubject(evt),
                Body = BuildBody(evt),
                SubjectEncoding = Encoding.UTF8,
                BodyEncoding = Encoding.UTF8,
            };
            foreach (var recipient in _emailConfig.To.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                message.To.Add(new MailAddress(SanitizeHeader(recipient)));
            using var client = new SmtpClient(_emailConfig.SmtpHost, _emailConfig.SmtpPort) {
                EnableSsl = _emailConfig.UseSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = (int)RuntimeEventSettings.SmtpTimeout.TotalMilliseconds,
            };
            if (!string.IsNullOrEmpty(_emailConfig.Username))
                client.Credentials = new NetworkCredential(_emailConfig.Username, _emailConfig.Password);
            client.SendMailAsync(message, CancellationToken.None).GetAwaiter().GetResult();  // style-allow: sync-block — 同步发送契约: NotifyHuman 同步返回成败，SmtpClient 无同步 API
            return true;
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-NOTIFY] smtp send failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private EmailChannelConfig LoadConfig() {
        try {
            if (!_fs.FileExists(ConfigPath)) return new EmailChannelConfig();
            var raw = _fs.ReadAllText(ConfigPath).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步配置读取: RuntimeNotifier 构造期同步初始化
            return RelaxedJsonSerializer.Deserialize(raw, EnvironmentInboxJsonContext.Default.EmailChannelConfig)
                ?? new EmailChannelConfig();
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-NOTIFY] config parse failed: {ex.GetType().Name}: {ex.Message}");
            return new EmailChannelConfig();
        }
    }

    private RuntimeNotifyState ReadState() {
        try {
            if (!_fs.FileExists(StatePath)) return new RuntimeNotifyState();
            var raw = _fs.ReadAllText(StatePath).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步冷却状态读取: NotifyHuman 同步路径
            return RelaxedJsonSerializer.Deserialize(raw, EnvironmentInboxJsonContext.Default.RuntimeNotifyState)
                ?? new RuntimeNotifyState();
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-NOTIFY] state read failed: {ex.Message}");
            return new RuntimeNotifyState();
        }
    }

    private void WriteState(RuntimeNotifyState state) {
        try {
            _fs.CreateDirectory(DirectoryPath);
            var json = RelaxedJsonSerializer.Serialize(state, EnvironmentInboxJsonContext.Default);
            _fs.WriteAllText(StatePath, json).AsTask().GetAwaiter().GetResult();  // style-allow: sync-block — 同步冷却状态写入: NotifyHuman 同步路径
        } catch (Exception ex) {
            Diag.WriteLine($"[RUNTIME-NOTIFY] state write failed: {ex.Message}");
        }
    }

    private static void PruneState(Dictionary<string, long> state, long nowSec) {
        foreach (var key in state.Where(pair => nowSec - pair.Value > 7 * 24 * 3600L).Select(static pair => pair.Key).ToList())
            state.Remove(key);
    }

    private static string DedupeKey(EnvironmentEvent evt) {
        var raw = $"{evt.Kind}|{evt.Key}|{evt.NewValue}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant()[..16];
    }

    private string BuildFileName(EnvironmentEvent evt, DateTimeOffset now) {
        var id = string.IsNullOrWhiteSpace(evt.Id) ? Guid.NewGuid().ToString("N")[..8] : evt.Id;
        var safeId = new string(id.Where(static c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());
        var baseName = $"{now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{safeId}";
        var candidate = Path.Combine(OutboxPath, baseName + ".eml");
        var suffix = 1;
        while (_fs.FileExists(candidate))
            candidate = Path.Combine(OutboxPath, $"{baseName}-{suffix++}.eml");
        return Path.GetFileName(candidate);
    }

    private static string BuildSubject(EnvironmentEvent evt) {
        var summary = string.IsNullOrWhiteSpace(evt.Summary) ? evt.NewValue : evt.Summary;
        if (string.IsNullOrWhiteSpace(summary)) summary = evt.Kind;
        var subject = $"[JCC] {evt.Kind}: {summary}";
        return subject.Length > 120 ? subject[..120] + "…" : subject;
    }

    private static string BuildBody(EnvironmentEvent evt) {
        var builder = new StringBuilder();
        builder.AppendLine(string.IsNullOrWhiteSpace(evt.Summary) ? evt.Kind : evt.Summary);
        builder.AppendLine();
        builder.Append("kind=").AppendLine(evt.Kind);
        builder.Append("severity=").AppendLine(string.IsNullOrWhiteSpace(evt.Severity) ? "info" : evt.Severity);
        builder.Append("at=").AppendLine(evt.Ts);
        builder.Append("key=").AppendLine(evt.Key);
        if (!string.IsNullOrEmpty(evt.OldValue)) builder.Append("old=").AppendLine(evt.OldValue);
        if (!string.IsNullOrEmpty(evt.NewValue)) builder.Append("new=").AppendLine(evt.NewValue);
        if (evt.Paths.Count > 0) builder.Append("paths=").AppendLine(string.Join(", ", evt.Paths));
        if (!string.IsNullOrEmpty(evt.Evidence)) builder.Append("evidence=").AppendLine(evt.Evidence);
        builder.AppendLine().AppendLine("本邮件由 JCC 运行时规则直接发送，未调用 AI。");
        return builder.ToString();
    }

    private string BuildEml(EnvironmentEvent evt, DateTimeOffset now) {
        var subject = EncodeHeader(BuildSubject(evt));
        var body = Convert.ToBase64String(Encoding.UTF8.GetBytes(BuildBody(evt)));
        var builder = new StringBuilder();
        builder.Append("From: ").AppendLine(SanitizeHeader(_emailConfig.From));
        builder.Append("To: ").AppendLine(SanitizeHeader(string.IsNullOrWhiteSpace(_emailConfig.To) ? "jcc-outbox@localhost" : _emailConfig.To));
        builder.Append("Subject: ").AppendLine(subject);
        builder.Append("Date: ").AppendLine(now.ToString("R", CultureInfo.InvariantCulture));
        builder.AppendLine("MIME-Version: 1.0");
        builder.AppendLine("Content-Type: text/plain; charset=utf-8");
        builder.AppendLine("Content-Transfer-Encoding: base64");
        builder.AppendLine();
        builder.AppendLine(body);
        return builder.ToString();
    }

    private static string EncodeHeader(string value) =>
        $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(value))}?=";

    private static string SanitizeHeader(string value) =>
        value.Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal).Trim();
}