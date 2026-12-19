
namespace JoinCode.Abstractions.Security.Scanning;

/// <summary>
/// 密钥扫描匹配结果
/// 对齐 TS: secretScanner.ts SecretMatch
/// </summary>
public sealed record SecretMatch {
    /// <summary>
    /// gitleaks 规则 ID（如 "github-pat", "aws-access-token"）
    /// </summary>
    public required string RuleId { get; init; }

    /// <summary>
    /// 人类可读的标签（如 "GitHub PAT", "AWS Access Token"）
    /// </summary>
    public required string Label { get; init; }
}

public static partial class SecurityPatterns {
    /// <summary>
    /// 敏感文件模式按枚举分类存储 — 数据来自 resources/guard/security_patterns.yml；
    /// VcsInternal 委托 <see cref="VcsDirectoryExclusions.GlobPatterns"/>（唯一数据源）。
    /// 消费方通过 ToValue() 或 IsDefined() 获取分类标识,通过本字典获取具体 Glob 模式列表
    /// </summary>
    private static readonly FrozenDictionary<SensitiveFilePattern, string[]> SensitiveFilePatternsByCategory =
        BuildSensitiveFilePatternsByCategory();

    private static FrozenDictionary<SensitiveFilePattern, string[]> BuildSensitiveFilePatternsByCategory() {
        var categories = new Dictionary<SensitiveFilePattern, string[]>(
            SecurityPatternsData.Default.SensitiveFilePatternsByCategory);
        // VcsDirectoryExclusions 是 VCS 内部路径的唯一数据源，避免跨模块重复定义
        categories[SensitiveFilePattern.VcsInternal] = VcsDirectoryExclusions.GlobPatterns.ToArray();
        return categories.ToFrozenDictionary();
    }

    /// <summary>
    /// 扁平化的全部敏感文件模式 — 由分类字典聚合派生
    /// 保留为 public readonly 数组以兼容既有消费方(如 GitSecretScanner/GitSecurityInterceptor)
    /// </summary>
    public static readonly string[] SensitiveFilePatterns = SensitiveFilePatternsByCategory
        .Values
        .SelectMany(p => p)
        .ToArray();

    /// <summary>
    /// VCS 内部路径段集合 — 由 SensitiveFilePattern.VcsInternal 分类派生
    /// 过滤掉 glob 模式(如 .git/**),仅保留目录名段
    /// </summary>
    private static readonly FrozenSet<string> VcsInternalPathSegments = SensitiveFilePatternsByCategory[
            SensitiveFilePattern.VcsInternal]
        .Where(p => !p.Contains("**"))
        .Select(p => p.TrimStart('/').TrimEnd('/').ToLowerInvariant())
        .Where(p => p.Length > 0)
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 获取指定分类下的所有敏感文件模式
    /// </summary>
    public static string[] GetPatternsForCategory(SensitiveFilePattern category)
        => SensitiveFilePatternsByCategory.TryGetValue(category, out var patterns) ? patterns : [];

    /// <summary>
    /// 枚举所有敏感文件模式分类及其对应模式
    /// </summary>
    public static IEnumerable<KeyValuePair<SensitiveFilePattern, string[]>> EnumerateByCategory()
        => SensitiveFilePatternsByCategory;

    /// <summary>
    /// 判断路径中的任意段是否为 VCS 内部路径(由 SensitiveFilePattern.VcsInternal 分类决定)
    /// 对齐 TS: gitSafety.ts 的 .git/.svn/.hg 路径匹配逻辑
    /// 支持 / 与 \ 两种分隔符,大小写不敏感
    /// </summary>
    public static bool MatchesVcsInternalPath(string? path) {
        if (string.IsNullOrWhiteSpace(path)) return false;
        foreach (var segment in path.Split('/', '\\')) {
            if (VcsInternalPathSegments.Contains(segment)) return true;
        }
        return false;
    }

    /// <summary>
    /// 高置信度 gitleaks 密钥扫描规则 — 数据来自 resources/guard/security_patterns.yml
    /// 对齐 TS: secretScanner.ts SECRET_RULES（30+ 条规则）
    /// 仅包含具有独特前缀、误报率近零的规则
    /// </summary>
    public static GitleaksRule[] GitleaksRules => SecurityPatternsData.Default.GitleaksRules;

