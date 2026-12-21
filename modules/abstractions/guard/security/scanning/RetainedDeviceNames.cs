namespace JoinCode.Abstractions.Security.Scanning;

/// <summary>
/// Windows 保留设备名唯一数据源 — ADR 0012 阶段2/3/5、ADR 0237 平台护栏扩展
/// <para>
/// Windows 保留设备名: nul, con, prn, aux, com1-9, lpt1-9, com¹²³, lpt¹²³, conin$, conout$
/// 共 30 个；名字可带任意扩展名/冒号后缀/尾部空格（nul.txt / nul: / con.）仍指向设备。
/// git bash 不识别这些为设备,会创建同名普通文件(如 nul 文件)。
/// 所有守卫和路径检查委托给本类,禁止在消费方重复硬编码设备名列表。
/// </para>
/// </summary>
public static partial class RetainedDeviceNames {
    /// <summary>
    /// 正则交替模式 — 供 GeneratedRegex 字面量对齐参考(源生成器不支持 const 嵌入)
    /// <para>消费方在 GeneratedRegex 中使用此模式时,必须与此常量保持一致</para>
    /// </summary>
    public const string Pattern = "nul|con|prn|aux|com[1-9¹²³]|lpt[1-9¹²³]|conin\\$|conout\\$";

    /// <summary>
    /// 保留设备名集合 — 唯一数据源,大小写不敏感
    /// <para>包含 nul, con, prn, aux, com1-9, lpt1-9 与上标数字 ¹²³、CONIN$、CONOUT$ 共 30 个</para>
    /// </summary>
    public static readonly FrozenSet<string> Names = BuildNames();

    private static FrozenSet<string> BuildNames() {
        var names = new List<string>(30) { "nul", "con", "prn", "aux" };
        for (var i = 1; i <= 9; i++) {
            names.Add($"com{i}");
            names.Add($"lpt{i}");
        }
        names.AddRange(["com¹", "com²", "com³", "lpt¹", "lpt²", "lpt³", "conin$", "conout$"]);
        return names.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 检查字符串是否为保留设备名(大小写不敏感)
    /// </summary>
    /// <param name="name">待检查的名称</param>
    /// <returns>true 表示是保留设备名</returns>
    public static bool IsMatch(string? name) {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        return Names.Contains(name);
    }

    /// <summary>
    /// 把路径段解析为规范保留设备名 — 取首个 '.' 或 ':' 前部分并去尾部空格后匹配。
    /// <para>覆盖 <c>nul</c> / <c>NUL</c> / <c>nul.txt</c> / <c>nul:</c> / <c>con.</c> / <c>con </c> / <c>CONOUT$</c> 等变体。</para>
    /// </summary>
    /// <param name="segment">单个路径段。</param>
    /// <param name="deviceName">解析出的规范设备名（小写）；未命中为 null。</param>
    /// <returns>是保留设备名返回 true。</returns>
    public static bool TryResolveDeviceName(string? segment, [NotNullWhen(true)] out string? deviceName) {
        deviceName = null;
        if (string.IsNullOrWhiteSpace(segment)) return false;
        var trimmed = segment.TrimEnd(' ');
        var dot = trimmed.IndexOf('.');
        var colon = trimmed.IndexOf(':');
        var cut = dot < 0 ? colon : colon < 0 ? dot : Math.Min(dot, colon);
        var baseName = (cut >= 0 ? trimmed[..cut] : trimmed).TrimEnd(' ');
        if (baseName.Length == 0) return false;
        var normalized = baseName.ToLowerInvariant();
        if (!Names.Contains(normalized)) return false;
        deviceName = normalized;
        return true;
    }

    /// <summary>
    /// 检查路径中是否包含保留设备名组件
    /// <para>按 / 和 \ 分隔后逐段检查,每段取首个 . 前的部分作为文件名</para>
    /// </summary>
    /// <param name="path">待检查的路径</param>
    /// <returns>true 表示路径含保留设备名组件</returns>
    public static bool FindInPath(string? path) {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        foreach (var segment in path.Split('/', '\\')) {
            if (TryResolveDeviceName(segment, out _))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 检查路径中是否包含保留设备名(含扩展名位置)
    /// <para>按 / \ . : 分隔后逐段检查,覆盖 path/nul, foo.CON, nul.txt 等场景</para>
    /// </summary>
    /// <param name="path">待检查的路径</param>
    /// <returns>true 表示路径含保留设备名</returns>
    public static bool FindInPathOrExtension(string? path) {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        foreach (var part in path.Split('/', '\\', '.', ':')) {
            if (IsMatch(part))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 从重定向操作符后提取目标并检查是否为保留设备名
    /// <para>支持 &gt;nul, 2&gt;&gt;nul, &amp;&gt;nul, &lt;nul, &gt;&gt;nul, &gt;"nul" 等变体</para>
    /// </summary>
    /// <param name="command">完整命令字符串</param>
    /// <returns>匹配到的规范设备名(如 "nul"),未匹配返回 null</returns>
    public static string? FindAfterRedirect(string? command) {
        if (string.IsNullOrWhiteSpace(command))
            return null;
        foreach (Match match in RedirectDeviceRegex().Matches(command)) {
            var target = match.Groups["sq"].Success ? match.Groups["sq"].Value
                : match.Groups["dq"].Success ? match.Groups["dq"].Value
                : match.Groups["raw"].Value;
            if (target.Length == 0 || target[0] == '&') continue;
            foreach (var segment in target.Split('/', '\\')) {
                if (TryResolveDeviceName(segment, out var device)) return device;
            }
        }
        return null;
    }

    /// <summary>
    /// 重定向到保留设备名的正则 — 匹配 [fd]op + 目标（支持引号包裹）
    /// </summary>
    [GeneratedRegex(@"(?:\d*>>?\|?|&>>?|<(?!<))\s*(?:'(?<sq>[^']+)'|""(?<dq>[^""]+)""|(?<raw>[^\s;&|()]+))", RegexOptions.IgnoreCase)]
    private static partial Regex RedirectDeviceRegex();
}
