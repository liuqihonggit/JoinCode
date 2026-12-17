namespace Infrastructure.Localization;

public static partial class LocalizerInitializer {
    private static void RegisterCoreEntries(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        RegisterCoreEntriesPart1(defaultEntries, zhEntries);
        RegisterCoreEntriesPart2(defaultEntries, zhEntries);
        RegisterCoreEntriesPart3(defaultEntries, zhEntries);
        RegisterCoreEntriesPart4(defaultEntries, zhEntries);
        RegisterCoreEntriesPart5(defaultEntries, zhEntries);
    }

    private static void RegisterCoreEntriesPart1(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === PolicyToolHandlers ===
        defaultEntries[StringKey.ActionCannotBeEmpty] = "Action name cannot be empty";
        defaultEntries[StringKey.PolicyCheckResult] = "Policy check result: {0}";
        defaultEntries[StringKey.Allowed] = "Allowed";
        defaultEntries[StringKey.Denied] = "Denied";
        defaultEntries[StringKey.LabelAction] = "Action: {0}";
        defaultEntries[StringKey.LabelRuleId] = "Rule ID: {0}";
        defaultEntries[StringKey.LabelPolicyAction] = "Policy action: {0}";
        defaultEntries[StringKey.LabelReason] = "Reason: {0}";
        defaultEntries[StringKey.LabelRemainingLimit] = "Remaining limit: {0}";
        defaultEntries[StringKey.LabelRetryAfter] = "Retry after: {0}";
        defaultEntries[StringKey.PolicyCheckFailedLog] = "Policy check failed: {0}";
        defaultEntries[StringKey.PolicyCheckFailed] = "Policy check failed: {0}";
        defaultEntries[StringKey.ActivePolicyRules] = "Active policy rules: {0}";
        defaultEntries[StringKey.NoActivePolicyRules] = "No active policy rules";
        defaultEntries[StringKey.LabelLimit] = "Limit: {0}";
        defaultEntries[StringKey.LabelCostLimit] = "Cost limit: {0}";
        defaultEntries[StringKey.GetPolicyListFailedLog] = "Failed to get policy list";
        defaultEntries[StringKey.GetPolicyListFailed] = "Failed to get policy list: {0}";

        zhEntries[StringKey.ActionCannotBeEmpty] = "操作名称不能为空";
        zhEntries[StringKey.PolicyCheckResult] = "策略检查结果: {0}";
        zhEntries[StringKey.Allowed] = "允许";
        zhEntries[StringKey.Denied] = "拒绝";
        zhEntries[StringKey.LabelAction] = "操作: {0}";
        zhEntries[StringKey.LabelRuleId] = "规则ID: {0}";
        zhEntries[StringKey.LabelPolicyAction] = "动作: {0}";
        zhEntries[StringKey.LabelReason] = "原因: {0}";
        zhEntries[StringKey.LabelRemainingLimit] = "剩余限制: {0}";
        zhEntries[StringKey.LabelRetryAfter] = "重试等待: {0}";
        zhEntries[StringKey.PolicyCheckFailedLog] = "策略检查失败: {0}";
        zhEntries[StringKey.PolicyCheckFailed] = "策略检查失败: {0}";
        zhEntries[StringKey.ActivePolicyRules] = "活跃策略规则: {0} 条";
        zhEntries[StringKey.NoActivePolicyRules] = "暂无活跃策略规则";
        zhEntries[StringKey.LabelLimit] = "限制: {0}";
        zhEntries[StringKey.LabelCostLimit] = "费用限制: {0}";
        zhEntries[StringKey.GetPolicyListFailedLog] = "获取策略列表失败";
        zhEntries[StringKey.GetPolicyListFailed] = "获取策略列表失败: {0}";
    }

