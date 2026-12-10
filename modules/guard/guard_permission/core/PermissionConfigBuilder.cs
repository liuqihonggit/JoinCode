namespace Core.Configuration;

/// <summary>
/// 权限配置构建器 - 支持链式配置
/// </summary>
public sealed class PermissionConfigBuilder {
    private readonly Dictionary<string, ToolPermissionRule> _autoApprovedTools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ToolPermissionRule> _autoRejectedTools = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OperationPattern> _dangerousOperationPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OperationPattern> _writeOperationPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OperationPattern> _readOperationPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, OperationPattern> _shellOperationPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SensitivePathPattern> _sensitivePathPatterns = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DangerousCommandPattern> _dangerousCommandPatterns = new(StringComparer.OrdinalIgnoreCase);

    private PermissionConfigBuilder() {
    }

    /// <summary>
    /// 创建新的构建器
    /// </summary>
    public static PermissionConfigBuilder Create() => new();

    /// <summary>
    /// 从默认配置开始
    /// </summary>
    public static PermissionConfigBuilder CreateFromDefault() {
        var builder = new PermissionConfigBuilder();
        var defaultConfig = PermissionConfig.CreateDefault();

        foreach (var rule in defaultConfig.AutoApprovedTools.AllRules())
            builder._autoApprovedTools[rule.ToolName] = rule;
        foreach (var p in defaultConfig.DangerousOperationPatterns)
            builder._dangerousOperationPatterns[p.Pattern] = p;
        foreach (var p in defaultConfig.WriteOperationPatterns)
            builder._writeOperationPatterns[p.Pattern] = p;
        foreach (var p in defaultConfig.ReadOperationPatterns)
            builder._readOperationPatterns[p.Pattern] = p;
        foreach (var p in defaultConfig.ShellOperationPatterns)
            builder._shellOperationPatterns[p.Pattern] = p;
        foreach (var p in defaultConfig.SensitivePathPatterns)
            builder._sensitivePathPatterns[p.Path] = p;
        foreach (var p in defaultConfig.DangerousCommandPatterns)
            builder._dangerousCommandPatterns[p.Pattern] = p;

        return builder;
    }

    /// <summary>
    /// 添加自动批准的工具
    /// </summary>
    public PermissionConfigBuilder AddAutoApprovedTool(string toolName, string description = "") {
        _autoApprovedTools[toolName] = new ToolPermissionRule { ToolName = toolName, Description = description };
        return this;
    }

    /// <summary>
    /// 添加自动拒绝的工具
    /// </summary>
    public PermissionConfigBuilder AddAutoRejectedTool(string toolName, string description = "") {
        _autoRejectedTools[toolName] = new ToolPermissionRule { ToolName = toolName, Description = description };
        return this;
    }

    /// <summary>
    /// 添加危险操作模式
    /// </summary>
    public PermissionConfigBuilder AddDangerousOperation(string pattern, PatternType patternType, string description = "") {
        _dangerousOperationPatterns[pattern] = new OperationPattern { Pattern = pattern, PatternType = patternType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加写操作模式
    /// </summary>
    public PermissionConfigBuilder AddWriteOperation(string pattern, PatternType patternType, string description = "") {
        _writeOperationPatterns[pattern] = new OperationPattern { Pattern = pattern, PatternType = patternType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加读操作模式
    /// </summary>
    public PermissionConfigBuilder AddReadOperation(string pattern, PatternType patternType, string description = "") {
        _readOperationPatterns[pattern] = new OperationPattern { Pattern = pattern, PatternType = patternType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加 Shell 操作模式
    /// </summary>
    public PermissionConfigBuilder AddShellOperation(string pattern, PatternType patternType, string description = "") {
        _shellOperationPatterns[pattern] = new OperationPattern { Pattern = pattern, PatternType = patternType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加敏感路径模式
    /// </summary>
    public PermissionConfigBuilder AddSensitivePath(string path, PathType pathType, string description = "") {
        _sensitivePathPatterns[path] = new SensitivePathPattern { Path = path, PathType = pathType, Description = description };
        return this;
    }

    /// <summary>
    /// 添加危险命令模式
    /// </summary>
    public PermissionConfigBuilder AddDangerousCommand(string pattern, string description = "") {
        _dangerousCommandPatterns[pattern] = new DangerousCommandPattern { Pattern = pattern, Description = description };
        return this;
    }

    /// <summary>
    /// 使用严格模式（增加更多危险模式）
    /// </summary>
    public PermissionConfigBuilder UseStrictMode() {
        _dangerousOperationPatterns["exec"] = new OperationPattern { Pattern = "exec", PatternType = PatternType.Contains, Description = "执行操作" };
        _dangerousOperationPatterns["eval"] = new OperationPattern { Pattern = "eval", PatternType = PatternType.Contains, Description = "求值操作" };
        _sensitivePathPatterns["password"] = new SensitivePathPattern { Path = "password", PathType = PathType.Contains, Description = "密码文件" };
        _sensitivePathPatterns["secret"] = new SensitivePathPattern { Path = "secret", PathType = PathType.Contains, Description = "密钥文件" };
        return this;
    }

    /// <summary>
    /// 使用宽松模式（减少一些限制）
    /// </summary>
    public PermissionConfigBuilder UsePermissiveMode() {
        _dangerousOperationPatterns.Remove(OperationTypeEnumConstants.Bash);
        _dangerousOperationPatterns.Remove(OperationTypeEnumConstants.Shell);
        _shellOperationPatterns.Clear();
        return this;
    }

    /// <summary>
    /// 清除所有自动批准的工具
    /// </summary>
    public PermissionConfigBuilder ClearAutoApprovedTools() {
        _autoApprovedTools.Clear();
        return this;
    }

    /// <summary>
    /// 清除所有危险命令模式
    /// </summary>
    public PermissionConfigBuilder ClearDangerousCommands() {
        _dangerousCommandPatterns.Clear();
        return this;
    }

    /// <summary>
    /// 构建权限配置
    /// </summary>
    public PermissionConfig Build() {
        return new PermissionConfig {
            AutoApprovedTools = _autoApprovedTools.Values.ToToolRuleMap(),
            AutoRejectedTools = _autoRejectedTools.Values.ToToolRuleMap(),
            DangerousOperationPatterns = [.. _dangerousOperationPatterns.Values],
            WriteOperationPatterns = [.. _writeOperationPatterns.Values],
            ReadOperationPatterns = [.. _readOperationPatterns.Values],
            ShellOperationPatterns = [.. _shellOperationPatterns.Values],
            SensitivePathPatterns = [.. _sensitivePathPatterns.Values],
            DangerousCommandPatterns = [.. _dangerousCommandPatterns.Values]
        };
    }
}
