namespace JoinCode.Abstractions.Configuration.AppData;

/// <summary>
/// Provider 专属环境变量名枚举
/// </summary>
public enum ProviderEnvVar {
    [EnumValue("OPENAI_API_KEY")] OpenAiApiKey,
    [EnumValue("AZURE_OPENAI_API_KEY")] AzureOpenAiApiKey,
    [EnumValue("AZURE_OPENAI_ENDPOINT")] AzureOpenAiEndpoint,
    [EnumValue("ANTHROPIC_API_KEY")] AnthropicApiKey,
    [EnumValue("AGNES_API_KEY")] AgnesApiKey,
    [EnumValue("DEEPSEEK_API_KEY")] DeepSeekApiKey,
    [EnumValue("SENSENOVA_API_KEY")] SenseNovaApiKey,
    [EnumValue("ZHIPUAI_API_KEY")] ZhipuApiKey,
    [EnumValue("JEV_API_KEY")] JevApiKey,
}