    private static void RegisterCoreEntriesPart2(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === McpClientToolHandlers ===
        defaultEntries[StringKey.ConnectionNameCannotBeEmpty] = "connection_name cannot be empty";
        defaultEntries[StringKey.EndpointCannotBeEmpty] = "endpoint cannot be empty";
        defaultEntries[StringKey.ConnectionAlreadyExists] = "Connection '{0}' already exists";
        defaultEntries[StringKey.OAuthAuthenticationFailed] = "OAuth authentication failed";
        defaultEntries[StringKey.CannotGetOAuthAccessToken] = "Cannot get OAuth access token";
        defaultEntries[StringKey.UnsupportedTransportType] = "Unsupported transport type: {0}";
        defaultEntries[StringKey.ConnectedToMcpServer] = "Successfully connected to MCP server: {0}";
        defaultEntries[StringKey.LabelServer] = "Server: {0}";
        defaultEntries[StringKey.LabelVersion] = "Version: {0}";
        defaultEntries[StringKey.SupportsTools] = "Supports tools";
        defaultEntries[StringKey.SupportsResources] = "Supports resources";
        defaultEntries[StringKey.SupportsPrompts] = "Supports prompts";
        defaultEntries[StringKey.ConnectMcpServerFailedLog] = "Failed to connect to MCP server: {0}";
        defaultEntries[StringKey.ConnectionFailed] = "Connection failed: {0}";
        defaultEntries[StringKey.ConnectionNotFound] = "Connection '{0}' not found";
        defaultEntries[StringKey.Disconnected] = "Disconnected: {0}";
        defaultEntries[StringKey.DisconnectFailedLog] = "Failed to disconnect: {0}";
        defaultEntries[StringKey.DisconnectFailed] = "Failed to disconnect: {0}";
        defaultEntries[StringKey.ListToolsFailed] = "Failed to list tools: {0}";
        defaultEntries[StringKey.McpServerToolsList] = "MCP server tools list ({0} total):";
        defaultEntries[StringKey.LabelDescription] = "Description: {0}";
        defaultEntries[StringKey.ListToolsFailedLog] = "Failed to list tools";
        defaultEntries[StringKey.ListToolsFailedEx] = "Failed to list tools: {0}";
        defaultEntries[StringKey.ToolNameCannotBeEmpty] = "tool_name cannot be empty";
        defaultEntries[StringKey.ToolCallError] = "Tool call error:";
        defaultEntries[StringKey.ToolCallSuccess] = "Tool call succeeded:";
        defaultEntries[StringKey.CallToolFailedLog] = "Failed to call tool: {0}";
        defaultEntries[StringKey.CallToolFailed] = "Failed to call tool: {0}";
        defaultEntries[StringKey.ListResourcesFailed] = "Failed to list resources: {0}";
        defaultEntries[StringKey.McpServerResourcesList] = "MCP server resources list ({0} total):";
        defaultEntries[StringKey.LabelUri] = "URI: {0}";
        defaultEntries[StringKey.LabelMimeType] = "MIME type: {0}";
        defaultEntries[StringKey.ListResourcesFailedLog] = "Failed to list resources";
        defaultEntries[StringKey.ListResourcesFailedEx] = "Failed to list resources: {0}";
        defaultEntries[StringKey.ResourceUriCannotBeEmpty] = "resource_uri cannot be empty";
        defaultEntries[StringKey.ReadResourceFailed] = "Failed to read resource: {0}";
        defaultEntries[StringKey.ResourceContentEmpty] = "Resource content is empty";
        defaultEntries[StringKey.LabelResource] = "Resource: {0}";
        defaultEntries[StringKey.BinaryDataBase64] = "[Binary data, Base64 encoded, length: {0}]";
        defaultEntries[StringKey.ReadResourceFailedLog] = "Failed to read resource: {0}";
        defaultEntries[StringKey.ReadResourceFailedEx] = "Failed to read resource: {0}";
        defaultEntries[StringKey.ListPromptsFailed] = "Failed to list prompts: {0}";
        defaultEntries[StringKey.McpServerPromptsList] = "MCP server prompts list ({0} total):";
        defaultEntries[StringKey.LabelArguments] = "Arguments: {0}";
        defaultEntries[StringKey.ListPromptsFailedLog] = "Failed to list prompts";
        defaultEntries[StringKey.ListPromptsFailedEx] = "Failed to list prompts: {0}";
    }

