namespace Core.Hub.Server;

/// <summary>解析出的 API Key 与来源 — Key 被拒时要按来源给下一步：环境变量只能改环境变量，auth 才能走 /login。</summary>
/// <param name="Key">API Key 值（<see cref="SecretString.IsEmpty"/> 表示未配置；明文仅在 HTTP 头等使用边界通过 <see cref="SecretString.Reveal"/> 取出）。</param>
/// <param name="EnvironmentVariableName">Key 来自哪个环境变量；null = 来自 auth.yml 或未配置。</param>
internal readonly record struct ResolvedApiKey(SecretString Key, string? EnvironmentVariableName) {
    /// <summary>是否未配置 Key。</summary>
    public bool IsEmpty => Key.IsEmpty;

    /// <summary>是否来自环境变量（优先级高于 auth.yml — /login 写入会被覆盖）。</summary>
    public bool FromEnvironment => !string.IsNullOrEmpty(EnvironmentVariableName);
}