    /// <summary>
    /// 密钥前缀快速预筛集合 — 数据来自 resources/guard/security_patterns.yml。
    /// 如果文本不包含任何前缀,可直接跳过全部正则检查(O(前缀数 × 文本长度) Contains 远快于 O(正则数 × 文本长度) Regex.IsMatch)。
    /// </summary>
    private static string[] SecretPrefixes => SecurityPatternsData.Default.SecretPrefixes;

    /// <summary>
    /// 快速预筛 — 检查文本是否包含任何密钥前缀。
    /// 不包含则直接跳过全部正则检查。
    /// </summary>
    private static bool ContainsAnySecretPrefix(string content) {
        foreach (var prefix in SecretPrefixes) {
            if (content.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 规则 ID 到人类可读标签的映射 — 数据来自 resources/guard/security_patterns.yml
    /// 对齐 TS: secretScanner.ts ruleIdToLabel
    /// </summary>
    private static FrozenDictionary<string, string> RuleIdLabels => SecurityPatternsData.Default.RuleIdLabels;

    /// <summary>
    /// 将 gitleaks 规则 ID（kebab-case）转换为人类可读标签
    /// 对齐 TS: ruleIdToLabel("github-pat") → "GitHub PAT"
    /// </summary>
    public static string RuleIdToLabel(string ruleId) {
        var parts = ruleId.Split('-');
        var result = new string[parts.Length];
        for (var i = 0; i < parts.Length; i++) {
            result[i] = RuleIdLabels.GetValueOrDefault(parts[i], Capitalize(parts[i]));
        }
        return string.Join(' ', result);
    }

    private static string Capitalize(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>
    /// 惰性编译的 gitleaks 规则缓存
    /// </summary>
    private static CompiledGitleaksRule[]? _compiledGitleaksRules;

    /// <summary>
    /// 获取编译后的 gitleaks 规则（首次调用时编译）
    /// </summary>
    public static CompiledGitleaksRule[] GetCompiledGitleaksRules() {
        if (_compiledGitleaksRules is null) {
            _compiledGitleaksRules = GitleaksRules
                .Select(r => new CompiledGitleaksRule(r.Id, new Regex(r.Pattern, r.Flags == "i" ? RegexOptions.IgnoreCase : RegexOptions.None, FeatureFlagCatalog.GetTimeSpan("SecurityPatterns.RegexTimeoutMs"))))
                .ToArray();
        }
        return _compiledGitleaksRules;
    }

    /// <summary>
    /// 扫描内容中的密钥（对齐 TS: scanForSecrets）
    /// 返回匹配的规则列表（按规则 ID 去重），不返回匹配的密钥值本身
    /// </summary>
    public static List<SecretMatch> ScanForSecretMatches(string content) {
        var matches = new List<SecretMatch>();
        if (string.IsNullOrWhiteSpace(content))
            return matches;

        if (!ContainsAnySecretPrefix(content))
            return matches;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, re) in GetCompiledGitleaksRules()) {
            if (seen.Contains(id))
                continue;
            if (re.IsMatch(content)) {
                seen.Add(id);
                matches.Add(new SecretMatch { RuleId = id, Label = RuleIdToLabel(id) });
            }
        }
        return matches;
    }

    /// <summary>
    /// 涂抹内容中的密钥（对齐 TS: redactSecrets）
    /// 将匹配的密钥值替换为 [REDACTED]
    /// </summary>
    public static string RedactSecrets(string content) {
        if (string.IsNullOrWhiteSpace(content))
            return content;

        if (!ContainsAnySecretPrefix(content))
            return content;

        foreach (var (_, re) in GetCompiledGitleaksRules()) {
            content = re.Replace(content, match => {
                if (match.Groups.Count > 1 && match.Groups[1].Success) {
                    var groupValue = match.Groups[1].Value;
                    return match.Value.Replace(groupValue, "[REDACTED]", StringComparison.Ordinal);
                }
                return "[REDACTED]";
            });
        }
        return content;
    }

    #region 旧版兼容（GitSecretScanner 使用）

    // P2-⑨ 源+派生缓存合并: 直接从正则源构建编译缓存,消除中间 string[] 字段
    // 正则模式来自 resources/guard/security_patterns.yml
    private static readonly Regex[] _compiledSecretRegexes = SecurityPatternsData.Default.LegacySecretRegexPatterns
        .Select(pattern => new Regex(pattern, RegexOptions.None, FeatureFlagCatalog.GetTimeSpan("SecurityPatterns.RegexTimeout1Ms")))
        .ToArray();

    /// <summary>获取已编译的密钥检测正则表达式列表。</summary>
    public static IReadOnlyList<Regex> CompiledSecretRegexes => _compiledSecretRegexes;

    #endregion

    // 以下派生集合均来自 SecurityPatternsData 分类，避免同一份敏感文件名在 yml 与代码中各写一遍
    private static readonly FrozenSet<string> SensitiveFileNames = new[]
    {
        SensitiveFilePattern.EnvFiles,
        SensitiveFilePattern.SshKeys,
        SensitiveFilePattern.Credentials,
        SensitiveFilePattern.PackageRegistries,
        SensitiveFilePattern.SecretsConfig,
    }.SelectMany(category => SensitiveFilePatternsByCategory[category])
     .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> SensitiveFileExtensions = SensitiveFilePatternsByCategory[
            SensitiveFilePattern.CryptoKeys]
        .Select(pattern => pattern.TrimStart('*'))
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static FrozenSet<string> SensitivePathSegments => SecurityPatternsData.Default.SensitivePathSegments;

    private static readonly FrozenSet<string> PrivateKeyFileNames =
        SensitiveFilePatternsByCategory[SensitiveFilePattern.SshKeys].ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> CredentialFileNames = new[]
    {
        SensitiveFilePattern.Credentials,
        SensitiveFilePattern.PackageRegistries,
    }.SelectMany(category => SensitiveFilePatternsByCategory[category])
     .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 判断文件名是否为敏感文件（含 .env 变体、密钥文件、凭据文件等）
    /// </summary>
    public static bool IsSensitiveFileName(string fileName) {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        var lowerName = Path.GetFileName(fileName).ToLowerInvariant();

        if (SensitiveFileNames.Contains(lowerName))
            return true;

        var extension = Path.GetExtension(lowerName);
        if (SensitiveFileExtensions.Contains(extension))
            return true;

        if (lowerName.StartsWith(".env", StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    /// <summary>
    /// 判断路径中是否包含敏感路径段（如 .ssh、.env、credentials 等）
    /// </summary>
    public static bool IsSensitivePathSegment(string path) {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        foreach (var segment in path.Split('/', '\\')) {
            if (SensitivePathSegments.Contains(segment))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 判断文件是否为私钥文件（扩展名或文件名匹配）
    /// </summary>
    public static bool IsPrivateKeyFile(string fileName) {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (SensitiveFileExtensions.Contains(extension))
            return true;

        var name = Path.GetFileName(fileName).ToLowerInvariant();
        return PrivateKeyFileNames.Contains(name);
    }

    /// <summary>
    /// 检测可疑的 Windows 路径模式（bool 兼容包装 — 不关心规则 id）。
    /// </summary>
    public static bool HasSuspiciousWindowsPathPattern(string path)
        => TryMatchSuspiciousWindowsPath(path, out _);

    /// <summary>
    /// 检测可疑的 Windows 路径模式并返回命中的规则 id。
    /// 规则来自 <c>security_patterns.yml</c> 的 <c>windows_path_rules</c>（声明顺序 = 优先级）：
    /// NTFS ADS、8.3 短名、长路径前缀、尾部点/空格、DOS 设备名、三点路径。
    /// </summary>
    /// <param name="path">待检查路径。</param>
    /// <param name="ruleId">命中规则 id；未命中为 null。</param>
    /// <returns>命中返回 true。</returns>
    public static bool TryMatchSuspiciousWindowsPath(string path, [NotNullWhen(true)] out string? ruleId) {
        ruleId = null;
        if (string.IsNullOrWhiteSpace(path))
            return false;

        // 保持旧行为：单字符路径直接判安全（同时避免 IndexOf(':', startIndex) 越界）
        if (path.Length < 2)
            return false;

        foreach (var rule in WindowsPathRuleRuntimes) {
            if (MatchesWindowsPathRule(rule, path)) {
                ruleId = rule.Id;
                return true;
            }
        }

        return false;
    }

    private sealed record WindowsPathRuleRuntime(
        string Id,
        WindowsPathRuleKind Kind,
        int MinPrefix,
        Regex? Pattern,
        string[]? Prefixes);

    private static readonly WindowsPathRuleRuntime[] WindowsPathRuleRuntimes = BuildWindowsPathRuleRuntimes();

    private static WindowsPathRuleRuntime[] BuildWindowsPathRuleRuntimes() {
        var timeout = FeatureFlagCatalog.GetTimeSpan("SecurityPatternsData.RegexTimeoutMs");
        var rules = SecurityPatternsData.Default.WindowsPathRules;
        var result = new WindowsPathRuleRuntime[rules.Length];
        for (var i = 0; i < rules.Length; i++) {
            var rule = rules[i];
            var regex = rule.Kind == WindowsPathRuleKind.Regex
                ? new Regex(
                    rule.Pattern ?? throw new InvalidOperationException($"windows_path_rules.{rule.Id}.pattern 缺失"),
                    RegexOptions.Compiled,
                    timeout)
                : null;
            result[i] = new WindowsPathRuleRuntime(rule.Id, rule.Kind, rule.MinPrefix, regex, rule.Prefixes);
        }
        return result;
    }

    private static bool MatchesWindowsPathRule(WindowsPathRuleRuntime rule, string path) {
        switch (rule.Kind) {
            case WindowsPathRuleKind.ColonAfterDrive:
                return path.Length >= rule.MinPrefix && path.IndexOf(':', rule.MinPrefix) != -1;
            case WindowsPathRuleKind.Regex:
                return rule.Pattern is not null && rule.Pattern.IsMatch(path);
            case WindowsPathRuleKind.Prefixes:
                if (rule.Prefixes is null)
                    return false;
                foreach (var prefix in rule.Prefixes) {
                    if (path.StartsWith(prefix, StringComparison.Ordinal))
                        return true;
                }
                return false;
            case WindowsPathRuleKind.DosDeviceName:
                return RetainedDeviceNames.FindInPathOrExtension(path);
            default:
                return false;
        }
    }

    /// <summary>
    /// 判断文件是否为凭据文件（credentials.json、auth.json 等）
    /// </summary>
    public static bool IsCredentialFile(string fileName) {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        var name = Path.GetFileName(fileName).ToLowerInvariant();
        return CredentialFileNames.Contains(name);
    }

    /// <summary>扫描内容中的密钥信息。</summary>
    public static List<SecretFinding> ScanForSecrets(string content, string filePath) {
        var findings = new List<SecretFinding>();

        if (string.IsNullOrWhiteSpace(content))
            return findings;

        var lineNumber = 0;
        foreach (var line in content.Split('\n')) {
            lineNumber++;
            var trimmedLine = line.TrimStart();

            var scanLine = trimmedLine;
            if (trimmedLine.StartsWith('+') && !trimmedLine.StartsWith("++"))
                scanLine = trimmedLine;
            else if (trimmedLine.StartsWith('-'))
                continue;
            else
                scanLine = trimmedLine;

            foreach (var regex in _compiledSecretRegexes) {
                var match = regex.Match(scanLine);
                if (match.Success) {
                    findings.Add(new SecretFinding {
                        FilePath = filePath,
                        LineNumber = lineNumber,
                        MatchedPattern = regex.ToString(),
                        MatchedContent = match.Value,
                        Type = SecretType.ApiKey
                    });
                }
            }
        }

        return findings;
    }

    /// <summary>
    /// 计算字符串的 SHA256 短哈希（前16字符）。
    /// 对齐 TS: fileOperationAnalytics.ts — filePathHash 用于遥测路径脱敏。
    /// </summary>
    public static string ComputeShortHash(string input) {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        // 取前8字节（16个十六进制字符）
        return Convert.ToHexString(hashBytes).AsSpan(0, 16).ToString();
    }
}

/// <summary>
/// gitleaks 密钥扫描规则 — 规则 ID、正则模式与标志
/// </summary>
/// <param name="Id">规则 ID(如 aws-access-token)</param>
/// <param name="Pattern">正则模式</param>
/// <param name="Flags">正则标志("i"=忽略大小写, null=默认)</param>
public sealed record GitleaksRule(string Id, string Pattern, string? Flags);

/// <summary>
/// 编译后的 gitleaks 规则 — 规则 ID 与已编译正则
/// </summary>
/// <param name="Id">规则 ID</param>
/// <param name="Re">已编译正则(带 5 秒匹配超时)</param>
public sealed record CompiledGitleaksRule(string Id, Regex Re);