    private static void RegisterCoreEntriesPart3(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.ConnectionNameCannotBeEmpty] = "connection_name 不能为空";
        zhEntries[StringKey.EndpointCannotBeEmpty] = "endpoint 不能为空";
        zhEntries[StringKey.ConnectionAlreadyExists] = "连接 '{0}' 已存在";
        zhEntries[StringKey.OAuthAuthenticationFailed] = "OAuth 认证失败";
        zhEntries[StringKey.CannotGetOAuthAccessToken] = "无法获取 OAuth 访问令牌";
        zhEntries[StringKey.UnsupportedTransportType] = "不支持的传输类型: {0}";
        zhEntries[StringKey.ConnectedToMcpServer] = "成功连接到 MCP 服务器: {0}";
        zhEntries[StringKey.LabelServer] = "服务器: {0}";
        zhEntries[StringKey.LabelVersion] = "版本: {0}";
        zhEntries[StringKey.SupportsTools] = "支持工具功能";
        zhEntries[StringKey.SupportsResources] = "支持资源功能";
        zhEntries[StringKey.SupportsPrompts] = "支持提示模板功能";
        zhEntries[StringKey.ConnectMcpServerFailedLog] = "连接 MCP 服务器失败: {0}";
        zhEntries[StringKey.ConnectionFailed] = "连接失败: {0}";
        zhEntries[StringKey.ConnectionNotFound] = "连接 '{0}' 不存在";
        zhEntries[StringKey.Disconnected] = "已断开连接: {0}";
        zhEntries[StringKey.DisconnectFailedLog] = "断开连接失败: {0}";
        zhEntries[StringKey.DisconnectFailed] = "断开连接失败: {0}";
        zhEntries[StringKey.ListToolsFailed] = "列出工具失败: {0}";
        zhEntries[StringKey.McpServerToolsList] = "MCP 服务器工具列表 (共 {0} 个):";
        zhEntries[StringKey.LabelDescription] = "描述: {0}";
        zhEntries[StringKey.ListToolsFailedLog] = "列出工具失败";
        zhEntries[StringKey.ListToolsFailedEx] = "列出工具失败: {0}";
        zhEntries[StringKey.ToolNameCannotBeEmpty] = "tool_name 不能为空";
        zhEntries[StringKey.ToolCallError] = "工具调用出错:";
        zhEntries[StringKey.ToolCallSuccess] = "工具调用成功:";
        zhEntries[StringKey.CallToolFailedLog] = "调用工具失败: {0}";
        zhEntries[StringKey.CallToolFailed] = "调用工具失败: {0}";
        zhEntries[StringKey.ListResourcesFailed] = "列出资源失败: {0}";
        zhEntries[StringKey.McpServerResourcesList] = "MCP 服务器资源列表 (共 {0} 个):";
        zhEntries[StringKey.LabelUri] = "URI: {0}";
        zhEntries[StringKey.LabelMimeType] = "MIME 类型: {0}";
        zhEntries[StringKey.ListResourcesFailedLog] = "列出资源失败";
        zhEntries[StringKey.ListResourcesFailedEx] = "列出资源失败: {0}";
        zhEntries[StringKey.ResourceUriCannotBeEmpty] = "resource_uri 不能为空";
        zhEntries[StringKey.ReadResourceFailed] = "读取资源失败: {0}";
        zhEntries[StringKey.ResourceContentEmpty] = "资源内容为空";
        zhEntries[StringKey.LabelResource] = "资源: {0}";
        zhEntries[StringKey.BinaryDataBase64] = "[二进制数据，Base64 编码，长度: {0}]";
        zhEntries[StringKey.ReadResourceFailedLog] = "读取资源失败: {0}";
        zhEntries[StringKey.ReadResourceFailedEx] = "读取资源失败: {0}";
        zhEntries[StringKey.ListPromptsFailed] = "列出提示模板失败: {0}";
        zhEntries[StringKey.McpServerPromptsList] = "MCP 服务器提示模板列表 (共 {0} 个):";
        zhEntries[StringKey.LabelArguments] = "参数: {0}";
        zhEntries[StringKey.ListPromptsFailedLog] = "列出提示模板失败";
        zhEntries[StringKey.ListPromptsFailedEx] = "列出提示模板失败: {0}";
    }

    private static void RegisterCoreEntriesPart4(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === McpAuthToolHandlers ===
        defaultEntries[StringKey.AuthNameCannotBeEmpty] = "auth_name cannot be empty";
        defaultEntries[StringKey.ApiKeyCannotBeEmpty] = "api_key cannot be empty";
        defaultEntries[StringKey.ApiKeyAuthConfigured] = "API key authentication configured: {0}";
        defaultEntries[StringKey.LabelHeader] = "Header: {0}";
        defaultEntries[StringKey.ConfigureApiKeyAuthFailedLog] = "Failed to configure API key authentication";
        defaultEntries[StringKey.ConfigurationFailed] = "Configuration failed: {0}";
        defaultEntries[StringKey.TokenCannotBeEmpty] = "token cannot be empty";
        defaultEntries[StringKey.BearerTokenAuthConfigured] = "Bearer Token authentication configured: {0}";
        defaultEntries[StringKey.LabelTokenPrefix] = "Token prefix: {0}...";
        defaultEntries[StringKey.ConfigureBearerTokenAuthFailedLog] = "Failed to configure Bearer Token authentication";
        defaultEntries[StringKey.UsernameCannotBeEmpty] = "username cannot be empty";
        defaultEntries[StringKey.BasicAuthConfigured] = "Basic authentication configured: {0}";
        defaultEntries[StringKey.LabelUsername] = "Username: {0}";
        defaultEntries[StringKey.ConfigureBasicAuthFailedLog] = "Failed to configure Basic authentication";
        defaultEntries[StringKey.ClientIdCannotBeEmpty] = "client_id cannot be empty";
        defaultEntries[StringKey.ClientSecretCannotBeEmpty] = "client_secret cannot be empty";
        defaultEntries[StringKey.TokenUrlCannotBeEmpty] = "token_url cannot be empty";
        defaultEntries[StringKey.OAuth2AuthConfigured] = "OAuth2 authentication configured: {0}";
        defaultEntries[StringKey.LabelClientId] = "Client ID: {0}";
        defaultEntries[StringKey.LabelTokenUrl] = "Token URL: {0}";
        defaultEntries[StringKey.LabelScopes] = "Scopes: {0}";
        defaultEntries[StringKey.ConfigureOAuth2AuthFailedLog] = "Failed to configure OAuth2 authentication";
        defaultEntries[StringKey.AuthConfigNotFound] = "Authentication config '{0}' not found";
        defaultEntries[StringKey.AuthTokenRefreshed] = "Authentication token refreshed: {0}";
        defaultEntries[StringKey.RefreshAuthTokenFailed] = "Failed to refresh authentication token: {0}";
        defaultEntries[StringKey.RefreshAuthTokenFailedLog] = "Failed to refresh authentication token: {0}";
        defaultEntries[StringKey.RefreshFailed] = "Refresh failed: {0}";
        defaultEntries[StringKey.AllAuthConfigsStatus] = "All authentication configurations status:";
        defaultEntries[StringKey.NoAuthConfigs] = "No authentication configurations";
        defaultEntries[StringKey.LabelType] = "Type: {0}";
        defaultEntries[StringKey.LabelStatus] = "Status: {0}";
        defaultEntries[StringKey.Authenticated] = "Authenticated";
        defaultEntries[StringKey.NotAuthenticated] = "Not authenticated";
        defaultEntries[StringKey.LabelAuthConfig] = "Authentication config: {0}";
        defaultEntries[StringKey.GetAuthStatusFailedLog] = "Failed to get authentication status";
        defaultEntries[StringKey.GetStatusFailed] = "Failed to get status: {0}";
        defaultEntries[StringKey.AuthConfigRemoved] = "Authentication config removed: {0}";
        defaultEntries[StringKey.RemoveAuthConfigFailedLog] = "Failed to remove authentication config";
        defaultEntries[StringKey.RemoveFailed] = "Remove failed: {0}";
        defaultEntries[StringKey.PersistAuthConfigFailedLog] = "Failed to persist authentication config: {0}";
        defaultEntries[StringKey.RemovePersistedAuthConfigFailedLog] = "Failed to remove persisted authentication config: {0}";
        defaultEntries[StringKey.DisposeAuthProviderErrorLog] = "Error disposing authentication provider in McpAuthToolHandlers";
        defaultEntries[StringKey.DisposeTimeoutOrFailedLog] = "McpAuthToolHandlers.Dispose timed out or failed";
    }

    private static void RegisterCoreEntriesPart5(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.AuthNameCannotBeEmpty] = "auth_name 不能为空";
        zhEntries[StringKey.ApiKeyCannotBeEmpty] = "api_key 不能为空";
        zhEntries[StringKey.ApiKeyAuthConfigured] = "API 密钥认证已配置: {0}";
        zhEntries[StringKey.LabelHeader] = "请求头: {0}";
        zhEntries[StringKey.ConfigureApiKeyAuthFailedLog] = "配置 API 密钥认证失败";
        zhEntries[StringKey.ConfigurationFailed] = "配置失败: {0}";
        zhEntries[StringKey.TokenCannotBeEmpty] = "token 不能为空";
        zhEntries[StringKey.BearerTokenAuthConfigured] = "Bearer Token 认证已配置: {0}";
        zhEntries[StringKey.LabelTokenPrefix] = "Token 前缀: {0}...";
        zhEntries[StringKey.ConfigureBearerTokenAuthFailedLog] = "配置 Bearer Token 认证失败";
        zhEntries[StringKey.UsernameCannotBeEmpty] = "username 不能为空";
        zhEntries[StringKey.BasicAuthConfigured] = "Basic 认证已配置: {0}";
        zhEntries[StringKey.LabelUsername] = "用户名: {0}";
        zhEntries[StringKey.ConfigureBasicAuthFailedLog] = "配置 Basic 认证失败";
        zhEntries[StringKey.ClientIdCannotBeEmpty] = "client_id 不能为空";
        zhEntries[StringKey.ClientSecretCannotBeEmpty] = "client_secret 不能为空";
        zhEntries[StringKey.TokenUrlCannotBeEmpty] = "token_url 不能为空";
        zhEntries[StringKey.OAuth2AuthConfigured] = "OAuth2 认证已配置: {0}";
        zhEntries[StringKey.LabelClientId] = "客户端 ID: {0}";
        zhEntries[StringKey.LabelTokenUrl] = "Token URL: {0}";
        zhEntries[StringKey.LabelScopes] = "授权范围: {0}";
        zhEntries[StringKey.ConfigureOAuth2AuthFailedLog] = "配置 OAuth2 认证失败";
        zhEntries[StringKey.AuthConfigNotFound] = "认证配置 '{0}' 不存在";
        zhEntries[StringKey.AuthTokenRefreshed] = "认证令牌已刷新: {0}";
        zhEntries[StringKey.RefreshAuthTokenFailed] = "刷新认证令牌失败: {0}";
        zhEntries[StringKey.RefreshAuthTokenFailedLog] = "刷新认证令牌失败: {0}";
        zhEntries[StringKey.RefreshFailed] = "刷新失败: {0}";
        zhEntries[StringKey.AllAuthConfigsStatus] = "所有认证配置状态:";
        zhEntries[StringKey.NoAuthConfigs] = "暂无认证配置";
        zhEntries[StringKey.LabelType] = "类型: {0}";
        zhEntries[StringKey.LabelStatus] = "状态: {0}";
        zhEntries[StringKey.Authenticated] = "已认证";
        zhEntries[StringKey.NotAuthenticated] = "未认证";
        zhEntries[StringKey.LabelAuthConfig] = "认证配置: {0}";
        zhEntries[StringKey.GetAuthStatusFailedLog] = "获取认证状态失败";
        zhEntries[StringKey.GetStatusFailed] = "获取状态失败: {0}";
        zhEntries[StringKey.AuthConfigRemoved] = "认证配置已删除: {0}";
        zhEntries[StringKey.RemoveAuthConfigFailedLog] = "删除认证配置失败";
        zhEntries[StringKey.RemoveFailed] = "删除失败: {0}";
        zhEntries[StringKey.PersistAuthConfigFailedLog] = "持久化认证配置失败: {0}";
        zhEntries[StringKey.RemovePersistedAuthConfigFailedLog] = "删除持久化认证配置失败: {0}";
        zhEntries[StringKey.DisposeAuthProviderErrorLog] = "McpAuthToolHandlers 释放认证提供者时出错";
        zhEntries[StringKey.DisposeTimeoutOrFailedLog] = "McpAuthToolHandlers.Dispose 超时或失败";
    }
}
