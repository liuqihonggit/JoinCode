namespace Infrastructure.Localization;

public static partial class LocalizerInitializer {
    private static void RegisterSyncEntries(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        RegisterSyncEntriesPart1(defaultEntries, zhEntries);
        RegisterSyncEntriesPart2(defaultEntries, zhEntries);
        RegisterSyncEntriesPart3(defaultEntries, zhEntries);
        RegisterSyncEntriesPart4(defaultEntries, zhEntries);
        RegisterSyncEntriesPart5(defaultEntries, zhEntries);
        RegisterSyncEntriesPart6(defaultEntries, zhEntries);
        RegisterSyncEntriesPart7(defaultEntries, zhEntries);
        RegisterSyncEntriesPart8(defaultEntries, zhEntries);
        RegisterSyncEntriesPart9(defaultEntries, zhEntries);
        RegisterSyncEntriesPart10(defaultEntries, zhEntries);
        RegisterSyncEntriesPart11(defaultEntries, zhEntries);
        RegisterSyncEntriesPart12(defaultEntries, zhEntries);
        RegisterSyncEntriesPart13(defaultEntries, zhEntries);
        RegisterSyncEntriesPart14(defaultEntries, zhEntries);
        RegisterSyncEntriesPart15(defaultEntries, zhEntries);
        RegisterSyncEntriesPart16(defaultEntries, zhEntries);
        RegisterSyncEntriesPart17(defaultEntries, zhEntries);
        RegisterSyncEntriesPart18(defaultEntries, zhEntries);
        RegisterSyncEntriesPart19(defaultEntries, zhEntries);
        RegisterSyncEntriesPart20(defaultEntries, zhEntries);
        RegisterSyncEntriesPart21(defaultEntries, zhEntries);
        RegisterSyncEntriesPart22(defaultEntries, zhEntries);
        RegisterSyncEntriesPart23(defaultEntries, zhEntries);
        RegisterSyncEntriesPart24(defaultEntries, zhEntries);
        RegisterSyncEntriesPart25(defaultEntries, zhEntries);
        RegisterSyncEntriesPart26(defaultEntries, zhEntries);
        RegisterSyncEntriesPart27(defaultEntries, zhEntries);
        RegisterSyncEntriesPart28(defaultEntries, zhEntries);
    }

    private static void RegisterSyncEntriesPart1(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === CodeIndexToolHandlers ===
        defaultEntries[StringKey.QueryCannotBeEmpty] = "query cannot be empty";
        defaultEntries[StringKey.NoMatchingSymbols] = "No matching symbols found for '{0}'";
        defaultEntries[StringKey.FoundSymbolsCount] = "Found {0} symbols ({1}ms):";
        defaultEntries[StringKey.LabelLocation] = "Location: {0}:{1}";
        defaultEntries[StringKey.LabelParentSymbol] = "Parent symbol: {0}";
        defaultEntries[StringKey.LabelNamespace] = "Namespace: {0}";
        defaultEntries[StringKey.MoreResults] = "... {0} more results";
        defaultEntries[StringKey.SymbolSearchFailed] = "Symbol search failed: {0}";
        defaultEntries[StringKey.SymbolNameCannotBeEmpty] = "symbol_name cannot be empty";
        defaultEntries[StringKey.SymbolDefinitionNotFound] = "Definition not found for symbol '{0}'";
        defaultEntries[StringKey.LabelSymbolDefinition] = "Symbol definition: {0}";
        defaultEntries[StringKey.LabelType] = "Type: {0}";
        defaultEntries[StringKey.LabelAccessModifier] = "Accessibility: {0}";
        defaultEntries[StringKey.FindDefinitionFailed] = "Find definition failed: {0}";
        defaultEntries[StringKey.SymbolReferencesNotFound] = "No references found for symbol '{0}'";
        defaultEntries[StringKey.FoundReferencesCount] = "Found {0} references:";
        defaultEntries[StringKey.LabelLine] = "Line {0}: {1} {2}";
        defaultEntries[StringKey.FindReferencesFailed] = "Find references failed: {0}";
        defaultEntries[StringKey.CallersNotFound] = "No callers found for '{0}'";
        defaultEntries[StringKey.CallersOfSymbol] = "Callers of '{0}' ({1} total):";
        defaultEntries[StringKey.LabelCallSite] = "Call site: {0}:{1}";
        defaultEntries[StringKey.FindCallersFailed] = "Find callers failed: {0}";
        defaultEntries[StringKey.CalleesNotFound] = "No callees found invoked by '{0}'";
        defaultEntries[StringKey.CalleesOfSymbol] = "Callees invoked by '{0}' ({1} total):";
        defaultEntries[StringKey.FindCalleesFailed] = "Find callees failed: {0}";
        defaultEntries[StringKey.FromCannotBeEmpty] = "from cannot be empty";
        defaultEntries[StringKey.ToCannotBeEmpty] = "to cannot be empty";
        defaultEntries[StringKey.CallChainNotFound] = "No call chain found from '{0}' to '{1}'";
        defaultEntries[StringKey.CallChainSteps] = "Call chain: {0} → {1} ({2} steps):";
        defaultEntries[StringKey.FindCallChainFailed] = "Find call chain failed: {0}";
        defaultEntries[StringKey.ModifyNoImpact] = "Modifying '{0}' will not affect other symbols";
        defaultEntries[StringKey.ImpactScopeOfSymbol] = "Impact scope of modifying '{0}' ({1} symbols):";
        defaultEntries[StringKey.ImpactScopeAnalysisFailed] = "Impact scope analysis failed: {0}";
        defaultEntries[StringKey.InheritorsNotFound] = "No types inherit/implement '{0}'";
        defaultEntries[StringKey.InheritorsOfSymbol] = "Types inheriting/implementing '{0}' ({1} total):";
        defaultEntries[StringKey.FindInheritorsFailed] = "Find inheritors failed: {0}";
        defaultEntries[StringKey.DependenciesNotFound] = "No dependencies found for '{0}'";
        defaultEntries[StringKey.DependenciesOfSymbol] = "Dependencies of '{0}' ({1} total):";
        defaultEntries[StringKey.FindDependenciesFailed] = "Find dependencies failed: {0}";
        defaultEntries[StringKey.FilePathCannotBeEmpty] = "file_path cannot be empty";
        defaultEntries[StringKey.ModifyFileNoImpact] = "Modifying '{0}' will not affect other files";
        defaultEntries[StringKey.AffectedFilesOfModify] = "Files affected by modifying '{0}' ({1} total):";
        defaultEntries[StringKey.AffectedFilesAnalysisFailed] = "Affected files analysis failed: {0}";
        defaultEntries[StringKey.WorkspaceRootCannotBeEmpty] = "workspace_root cannot be empty";
        defaultEntries[StringKey.IndexRebuildComplete] = "Index rebuild complete:";
        defaultEntries[StringKey.UpdatedFiles] = "Updated: {0} files";
        defaultEntries[StringKey.SkippedFiles] = "Skipped: {0} files (unchanged)";
    }

    private static void RegisterSyncEntriesPart2(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        defaultEntries[StringKey.DeletedFiles] = "Deleted: {0} files";
        defaultEntries[StringKey.IndexRebuildFailed] = "Index rebuild failed: {0}";
        defaultEntries[StringKey.CodeIndexStats] = "Code index statistics:";
        defaultEntries[StringKey.StatsFileCount] = "Files: {0}";
        defaultEntries[StringKey.StatsSymbolCount] = "Symbols: {0}";
        defaultEntries[StringKey.StatsCallEdgeCount] = "Call edges: {0}";
        defaultEntries[StringKey.StatsDependencyEdgeCount] = "Dependency edges: {0}";
        defaultEntries[StringKey.StatsProjectCount] = "Projects: {0}";
        defaultEntries[StringKey.StatsLastUpdated] = "Last updated: {0}";
        defaultEntries[StringKey.GetStatsFailed] = "Failed to get statistics: {0}";
        defaultEntries[StringKey.ProgressiveDisclosureNotEnabled] = "Progressive disclosure service not enabled";
        defaultEntries[StringKey.DisclosureLevelInfo] = "Disclosure level: {0} | Estimated tokens: {1}";
        defaultEntries[StringKey.NeedMoreInfoHint] = "{0} Need more info? Use level={1} to query again";
        defaultEntries[StringKey.ProgressiveExploreFailed] = "Progressive explore failed: {0}";
        defaultEntries[StringKey.ProjectPathCannotBeEmpty] = "project_path cannot be empty";
        defaultEntries[StringKey.ProjectNoDependencies] = "Project '{0}' has no project dependencies";
        defaultEntries[StringKey.ProjectDependenciesOf] = "Projects depended on by '{0}' ({1} total):";
        defaultEntries[StringKey.FindProjectDependenciesFailed] = "Find project dependencies failed: {0}";
        defaultEntries[StringKey.NoProjectDependsOn] = "No projects depend on '{0}'";
        defaultEntries[StringKey.ProjectDependentsOf] = "Projects depending on '{0}' ({1} total):";
        defaultEntries[StringKey.FindProjectDependentsFailed] = "Find project dependents failed: {0}";
        defaultEntries[StringKey.ModifyFileNoProjectImpact] = "Modifying '{0}' will not affect other projects";
        defaultEntries[StringKey.AffectedProjectsOfModify] = "Projects affected by modifying '{0}' ({1} total):";
        defaultEntries[StringKey.AffectedProjectsAnalysisFailed] = "Affected projects analysis failed: {0}";
        defaultEntries[StringKey.ProjectNoNuGetPackages] = "Project '{0}' has no NuGet package references";
        defaultEntries[StringKey.ProjectNuGetPackages] = "NuGet packages referenced by '{0}' ({1} total):";
        defaultEntries[StringKey.FindNuGetPackagesFailed] = "Find NuGet packages failed: {0}";
        defaultEntries[StringKey.PackageNameCannotBeEmpty] = "package_name cannot be empty";
        defaultEntries[StringKey.NoProjectUsingNuGet] = "No projects reference NuGet package '{0}'";
        defaultEntries[StringKey.ProjectsUsingNuGet] = "Projects referencing NuGet package '{0}' ({1} total):";
        defaultEntries[StringKey.FindProjectsFailed] = "Find projects failed: {0}";
        defaultEntries[StringKey.NoIndexedProjects] = "No indexed projects in the workspace";
        defaultEntries[StringKey.WorkspaceProjects] = "Workspace projects ({0} total):";
        defaultEntries[StringKey.LabelPath] = "Path: {0}";
        defaultEntries[StringKey.LabelTargetFramework] = "Target framework: {0}";
        defaultEntries[StringKey.LabelOutputType] = "Output type: {0}";
        defaultEntries[StringKey.ListProjectsFailed] = "List projects failed: {0}";
    }

    private static void RegisterSyncEntriesPart3(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.QueryCannotBeEmpty] = "query 不能为空";
        zhEntries[StringKey.NoMatchingSymbols] = "未找到匹配 '{0}' 的符号";
        zhEntries[StringKey.FoundSymbolsCount] = "找到 {0} 个符号 ({1}ms):";
        zhEntries[StringKey.LabelLocation] = "位置: {0}:{1}";
        zhEntries[StringKey.LabelParentSymbol] = "父符号: {0}";
        zhEntries[StringKey.LabelNamespace] = "命名空间: {0}";
        zhEntries[StringKey.MoreResults] = "... 还有 {0} 个结果";
        zhEntries[StringKey.SymbolSearchFailed] = "符号搜索失败: {0}";
        zhEntries[StringKey.SymbolNameCannotBeEmpty] = "symbol_name 不能为空";
        zhEntries[StringKey.SymbolDefinitionNotFound] = "未找到符号 '{0}' 的定义";
        zhEntries[StringKey.LabelSymbolDefinition] = "符号定义: {0}";
        zhEntries[StringKey.LabelType] = "类型: {0}";
        zhEntries[StringKey.LabelAccessModifier] = "访问修饰符: {0}";
        zhEntries[StringKey.FindDefinitionFailed] = "查找定义失败: {0}";
        zhEntries[StringKey.SymbolReferencesNotFound] = "未找到符号 '{0}' 的引用";
        zhEntries[StringKey.FoundReferencesCount] = "找到 {0} 个引用:";
        zhEntries[StringKey.LabelLine] = "行 {0}: {1} {2}";
        zhEntries[StringKey.FindReferencesFailed] = "查找引用失败: {0}";
        zhEntries[StringKey.CallersNotFound] = "未找到调用 '{0}' 的调用者";
        zhEntries[StringKey.CallersOfSymbol] = "调用 '{0}' 的调用者 ({1} 个):";
        zhEntries[StringKey.LabelCallSite] = "调用位置: {0}:{1}";
        zhEntries[StringKey.FindCallersFailed] = "查找调用者失败: {0}";
        zhEntries[StringKey.CalleesNotFound] = "未找到 '{0}' 调用的被调用者";
        zhEntries[StringKey.CalleesOfSymbol] = "'{0}' 调用的被调用者 ({1} 个):";
        zhEntries[StringKey.FindCalleesFailed] = "查找被调用者失败: {0}";
        zhEntries[StringKey.FromCannotBeEmpty] = "from 不能为空";
        zhEntries[StringKey.ToCannotBeEmpty] = "to 不能为空";
        zhEntries[StringKey.CallChainNotFound] = "未找到从 '{0}' 到 '{1}' 的调用链";
        zhEntries[StringKey.CallChainSteps] = "调用链: {0} → {1} ({2} 步):";
        zhEntries[StringKey.FindCallChainFailed] = "查找调用链失败: {0}";
        zhEntries[StringKey.ModifyNoImpact] = "修改 '{0}' 不会影响其他符号";
        zhEntries[StringKey.ImpactScopeOfSymbol] = "修改 '{0}' 的影响范围 ({1} 个符号):";
        zhEntries[StringKey.ImpactScopeAnalysisFailed] = "影响范围分析失败: {0}";
        zhEntries[StringKey.InheritorsNotFound] = "未找到继承/实现 '{0}' 的类型";
        zhEntries[StringKey.InheritorsOfSymbol] = "继承/实现 '{0}' 的类型 ({1} 个):";
        zhEntries[StringKey.FindInheritorsFailed] = "查找继承者失败: {0}";
        zhEntries[StringKey.DependenciesNotFound] = "未找到 '{0}' 的依赖关系";
        zhEntries[StringKey.DependenciesOfSymbol] = "'{0}' 的依赖关系 ({1} 个):";
        zhEntries[StringKey.FindDependenciesFailed] = "查找依赖关系失败: {0}";
        zhEntries[StringKey.FilePathCannotBeEmpty] = "file_path 不能为空";
        zhEntries[StringKey.ModifyFileNoImpact] = "修改 '{0}' 不会影响其他文件";
        zhEntries[StringKey.AffectedFilesOfModify] = "修改 '{0}' 后受影响的文件 ({1} 个):";
        zhEntries[StringKey.AffectedFilesAnalysisFailed] = "影响文件分析失败: {0}";
        zhEntries[StringKey.WorkspaceRootCannotBeEmpty] = "workspace_root 不能为空";
        zhEntries[StringKey.IndexRebuildComplete] = "索引重建完成:";
        zhEntries[StringKey.UpdatedFiles] = "更新: {0} 个文件";
        zhEntries[StringKey.SkippedFiles] = "跳过: {0} 个文件（未修改）";
        zhEntries[StringKey.DeletedFiles] = "删除: {0} 个文件";
    }

    private static void RegisterSyncEntriesPart4(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.IndexRebuildFailed] = "索引重建失败: {0}";
        zhEntries[StringKey.CodeIndexStats] = "代码索引统计:";
        zhEntries[StringKey.StatsFileCount] = "文件数: {0}";
        zhEntries[StringKey.StatsSymbolCount] = "符号数: {0}";
        zhEntries[StringKey.StatsCallEdgeCount] = "调用边数: {0}";
        zhEntries[StringKey.StatsDependencyEdgeCount] = "依赖边数: {0}";
        zhEntries[StringKey.StatsProjectCount] = "项目数: {0}";
        zhEntries[StringKey.StatsLastUpdated] = "最后更新: {0}";
        zhEntries[StringKey.GetStatsFailed] = "获取统计信息失败: {0}";
        zhEntries[StringKey.ProgressiveDisclosureNotEnabled] = "渐进式披露服务未启用";
        zhEntries[StringKey.DisclosureLevelInfo] = "披露层级: {0} | 估算 Token: {1}";
        zhEntries[StringKey.NeedMoreInfoHint] = "{0} 需要更多信息？使用 level={1} 再次查询";
        zhEntries[StringKey.ProgressiveExploreFailed] = "渐进式探索失败: {0}";
        zhEntries[StringKey.ProjectPathCannotBeEmpty] = "project_path 不能为空";
        zhEntries[StringKey.ProjectNoDependencies] = "项目 '{0}' 没有项目依赖";
        zhEntries[StringKey.ProjectDependenciesOf] = "项目 '{0}' 依赖的项目 ({1} 个):";
        zhEntries[StringKey.FindProjectDependenciesFailed] = "查找项目依赖失败: {0}";
        zhEntries[StringKey.NoProjectDependsOn] = "没有项目依赖 '{0}'";
        zhEntries[StringKey.ProjectDependentsOf] = "依赖 '{0}' 的项目 ({1} 个):";
        zhEntries[StringKey.FindProjectDependentsFailed] = "查找项目依赖者失败: {0}";
        zhEntries[StringKey.ModifyFileNoProjectImpact] = "修改 '{0}' 不会影响其他项目";
        zhEntries[StringKey.AffectedProjectsOfModify] = "修改 '{0}' 后受影响的项目 ({1} 个):";
        zhEntries[StringKey.AffectedProjectsAnalysisFailed] = "受影响项目分析失败: {0}";
        zhEntries[StringKey.ProjectNoNuGetPackages] = "项目 '{0}' 没有 NuGet 包引用";
        zhEntries[StringKey.ProjectNuGetPackages] = "项目 '{0}' 引用的 NuGet 包 ({1} 个):";
        zhEntries[StringKey.FindNuGetPackagesFailed] = "查找 NuGet 包失败: {0}";
        zhEntries[StringKey.PackageNameCannotBeEmpty] = "package_name 不能为空";
        zhEntries[StringKey.NoProjectUsingNuGet] = "没有项目引用 NuGet 包 '{0}'";
        zhEntries[StringKey.ProjectsUsingNuGet] = "引用 NuGet 包 '{0}' 的项目 ({1} 个):";
        zhEntries[StringKey.FindProjectsFailed] = "查找项目失败: {0}";
        zhEntries[StringKey.NoIndexedProjects] = "工作区中没有已索引的项目";
        zhEntries[StringKey.WorkspaceProjects] = "工作区项目 ({0} 个):";
        zhEntries[StringKey.LabelPath] = "路径: {0}";
        zhEntries[StringKey.LabelTargetFramework] = "目标框架: {0}";
        zhEntries[StringKey.LabelOutputType] = "输出类型: {0}";
        zhEntries[StringKey.ListProjectsFailed] = "列出项目失败: {0}";
    }

    private static void RegisterSyncEntriesPart5(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === LspToolHandlers ===
        defaultEntries[StringKey.LspGotoDefinitionDesc] = "Go to symbol definition location";
        defaultEntries[StringKey.ParamFilePath] = "File path";
        defaultEntries[StringKey.ParamLine1Based] = "Line number (1-based, consistent with editor)";
        defaultEntries[StringKey.ParamCharacter1Based] = "Character position (1-based, consistent with editor)";
        defaultEntries[StringKey.FileNotExist] = "File does not exist: {0}";
        defaultEntries[StringKey.NoDefinitionFound] = "No definition location found";
        defaultEntries[StringKey.FoundDefinitionsCount] = "Found {0} definition locations:";
        defaultEntries[StringKey.LabelRowCol] = "Row: {0}, Col: {1}";
        defaultEntries[StringKey.LspError] = "LSP error: {0}";
        defaultEntries[StringKey.LspFindReferencesDesc] = "Find all references to a symbol";
        defaultEntries[StringKey.NoReferencesFound] = "No references found";
        defaultEntries[StringKey.FoundReferencesCountLsp] = "Found {0} references:";
        defaultEntries[StringKey.LabelRowColShort] = "Line {0}, Col {1}";
        defaultEntries[StringKey.LspHoverDesc] = "Get hover information";
        defaultEntries[StringKey.NoHoverInfo] = "No hover information";
        defaultEntries[StringKey.HoverInfo] = "Hover information:";
        defaultEntries[StringKey.LspCompletionDesc] = "Get code completion suggestions";
        defaultEntries[StringKey.NoCompletionSuggestions] = "No completion suggestions";
        defaultEntries[StringKey.FoundCompletionCount] = "Found {0} completion suggestions:";
        defaultEntries[StringKey.LabelDetail] = "Detail: {0}";
        defaultEntries[StringKey.LabelDocumentation] = "Documentation: {0}...";
        defaultEntries[StringKey.MoreSuggestions] = "... {0} more suggestions";
        defaultEntries[StringKey.LspDocumentSymbolsDesc] = "Get document symbol list";
        defaultEntries[StringKey.NoDocumentSymbols] = "No symbols in document";
        defaultEntries[StringKey.DocumentSymbolsList] = "Document symbols ({0} total):";
        defaultEntries[StringKey.LspWorkspaceSymbolDesc] = "Search symbols in workspace";
        defaultEntries[StringKey.ParamSearchQuery] = "Search query";
        defaultEntries[StringKey.NoMatchingSymbolsLsp] = "No matching symbols found for '{0}'";
        defaultEntries[StringKey.WorkspaceSymbolResults] = "Workspace symbol search results ({0} total):";
        defaultEntries[StringKey.LabelContainer] = "Container: {0}";
        defaultEntries[StringKey.MoreResultsLsp] = "... {0} more results";
        defaultEntries[StringKey.LspGotoImplementationDesc] = "Go to symbol implementation location";
        defaultEntries[StringKey.NoImplementationFound] = "No implementation location found";
        defaultEntries[StringKey.FoundImplementationsCount] = "Found {0} implementation locations:";
        defaultEntries[StringKey.LspPrepareCallHierarchyDesc] = "Prepare call hierarchy information";
        defaultEntries[StringKey.NoCallHierarchyInfo] = "No call hierarchy information at this location";
        defaultEntries[StringKey.FoundCallHierarchyItems] = "Found {0} call hierarchy items:";
        defaultEntries[StringKey.LspIncomingCallsDesc] = "Find incoming calls (who calls this symbol)";
        defaultEntries[StringKey.NoIncomingCalls] = "No incoming calls found (nobody calls {0})";
        defaultEntries[StringKey.IncomingCallsOf] = "Incoming calls: {0} ({1} total):";
        defaultEntries[StringKey.LabelFile] = "File: {0}";
        defaultEntries[StringKey.LspOutgoingCallsDesc] = "Find outgoing calls (symbols called by this symbol)";
        defaultEntries[StringKey.NoOutgoingCalls] = "{0} has no outgoing calls";
        defaultEntries[StringKey.OutgoingCallsOf] = "Outgoing calls: {0} ({1} total):";
    }

    private static void RegisterSyncEntriesPart6(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.LspGotoDefinitionDesc] = "跳转到符号定义位置";
        zhEntries[StringKey.ParamFilePath] = "文件路径";
        zhEntries[StringKey.ParamLine1Based] = "行号（从1开始，与编辑器一致）";
        zhEntries[StringKey.ParamCharacter1Based] = "字符位置（从1开始，与编辑器一致）";
        zhEntries[StringKey.FileNotExist] = "文件不存在: {0}";
        zhEntries[StringKey.NoDefinitionFound] = "未找到定义位置";
        zhEntries[StringKey.FoundDefinitionsCount] = "找到 {0} 个定义位置:";
        zhEntries[StringKey.LabelRowCol] = "行: {0}, 列: {1}";
        zhEntries[StringKey.LspError] = "LSP错误: {0}";
        zhEntries[StringKey.LspFindReferencesDesc] = "查找符号的所有引用";
        zhEntries[StringKey.NoReferencesFound] = "未找到引用";
        zhEntries[StringKey.FoundReferencesCountLsp] = "找到 {0} 个引用:";
        zhEntries[StringKey.LabelRowColShort] = "行 {0}, 列 {1}";
        zhEntries[StringKey.LspHoverDesc] = "获取悬停提示信息";
        zhEntries[StringKey.NoHoverInfo] = "无悬停信息";
        zhEntries[StringKey.HoverInfo] = "悬停信息:";
        zhEntries[StringKey.LspCompletionDesc] = "获取代码补全建议";
        zhEntries[StringKey.NoCompletionSuggestions] = "无补全建议";
        zhEntries[StringKey.FoundCompletionCount] = "找到 {0} 个补全建议:";
        zhEntries[StringKey.LabelDetail] = "详情: {0}";
        zhEntries[StringKey.LabelDocumentation] = "文档: {0}...";
        zhEntries[StringKey.MoreSuggestions] = "... 还有 {0} 个建议";
        zhEntries[StringKey.LspDocumentSymbolsDesc] = "获取文档中的符号列表";
        zhEntries[StringKey.NoDocumentSymbols] = "文档中无符号";
        zhEntries[StringKey.DocumentSymbolsList] = "文档符号列表 ({0} 个):";
        zhEntries[StringKey.LspWorkspaceSymbolDesc] = "在工作区中搜索符号";
        zhEntries[StringKey.ParamSearchQuery] = "搜索查询";
        zhEntries[StringKey.NoMatchingSymbolsLsp] = "未找到匹配 '{0}' 的符号";
        zhEntries[StringKey.WorkspaceSymbolResults] = "工作区符号搜索结果 ({0} 个):";
        zhEntries[StringKey.LabelContainer] = "容器: {0}";
        zhEntries[StringKey.MoreResultsLsp] = "... 还有 {0} 个结果";
        zhEntries[StringKey.LspGotoImplementationDesc] = "跳转到符号实现位置";
        zhEntries[StringKey.NoImplementationFound] = "未找到实现位置";
        zhEntries[StringKey.FoundImplementationsCount] = "找到 {0} 个实现位置:";
        zhEntries[StringKey.LspPrepareCallHierarchyDesc] = "准备调用层次信息";
        zhEntries[StringKey.NoCallHierarchyInfo] = "此位置无调用层次信息";
        zhEntries[StringKey.FoundCallHierarchyItems] = "找到 {0} 个调用层次项:";
        zhEntries[StringKey.LspIncomingCallsDesc] = "查找传入调用（谁调用了此符号）";
        zhEntries[StringKey.NoIncomingCalls] = "未找到传入调用（无人调用 {0}）";
        zhEntries[StringKey.IncomingCallsOf] = "传入调用: {0} ({1} 个):";
        zhEntries[StringKey.LabelFile] = "文件: {0}";
        zhEntries[StringKey.LspOutgoingCallsDesc] = "查找传出调用（此符号调用了哪些符号）";
        zhEntries[StringKey.NoOutgoingCalls] = "{0} 没有传出调用";
        zhEntries[StringKey.OutgoingCallsOf] = "传出调用: {0} ({1} 个):";
    }

    private static void RegisterSyncEntriesPart7(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === CodeGenerationToolHandlers ===
        defaultEntries[StringKey.GenerateCsharpCodeDesc] = "Generate C# code from description";
        defaultEntries[StringKey.ParamCodeDescription] = "Code requirement description";
        defaultEntries[StringKey.ParamCodeContext] = "Code context or related code snippets";
        defaultEntries[StringKey.ParamFrameworkVersion] = "Target framework version, e.g. net8.0, net10.0";
        defaultEntries[StringKey.DescriptionCannotBeEmpty] = "Description cannot be empty";
        defaultEntries[StringKey.CodeGenerationFailed] = "Code generation failed: {0}";
        defaultEntries[StringKey.GenerateUnitTestDesc] = "Generate unit tests for existing C# code";
        defaultEntries[StringKey.ParamCodeToTest] = "C# code to test";
        defaultEntries[StringKey.ParamTestFramework] = "Test framework, e.g. xunit, nunit, mstest";
        defaultEntries[StringKey.ParamTestCount] = "Number of tests to generate";
        defaultEntries[StringKey.CodeCannotBeEmpty] = "Code cannot be empty";
        defaultEntries[StringKey.UnitTestGenerationFailed] = "Unit test generation failed: {0}";
        defaultEntries[StringKey.GenerateApiControllerDesc] = "Generate ASP.NET Core API controller";
        defaultEntries[StringKey.ParamControllerDescription] = "Controller requirement description";
        defaultEntries[StringKey.ParamModelDefinition] = "Entity/model class definition";
        defaultEntries[StringKey.ParamIncludeCrud] = "Whether to include CRUD operations";
        defaultEntries[StringKey.ParamIncludeAuth] = "Whether to include authentication";
        defaultEntries[StringKey.ApiControllerGenerationFailed] = "API controller generation failed: {0}";

        zhEntries[StringKey.GenerateCsharpCodeDesc] = "根据描述生成 C# 代码";
        zhEntries[StringKey.ParamCodeDescription] = "代码需求描述";
        zhEntries[StringKey.ParamCodeContext] = "代码上下文或相关代码片段";
        zhEntries[StringKey.ParamFrameworkVersion] = "目标框架版本，如 net8.0, net10.0";
        zhEntries[StringKey.DescriptionCannotBeEmpty] = "描述不能为空";
        zhEntries[StringKey.CodeGenerationFailed] = "代码生成失败: {0}";
        zhEntries[StringKey.GenerateUnitTestDesc] = "为现有 C# 代码生成单元测试";
        zhEntries[StringKey.ParamCodeToTest] = "要测试的 C# 代码";
        zhEntries[StringKey.ParamTestFramework] = "测试框架，如 xunit, nunit, mstest";
        zhEntries[StringKey.ParamTestCount] = "要生成的测试数量";
        zhEntries[StringKey.CodeCannotBeEmpty] = "代码不能为空";
        zhEntries[StringKey.UnitTestGenerationFailed] = "单元测试生成失败: {0}";
        zhEntries[StringKey.GenerateApiControllerDesc] = "生成 ASP.NET Core API 控制器";
        zhEntries[StringKey.ParamControllerDescription] = "控制器需求描述";
        zhEntries[StringKey.ParamModelDefinition] = "实体/模型类定义";
        zhEntries[StringKey.ParamIncludeCrud] = "是否需要包含 CRUD 操作";
        zhEntries[StringKey.ParamIncludeAuth] = "是否需要包含身份验证";
        zhEntries[StringKey.ApiControllerGenerationFailed] = "API 控制器生成失败: {0}";
    }

    private static void RegisterSyncEntriesPart8(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === CodeAnalysisToolHandlers ===
        defaultEntries[StringKey.AnalyzeCsharpCodeDesc] = "Analyze C# code quality and provide improvement suggestions";
        defaultEntries[StringKey.ParamCodeToAnalyze] = "C# code to analyze";
        defaultEntries[StringKey.ParamAnalysisFocus] = "Analysis focus: quality, performance, security, maintainability, all";
        defaultEntries[StringKey.CodeAnalysisFailed] = "Code analysis failed: {0}";
        defaultEntries[StringKey.FindBugsDesc] = "Find potential bugs and issues in C# code";
        defaultEntries[StringKey.ParamCodeToCheck] = "C# code to check";
        defaultEntries[StringKey.ParamBugSeverity] = "Bug severity filter: low, medium, high, critical, all";
        defaultEntries[StringKey.BugFindFailed] = "Bug find failed: {0}";
        defaultEntries[StringKey.OptimizeCodeDesc] = "Analyze and optimize C# code performance and readability";
        defaultEntries[StringKey.ParamCodeToOptimize] = "C# code to optimize";
        defaultEntries[StringKey.ParamOptimizeTarget] = "Optimization target: performance, memory, readability, all";
        defaultEntries[StringKey.CodeOptimizationFailed] = "Code optimization failed: {0}";
        defaultEntries[StringKey.SecurityAuditDesc] = "Perform security audit on C# code";
        defaultEntries[StringKey.ParamCodeToAudit] = "C# code to audit";
        defaultEntries[StringKey.ParamAuditType] = "Audit type: web, api, desktop, general";
        defaultEntries[StringKey.SecurityAuditFailed] = "Security audit failed: {0}";

        zhEntries[StringKey.AnalyzeCsharpCodeDesc] = "分析 C# 代码质量并提供改进建议";
        zhEntries[StringKey.ParamCodeToAnalyze] = "要分析的 C# 代码";
        zhEntries[StringKey.ParamAnalysisFocus] = "分析重点：quality, performance, security, maintainability, all";
        zhEntries[StringKey.CodeAnalysisFailed] = "代码分析失败: {0}";
        zhEntries[StringKey.FindBugsDesc] = "查找 C# 代码中的潜在错误和问题";
        zhEntries[StringKey.ParamCodeToCheck] = "要检查的 C# 代码";
        zhEntries[StringKey.ParamBugSeverity] = "Bug 严重程度筛选：low, medium, high, critical, all";
        zhEntries[StringKey.BugFindFailed] = "Bug 查找失败: {0}";
        zhEntries[StringKey.OptimizeCodeDesc] = "分析并优化 C# 代码性能和可读性";
        zhEntries[StringKey.ParamCodeToOptimize] = "要优化的 C# 代码";
        zhEntries[StringKey.ParamOptimizeTarget] = "优化目标：performance, memory, readability, all";
        zhEntries[StringKey.CodeOptimizationFailed] = "代码优化失败: {0}";
        zhEntries[StringKey.SecurityAuditDesc] = "对 C# 代码执行安全审计";
        zhEntries[StringKey.ParamCodeToAudit] = "要审计的 C# 代码";
        zhEntries[StringKey.ParamAuditType] = "审计类型：web, api, desktop, general";
        zhEntries[StringKey.SecurityAuditFailed] = "安全审计失败: {0}";
    }

    private static void RegisterSyncEntriesPart9(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === AgentSummaryToolHandlers ===
        defaultEntries[StringKey.AgentSummaryHandlerDesc] = "Agent summary tool handler - provides agent execution statistics and analysis";
        defaultEntries[StringKey.GetSystemStatsDesc] = "Get system overall statistics";
        defaultEntries[StringKey.SystemAgentStats] = "{0} System agent statistics";
        defaultEntries[StringKey.LabelTotalAgents] = "Total agents: {0}";
        defaultEntries[StringKey.LabelActiveAgents] = "Active agents: {0}";
        defaultEntries[StringKey.LabelTotalExecutions] = "Total executions: {0}";
        defaultEntries[StringKey.LabelRunningExecutions] = "Running: {0}";
        defaultEntries[StringKey.LabelTodayExecutions] = "Today executions: {0}";
        defaultEntries[StringKey.LabelWeekExecutions] = "Week executions: {0}";
        defaultEntries[StringKey.LabelStatisticsTime] = "Statistics time: {0}";
        defaultEntries[StringKey.GetAllAgentStatsDesc] = "Get all agent statistics";
        defaultEntries[StringKey.AgentStatsList] = "{0} Agent statistics list";
        defaultEntries[StringKey.TotalAgentsCount] = "{0} agents total";
        defaultEntries[StringKey.NoAgentRecords] = "No agent execution records";
        defaultEntries[StringKey.LabelExecCount] = "Executions: {0} (success: {1}, failed: {2})";
        defaultEntries[StringKey.LabelSuccessRate] = "Success rate: {0:F1}%";
        defaultEntries[StringKey.LabelAvgExecTime] = "Avg execution time: {0}";
        defaultEntries[StringKey.LabelTotalToolCalls] = "Total tool calls: {0}";
        defaultEntries[StringKey.LabelLastExecution] = "Last execution: {0}";
        defaultEntries[StringKey.GetAgentStatsDesc] = "Get statistics for a specified agent";
        defaultEntries[StringKey.AgentNameCannotBeEmpty] = "agent_name cannot be empty";
        defaultEntries[StringKey.AgentStatsFor] = "{0} Agent '{1}' statistics";
        defaultEntries[StringKey.LabelSuccess] = "Success: {0}";
        defaultEntries[StringKey.LabelFailed] = "Failed: {0}";
        defaultEntries[StringKey.LabelTotalExecTime] = "Total execution time: {0}";
        defaultEntries[StringKey.LabelAvgExecTimeFor] = "Avg execution time: {0}";
        defaultEntries[StringKey.GetAgentHistoryDesc] = "Get agent execution history";
        defaultEntries[StringKey.AgentHistoryFor] = "{0} Agent '{1}' execution history";
        defaultEntries[StringKey.RecentRecordsCount] = "Showing last {0} records";
        defaultEntries[StringKey.NoExecutionRecords] = "No execution records";
        defaultEntries[StringKey.LabelTask] = "Task: {0}";
        defaultEntries[StringKey.LabelStatus] = "Status: {0}";
        defaultEntries[StringKey.LabelDuration] = "Duration: {0}";
        defaultEntries[StringKey.LabelSteps] = "Steps: {0} (success: {1})";
        defaultEntries[StringKey.LabelToolCalls] = "Tool calls: {0}";
        defaultEntries[StringKey.GetRunningExecutionsDesc] = "Get running executions";
        defaultEntries[StringKey.RunningExecutions] = "{0} Running executions";
        defaultEntries[StringKey.RunningCount] = "{0} total";
        defaultEntries[StringKey.NoRunningExecutions] = "No running executions";
        defaultEntries[StringKey.LabelStartTime] = "Start time: {0}";
        defaultEntries[StringKey.LabelAlreadyRunning] = "Already running: {0}";
        defaultEntries[StringKey.GetExecutionDetailDesc] = "Get execution details";
        defaultEntries[StringKey.ExecutionIdCannotBeEmpty] = "execution_id cannot be empty";
        defaultEntries[StringKey.ExecutionNotFound] = "Execution not found: {0}";
        defaultEntries[StringKey.ExecutionDetail] = "{0} Execution detail [{1}]";
        defaultEntries[StringKey.LabelAgent] = "Agent: {0}";
        defaultEntries[StringKey.LabelCreatedTime] = "Created: {0}";
    }

    private static void RegisterSyncEntriesPart10(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        defaultEntries[StringKey.LabelTaskDescription] = "Task description: {0}";
        defaultEntries[StringKey.ExecutionMetrics] = "{0} Execution metrics:";
        defaultEntries[StringKey.LabelEndTime] = "End time: {0}";
        defaultEntries[StringKey.LabelDurationTime] = "Duration: {0}";
        defaultEntries[StringKey.LabelExecSteps] = "Executed steps: {0}";
        defaultEntries[StringKey.LabelSuccessSteps] = "Successful steps: {0}";
        defaultEntries[StringKey.LabelFailedSteps] = "Failed steps: {0}";
        defaultEntries[StringKey.LabelMessagesSent] = "Messages sent: {0}";
        defaultEntries[StringKey.LabelMessagesReceived] = "Messages received: {0}";
        defaultEntries[StringKey.ResultSummary] = "{0} Result summary:";
        defaultEntries[StringKey.ErrorMessage] = "{0} Error message:";
        defaultEntries[StringKey.ClearHistoryDesc] = "Clear history records";
        defaultEntries[StringKey.ConfirmClearHistory] = "Type 'yes' to confirm clearing history records";
        defaultEntries[StringKey.HistoryClearedDays] = "{0} Cleared history older than {1} days";
        defaultEntries[StringKey.HistoryClearedAll] = "{0} Cleared all history (kept running ones)";
    }

    private static void RegisterSyncEntriesPart11(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.AgentSummaryHandlerDesc] = "代理摘要工具处理器 - 提供代理执行统计和分析功能";
        zhEntries[StringKey.GetSystemStatsDesc] = "获取系统整体统计";
        zhEntries[StringKey.SystemAgentStats] = "{0} 系统代理统计";
        zhEntries[StringKey.LabelTotalAgents] = "总代理数: {0}";
        zhEntries[StringKey.LabelActiveAgents] = "活跃代理数: {0}";
        zhEntries[StringKey.LabelTotalExecutions] = "总执行次数: {0}";
        zhEntries[StringKey.LabelRunningExecutions] = "正在运行: {0}";
        zhEntries[StringKey.LabelTodayExecutions] = "今日执行: {0}";
        zhEntries[StringKey.LabelWeekExecutions] = "本周执行: {0}";
        zhEntries[StringKey.LabelStatisticsTime] = "统计时间: {0}";
        zhEntries[StringKey.GetAllAgentStatsDesc] = "获取所有代理统计";
        zhEntries[StringKey.AgentStatsList] = "{0} 代理统计列表";
        zhEntries[StringKey.TotalAgentsCount] = "共 {0} 个代理";
        zhEntries[StringKey.NoAgentRecords] = "暂无代理执行记录";
        zhEntries[StringKey.LabelExecCount] = "执行次数: {0} (成功: {1}, 失败: {2})";
        zhEntries[StringKey.LabelSuccessRate] = "成功率: {0:F1}%";
        zhEntries[StringKey.LabelAvgExecTime] = "平均执行时间: {0}";
        zhEntries[StringKey.LabelTotalToolCalls] = "总工具调用: {0}";
        zhEntries[StringKey.LabelLastExecution] = "最后执行: {0}";
        zhEntries[StringKey.GetAgentStatsDesc] = "获取指定代理的统计";
        zhEntries[StringKey.AgentNameCannotBeEmpty] = "agent_name 不能为空";
        zhEntries[StringKey.AgentStatsFor] = "{0} 代理 '{1}' 统计";
        zhEntries[StringKey.LabelSuccess] = "成功: {0}";
        zhEntries[StringKey.LabelFailed] = "失败: {0}";
        zhEntries[StringKey.LabelTotalExecTime] = "总执行时间: {0}";
        zhEntries[StringKey.LabelAvgExecTimeFor] = "平均执行时间: {0}";
        zhEntries[StringKey.GetAgentHistoryDesc] = "获取代理执行历史";
        zhEntries[StringKey.AgentHistoryFor] = "{0} 代理 '{1}' 执行历史";
        zhEntries[StringKey.RecentRecordsCount] = "显示最近 {0} 条记录";
        zhEntries[StringKey.NoExecutionRecords] = "暂无执行记录";
        zhEntries[StringKey.LabelTask] = "任务: {0}";
        zhEntries[StringKey.SyncLabelStatus] = "状态: {0}";
        zhEntries[StringKey.LabelDuration] = "耗时: {0}";
        zhEntries[StringKey.LabelSteps] = "步骤: {0} (成功: {1})";
        zhEntries[StringKey.LabelToolCalls] = "工具调用: {0}";
        zhEntries[StringKey.GetRunningExecutionsDesc] = "获取正在运行的执行";
        zhEntries[StringKey.RunningExecutions] = "{0} 正在运行的执行";
        zhEntries[StringKey.RunningCount] = "共 {0} 个";
        zhEntries[StringKey.NoRunningExecutions] = "暂无正在运行的执行";
        zhEntries[StringKey.LabelStartTime] = "开始时间: {0}";
        zhEntries[StringKey.LabelAlreadyRunning] = "已运行: {0}";
        zhEntries[StringKey.GetExecutionDetailDesc] = "获取执行详情";
        zhEntries[StringKey.ExecutionIdCannotBeEmpty] = "execution_id 不能为空";
        zhEntries[StringKey.ExecutionNotFound] = "未找到执行: {0}";
        zhEntries[StringKey.ExecutionDetail] = "{0} 执行详情 [{1}]";
        zhEntries[StringKey.LabelAgent] = "代理: {0}";
        zhEntries[StringKey.LabelCreatedTime] = "创建时间: {0}";
        zhEntries[StringKey.LabelTaskDescription] = "任务描述: {0}";
    }

    private static void RegisterSyncEntriesPart12(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.ExecutionMetrics] = "{0} 执行指标:";
        zhEntries[StringKey.LabelEndTime] = "结束时间: {0}";
        zhEntries[StringKey.LabelDurationTime] = "持续时间: {0}";
        zhEntries[StringKey.LabelExecSteps] = "执行步骤: {0}";
        zhEntries[StringKey.LabelSuccessSteps] = "成功步骤: {0}";
        zhEntries[StringKey.LabelFailedSteps] = "失败步骤: {0}";
        zhEntries[StringKey.LabelMessagesSent] = "发送消息: {0}";
        zhEntries[StringKey.LabelMessagesReceived] = "接收消息: {0}";
        zhEntries[StringKey.ResultSummary] = "{0} 结果摘要:";
        zhEntries[StringKey.ErrorMessage] = "{0} 错误信息:";
        zhEntries[StringKey.ClearHistoryDesc] = "清除历史记录";
        zhEntries[StringKey.ConfirmClearHistory] = "请输入 'yes' 确认清除历史记录";
        zhEntries[StringKey.HistoryClearedDays] = "{0} 已清除 {1} 天前的历史记录";
        zhEntries[StringKey.HistoryClearedAll] = "{0} 已清除所有历史记录（保留正在运行的）";

        // === PermissionAwareToolExecutor ===
        defaultEntries[StringKey.ToolNotFoundLog] = "Tool not found: {0}";
        defaultEntries[StringKey.ToolParamsMissingLog] = "Tool parameters missing: {0} - {1}";
        defaultEntries[StringKey.ToolExecStartLog] = "Starting tool execution: {0}";
        defaultEntries[StringKey.ToolExecSuccessLog] = "Tool execution succeeded: {0}";
        defaultEntries[StringKey.ToolExecCancelledLog] = "Tool execution cancelled: {0}";
        defaultEntries[StringKey.ToolExecPermissionDeniedLog] = "Tool execution permission denied: {0}";
        defaultEntries[StringKey.ToolExecNeedsConfirmLog] = "Tool execution needs confirmation: {0}";
        defaultEntries[StringKey.ToolExecFailedLog] = "Tool execution failed: {0}";
        defaultEntries[StringKey.AgentToolLimitDeniedLog] = "Agent tool limit denied: Tool={0}, Mode={1}";
        defaultEntries[StringKey.ToolNotAllowedInMode] = "Tool '{0}' is not allowed in current permission mode '{1}'";
        defaultEntries[StringKey.AgentToolLimitPassedLog] = "Agent tool limit check passed: Tool={0}, Mode={1}";
        defaultEntries[StringKey.PermissionCheckSkippedLog] = "Permission check skipped: no permission manager configured";
        defaultEntries[StringKey.PermissionCheckStartLog] = "Starting permission check: Tool={0}, RequestId={1}";
        defaultEntries[StringKey.PermissionCheckPassedLog] = "Permission check passed: Tool={0}, RequestId={1}";
        defaultEntries[StringKey.RemotePolicyDeniedLog] = "Remote policy denied tool execution: Tool={0}, RuleId={1}, Reason={2}";
        defaultEntries[StringKey.RemotePolicyDeniedTool] = "Remote policy denied execution of tool '{0}': {1}";
        defaultEntries[StringKey.FeatureFlagDisabledLog] = "Feature flag disabled tool: Tool={0}, FeatureKey={1}";
        defaultEntries[StringKey.FeatureFlagDisabledTool] = "Tool '{0}' is disabled by feature flag";
        defaultEntries[StringKey.DefaultValueLabel] = " [default: {0}]";
        defaultEntries[StringKey.NoDefaultValue] = " [no default, must provide]";
        defaultEntries[StringKey.UnknownPropertyMustProvide] = "- {0} [unknown property, must provide]";
        defaultEntries[StringKey.MissingRequiredParams] = "Missing required parameters when calling tool '{0}'. Please check and provide the following parameters:\n{1}\n\nIf default values are not satisfied, please pass specific parameters.";
    }

    private static void RegisterSyncEntriesPart13(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.ToolNotFoundLog] = "工具未找到: {0}";
        zhEntries[StringKey.ToolParamsMissingLog] = "工具参数缺失: {0} - {1}";
        zhEntries[StringKey.ToolExecStartLog] = "开始执行工具: {0}";
        zhEntries[StringKey.ToolExecSuccessLog] = "工具执行成功: {0}";
        zhEntries[StringKey.ToolExecCancelledLog] = "工具执行被取消: {0}";
        zhEntries[StringKey.ToolExecPermissionDeniedLog] = "工具执行权限被拒绝: {0}";
        zhEntries[StringKey.ToolExecNeedsConfirmLog] = "工具执行需要确认: {0}";
        zhEntries[StringKey.ToolExecFailedLog] = "工具执行失败: {0}";
        zhEntries[StringKey.AgentToolLimitDeniedLog] = "Agent工具限制拒绝执行: Tool={0}, Mode={1}";
        zhEntries[StringKey.ToolNotAllowedInMode] = "工具 '{0}' 在当前权限模式 '{1}' 下不被允许";
        zhEntries[StringKey.AgentToolLimitPassedLog] = "Agent工具限制检查通过: Tool={0}, Mode={1}";
        zhEntries[StringKey.PermissionCheckSkippedLog] = "权限检查已跳过: 未配置权限管理器";
        zhEntries[StringKey.PermissionCheckStartLog] = "开始权限检查: Tool={0}, RequestId={1}";
        zhEntries[StringKey.PermissionCheckPassedLog] = "权限检查通过: Tool={0}, RequestId={1}";
        zhEntries[StringKey.RemotePolicyDeniedLog] = "远程策略拒绝工具执行: Tool={0}, RuleId={1}, Reason={2}";
        zhEntries[StringKey.RemotePolicyDeniedTool] = "远程策略拒绝执行工具 '{0}': {1}";
        zhEntries[StringKey.FeatureFlagDisabledLog] = "特性标志禁用工具: Tool={0}, FeatureKey={1}";
        zhEntries[StringKey.FeatureFlagDisabledTool] = "工具 '{0}' 被特性标志禁用";
        zhEntries[StringKey.DefaultValueLabel] = " [默认值: {0}]";
        zhEntries[StringKey.NoDefaultValue] = " [无默认值，必须提供]";
        zhEntries[StringKey.UnknownPropertyMustProvide] = "- {0} [未知属性，必须提供]";
        zhEntries[StringKey.MissingRequiredParams] = "调用工具 '{0}' 时缺少必需参数。请检查并补充以下参数：\n{1}\n\n如果不满足默认值，请传递具体参数。";
    }

    private static void RegisterSyncEntriesPart14(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === TeamToolHandlers ===
        defaultEntries[StringKey.TeamCreateDesc] = "Create a new team";
        defaultEntries[StringKey.ParamTeamName] = "Team name";
        defaultEntries[StringKey.ParamTeamDescription] = "Team description (optional)";
        defaultEntries[StringKey.ParamInitialMembers] = "Initial member list (optional)";
        defaultEntries[StringKey.TeamCreateFailed] = "Failed to create team";
        defaultEntries[StringKey.TeamCreated] = "Team created";
        defaultEntries[StringKey.TeamDeleteDesc] = "Delete a team";
        defaultEntries[StringKey.ParamTeamId] = "Team ID";
        defaultEntries[StringKey.TeamDeleteFailed] = "Failed to delete team";
        defaultEntries[StringKey.TeamDeleted] = "Team deleted: {0}";
        defaultEntries[StringKey.TeamGetDesc] = "Get team information";
        defaultEntries[StringKey.TeamNotFound] = "Team not found: {0}";
        defaultEntries[StringKey.TeamInfo] = "Team information";
        defaultEntries[StringKey.TeamListDesc] = "List all teams";
        defaultEntries[StringKey.TeamListCount] = "Team list ({0} total)";
        defaultEntries[StringKey.NoTeams] = "No teams";
        defaultEntries[StringKey.TeamAddMemberDesc] = "Add team member";
        defaultEntries[StringKey.ParamAgentId] = "Agent ID";
        defaultEntries[StringKey.AddMemberFailed] = "Failed to add member";
        defaultEntries[StringKey.MemberAdded] = "Member added to team\nTeam: {0}\nAgent: {1}";
        defaultEntries[StringKey.TeamRemoveMemberDesc] = "Remove team member";
        defaultEntries[StringKey.RemoveMemberFailed] = "Failed to remove member";
        defaultEntries[StringKey.MemberRemoved] = "Member removed from team\nTeam: {0}\nAgent: {1}";
        defaultEntries[StringKey.TeamSendMessageDesc] = "Send team message";
        defaultEntries[StringKey.ParamSenderId] = "Sender ID";
        defaultEntries[StringKey.ParamMessageContent] = "Message content";
        defaultEntries[StringKey.ParamMessageType] = "Message type (optional)";
        defaultEntries[StringKey.SendMessageFailed] = "Failed to send message";
        defaultEntries[StringKey.MessageSentToTeam] = "Message sent to team\nTeam: {0}\nSender: {1}";
        defaultEntries[StringKey.TeamDirectMessageDesc] = "Send direct message to specified agent";
        defaultEntries[StringKey.ParamTargetAgentId] = "Target agent ID";
        defaultEntries[StringKey.DirectMessageFailed] = "Failed to send direct message";
        defaultEntries[StringKey.DirectMessageSent] = "Direct message sent\nTarget: {0}\nSender: {1}";
        defaultEntries[StringKey.TeamBroadcastDesc] = "Broadcast message to team members";
        defaultEntries[StringKey.BroadcastFailed] = "Failed to broadcast message";
        defaultEntries[StringKey.BroadcastSent] = "Broadcast message sent\nTeam: {0}\nSender: {1}";
        defaultEntries[StringKey.TeamGetMessagesDesc] = "Get team message history";
        defaultEntries[StringKey.ParamMessageLimit] = "Message count limit (optional, default 50)";
        defaultEntries[StringKey.TeamMessageHistory] = "Team message history: {0}";
        defaultEntries[StringKey.MessageCount] = "{0} messages total";
        defaultEntries[StringKey.NoMessages] = "No messages";
        defaultEntries[StringKey.TeamNameCannotBeEmpty] = "team_name cannot be empty";
        defaultEntries[StringKey.TeamIdCannotBeEmpty] = "team_id cannot be empty";
        defaultEntries[StringKey.AgentIdCannotBeEmpty] = "agent_id cannot be empty";
        defaultEntries[StringKey.SenderIdCannotBeEmpty] = "sender_id cannot be empty";
        defaultEntries[StringKey.ContentCannotBeEmpty] = "content cannot be empty";
        defaultEntries[StringKey.TargetAgentIdCannotBeEmpty] = "target_agent_id cannot be empty";
    }

    private static void RegisterSyncEntriesPart15(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        defaultEntries[StringKey.LabelTeamName] = "Name: {0}";
        defaultEntries[StringKey.LabelTeamDescription] = "Description: {0}";
        defaultEntries[StringKey.LabelMemberCount] = "Member count: {0}";
        defaultEntries[StringKey.LabelMembers] = "Members: {0}";
        defaultEntries[StringKey.TeamLabelCreatedTime] = "Created: {0}";
        defaultEntries[StringKey.LabelLastActivity] = "Last activity: {0}";
        defaultEntries[StringKey.TeamSummaryFormat] = "[{0}] {1} ({2} members) - Last activity: {3}";
    }

    private static void RegisterSyncEntriesPart16(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.TeamCreateDesc] = "创建新团队";
        zhEntries[StringKey.ParamTeamName] = "团队名称";
        zhEntries[StringKey.ParamTeamDescription] = "团队描述（可选）";
        zhEntries[StringKey.ParamInitialMembers] = "初始成员列表（可选）";
        zhEntries[StringKey.TeamCreateFailed] = "创建团队失败";
        zhEntries[StringKey.TeamCreated] = "团队已创建";
        zhEntries[StringKey.TeamDeleteDesc] = "删除团队";
        zhEntries[StringKey.ParamTeamId] = "团队ID";
        zhEntries[StringKey.TeamDeleteFailed] = "删除团队失败";
        zhEntries[StringKey.TeamDeleted] = "团队已删除: {0}";
        zhEntries[StringKey.TeamGetDesc] = "获取团队信息";
        zhEntries[StringKey.TeamNotFound] = "未找到团队: {0}";
        zhEntries[StringKey.TeamInfo] = "团队信息";
        zhEntries[StringKey.TeamListDesc] = "列出所有团队";
        zhEntries[StringKey.TeamListCount] = "团队列表 (共 {0} 个)";
        zhEntries[StringKey.NoTeams] = "暂无团队";
        zhEntries[StringKey.TeamAddMemberDesc] = "添加团队成员";
        zhEntries[StringKey.ParamAgentId] = "代理ID";
        zhEntries[StringKey.AddMemberFailed] = "添加成员失败";
        zhEntries[StringKey.MemberAdded] = "成员已添加到团队\n团队: {0}\n代理: {1}";
        zhEntries[StringKey.TeamRemoveMemberDesc] = "移除团队成员";
        zhEntries[StringKey.RemoveMemberFailed] = "移除成员失败";
        zhEntries[StringKey.MemberRemoved] = "成员已从团队移除\n团队: {0}\n代理: {1}";
        zhEntries[StringKey.TeamSendMessageDesc] = "发送团队消息";
        zhEntries[StringKey.ParamSenderId] = "发送者ID";
        zhEntries[StringKey.ParamMessageContent] = "消息内容";
        zhEntries[StringKey.ParamMessageType] = "消息类型（可选）";
        zhEntries[StringKey.SendMessageFailed] = "发送消息失败";
        zhEntries[StringKey.MessageSentToTeam] = "消息已发送到团队\n团队: {0}\n发送者: {1}";
        zhEntries[StringKey.TeamDirectMessageDesc] = "发送私信给指定代理";
        zhEntries[StringKey.ParamTargetAgentId] = "目标代理ID";
        zhEntries[StringKey.DirectMessageFailed] = "发送私信失败";
        zhEntries[StringKey.DirectMessageSent] = "私信已发送\n目标: {0}\n发送者: {1}";
        zhEntries[StringKey.TeamBroadcastDesc] = "广播消息给团队成员";
        zhEntries[StringKey.BroadcastFailed] = "广播消息失败";
        zhEntries[StringKey.BroadcastSent] = "广播消息已发送\n团队: {0}\n发送者: {1}";
        zhEntries[StringKey.TeamGetMessagesDesc] = "获取团队消息历史";
        zhEntries[StringKey.ParamMessageLimit] = "消息数量限制（可选，默认50）";
        zhEntries[StringKey.TeamMessageHistory] = "团队消息历史: {0}";
        zhEntries[StringKey.MessageCount] = "共 {0} 条消息";
        zhEntries[StringKey.NoMessages] = "暂无消息";
        zhEntries[StringKey.TeamNameCannotBeEmpty] = "team_name 不能为空";
        zhEntries[StringKey.TeamIdCannotBeEmpty] = "team_id 不能为空";
        zhEntries[StringKey.AgentIdCannotBeEmpty] = "agent_id 不能为空";
        zhEntries[StringKey.SenderIdCannotBeEmpty] = "sender_id 不能为空";
        zhEntries[StringKey.ContentCannotBeEmpty] = "content 不能为空";
        zhEntries[StringKey.TargetAgentIdCannotBeEmpty] = "target_agent_id 不能为空";
        zhEntries[StringKey.LabelTeamName] = "名称: {0}";
    }

    private static void RegisterSyncEntriesPart17(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.LabelTeamDescription] = "描述: {0}";
        zhEntries[StringKey.LabelMemberCount] = "成员数: {0}";
        zhEntries[StringKey.LabelMembers] = "成员: {0}";
        zhEntries[StringKey.TeamLabelCreatedTime] = "创建时间: {0}";
        zhEntries[StringKey.LabelLastActivity] = "最后活动: {0}";
        zhEntries[StringKey.TeamSummaryFormat] = "[{0}] {1} ({2} 成员) - 最后活动: {3}";

        // === BuiltInAgentToolHandlers ===
        defaultEntries[StringKey.PlanAgentDesc] = "Use Plan Agent to create task execution plan";
        defaultEntries[StringKey.ParamGoal] = "Task goal or requirement description";
        defaultEntries[StringKey.ParamContext] = "Context information, optional";
        defaultEntries[StringKey.ParamConstraints] = "Constraints (JSON array format), optional";
        defaultEntries[StringKey.PlanAgentCalledLog] = "Calling PlanAgent, goal: {0}";
        defaultEntries[StringKey.PlanCreationFailed] = "Plan creation failed: {0}";
        defaultEntries[StringKey.PlanAgentErrorLog] = "Error calling PlanAgent";
        defaultEntries[StringKey.AgentCallFailed] = "Call failed: {0}";
        defaultEntries[StringKey.ExploreAgentDesc] = "Use Explore Agent to analyze codebase structure";
        defaultEntries[StringKey.ParamTargetPath] = "Target path or directory to explore";
        defaultEntries[StringKey.ParamFocusArea] = "Focus area, optional";
        defaultEntries[StringKey.ParamExploreDepth] = "Explore depth: overview/standard/detailed, default standard";
        defaultEntries[StringKey.ExploreAgentCalledLog] = "Calling ExploreAgent, target: {0}";
        defaultEntries[StringKey.ExploreFailed] = "Explore failed: {0}";
        defaultEntries[StringKey.ExploreAgentErrorLog] = "Error calling ExploreAgent";
        defaultEntries[StringKey.VerificationAgentDesc] = "Use Verification Agent to check code correctness";
        defaultEntries[StringKey.ParamCode] = "Code content";
        defaultEntries[StringKey.ParamLanguage] = "Programming language, optional";
        defaultEntries[StringKey.ParamVerifyAspect] = "Verification aspect: security/performance/maintainability/correctness/style, optional";
        defaultEntries[StringKey.VerificationAgentCalledLog] = "Calling VerificationAgent to verify code";
        defaultEntries[StringKey.VerificationAspectFailed] = "Verification failed: {0}";
        defaultEntries[StringKey.VerificationFailed] = "Verification failed: {0}";
        defaultEntries[StringKey.VerificationAgentErrorLog] = "Error calling VerificationAgent";
    }

    private static void RegisterSyncEntriesPart18(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.PlanAgentDesc] = "使用计划 Agent 制定任务执行计划";
        zhEntries[StringKey.ParamGoal] = "任务目标或需求描述";
        zhEntries[StringKey.ParamContext] = "上下文信息，可选";
        zhEntries[StringKey.ParamConstraints] = "约束条件（JSON数组格式），可选";
        zhEntries[StringKey.PlanAgentCalledLog] = "调用 PlanAgent，目标: {0}";
        zhEntries[StringKey.PlanCreationFailed] = "计划制定失败: {0}";
        zhEntries[StringKey.PlanAgentErrorLog] = "调用 PlanAgent 时出错";
        zhEntries[StringKey.AgentCallFailed] = "调用失败: {0}";
        zhEntries[StringKey.ExploreAgentDesc] = "使用探索 Agent 分析代码库结构";
        zhEntries[StringKey.ParamTargetPath] = "要探索的目标路径或目录";
        zhEntries[StringKey.ParamFocusArea] = "关注领域，可选";
        zhEntries[StringKey.ParamExploreDepth] = "探索深度: overview/standard/detailed，默认 standard";
        zhEntries[StringKey.ExploreAgentCalledLog] = "调用 ExploreAgent，目标: {0}";
        zhEntries[StringKey.ExploreFailed] = "探索失败: {0}";
        zhEntries[StringKey.ExploreAgentErrorLog] = "调用 ExploreAgent 时出错";
        zhEntries[StringKey.VerificationAgentDesc] = "使用验证 Agent 检查代码正确性";
        zhEntries[StringKey.ParamCode] = "要验证的代码内容";
        zhEntries[StringKey.ParamLanguage] = "编程语言，可选";
        zhEntries[StringKey.ParamVerifyAspect] = "验证方面: security/performance/maintainability/correctness/style，可选";
        zhEntries[StringKey.VerificationAgentCalledLog] = "调用 VerificationAgent 验证代码";
        zhEntries[StringKey.VerificationAspectFailed] = "验证失败: {0}";
        zhEntries[StringKey.VerificationFailed] = "验证失败: {0}";
        zhEntries[StringKey.VerificationAgentErrorLog] = "调用 VerificationAgent 时出错";

        // === AgentDefinitionProvider ===
        defaultEntries[StringKey.AgentDefinitionLoadedLog] = "Agent definition loaded: {0} ({1})";
        defaultEntries[StringKey.ReadAgentDefinitionFailedLog] = "Failed to read agent definition file: {0}";
        defaultEntries[StringKey.ScanAgentDefinitionFailedLog] = "Failed to scan agent definition directory: {0}";
        defaultEntries[StringKey.CustomAgentWhenToUse] = "Custom agent: {0}";

        zhEntries[StringKey.AgentDefinitionLoadedLog] = "已加载代理定义: {0} ({1})";
        zhEntries[StringKey.ReadAgentDefinitionFailedLog] = "读取代理定义文件失败: {0}";
        zhEntries[StringKey.ScanAgentDefinitionFailedLog] = "扫描代理定义目录失败: {0}";
        zhEntries[StringKey.CustomAgentWhenToUse] = "自定义代理: {0}";

        // === ServiceRegistration.CoreServices ===
        defaultEntries[StringKey.FileOperationConfigValidationFailed] = "FileOperationConfig validation failed";
        defaultEntries[StringKey.ShellExecutionConfigValidationFailed] = "ShellExecutionConfig validation failed";

        zhEntries[StringKey.FileOperationConfigValidationFailed] = "FileOperationConfig 验证失败";
        zhEntries[StringKey.ShellExecutionConfigValidationFailed] = "ShellExecutionConfig 验证失败";

        // === ServiceRegistration.Skills ===
        defaultEntries[StringKey.RegisterPluginSkillFailedLog] = "Failed to register plugin {0} skill: {1}";

        zhEntries[StringKey.RegisterPluginSkillFailedLog] = "注册插件 {0} 技能失败: {1}";
    }

    private static void RegisterSyncEntriesPart19(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === TeamMemorySyncHostedService ===
        defaultEntries[StringKey.TeamMemorySyncStartedLog] = "TeamMemorySyncHostedService started";
        defaultEntries[StringKey.TeamMemorySyncStartFailedLog] = "TeamMemorySyncHostedService start failed, will retry in background";
        defaultEntries[StringKey.TeamMemorySyncStoppedLog] = "TeamMemorySyncHostedService stopped";
        defaultEntries[StringKey.TeamMemorySyncStopFailedLog] = "TeamMemorySyncHostedService stop failed";

        zhEntries[StringKey.TeamMemorySyncStartedLog] = "TeamMemorySyncHostedService 已启动";
        zhEntries[StringKey.TeamMemorySyncStartFailedLog] = "TeamMemorySyncHostedService 启动失败，将在后台重试";
        zhEntries[StringKey.TeamMemorySyncStoppedLog] = "TeamMemorySyncHostedService 已停止";
        zhEntries[StringKey.TeamMemorySyncStopFailedLog] = "TeamMemorySyncHostedService 停止失败";

        // === McpToolSyncBridge ===
        defaultEntries[StringKey.McpToolSyncUpdatedLog] = "MCP tool sync: updated {0} tool specs to ChatContextManager";
        defaultEntries[StringKey.McpToolSyncFailedLog] = "MCP tool sync failed";
        defaultEntries[StringKey.McpResourceSyncMessage] = "MCP server {0} resource list changed, current resources: {1}, please re-read as needed";
        defaultEntries[StringKey.McpResourceSyncUpdatedLog] = "MCP resource sync: notified {0} resource changes for {1}";
        defaultEntries[StringKey.McpResourceSyncFailedLog] = "MCP resource sync failed";
        defaultEntries[StringKey.McpPromptSyncMessage] = "MCP server {0} prompt template list changed, current templates: {1}, please re-fetch as needed";
        defaultEntries[StringKey.McpPromptSyncUpdatedLog] = "MCP prompt template sync: notified {0} template changes for {1}";
        defaultEntries[StringKey.McpPromptSyncFailedLog] = "MCP prompt template sync failed";

        zhEntries[StringKey.McpToolSyncUpdatedLog] = "MCP 工具同步联动: 已更新 {0} 个工具规格到 ChatContextManager";
        zhEntries[StringKey.McpToolSyncFailedLog] = "MCP 工具同步联动失败";
        zhEntries[StringKey.McpResourceSyncMessage] = "MCP 服务器 {0} 的资源列表已变更，当前资源: {1}，请按需重新读取";
        zhEntries[StringKey.McpResourceSyncUpdatedLog] = "MCP 资源同步联动: 已通知 {0} 的 {1} 个资源变更";
        zhEntries[StringKey.McpResourceSyncFailedLog] = "MCP 资源同步联动失败";
        zhEntries[StringKey.McpPromptSyncMessage] = "MCP 服务器 {0} 的提示模板列表已变更，当前模板: {1}，请按需重新获取";
        zhEntries[StringKey.McpPromptSyncUpdatedLog] = "MCP 提示模板同步联动: 已通知 {0} 的 {1} 个模板变更";
        zhEntries[StringKey.McpPromptSyncFailedLog] = "MCP 提示模板同步联动失败";

        // === TaskService ===
        defaultEntries[StringKey.CircularDependencyRejected] = "Setting dependency would create circular dependency, operation rejected";
        defaultEntries[StringKey.DependencyAlreadyExists] = "Dependency already exists";
        defaultEntries[StringKey.TaskNoDependencies] = "Task {0} has no dependencies";

        zhEntries[StringKey.CircularDependencyRejected] = "设置依赖将创建循环依赖，操作被拒绝";
        zhEntries[StringKey.DependencyAlreadyExists] = "依赖关系已存在";
        zhEntries[StringKey.TaskNoDependencies] = "任务 {0} 没有依赖关系";

        // === InProcessTeammateTask ===
        defaultEntries[StringKey.InProcessTeammateStartLog] = "Starting in-process Teammate: {0}, task: {1}, continuous: {2}";
        defaultEntries[StringKey.InProcessTeammateFailedLog] = "In-process Teammate {0} execution failed";
        defaultEntries[StringKey.CleanupTeammateAgentFailedLog] = "Failed to cleanup Agent resources for Teammate {0}";
        defaultEntries[StringKey.CleanupTeammateAttemptFailedLog] = "Attempt to cleanup Teammate {0} failed";

        zhEntries[StringKey.InProcessTeammateStartLog] = "启动进程内 Teammate: {0}, 任务: {1}, 连续模式: {2}";
        zhEntries[StringKey.InProcessTeammateFailedLog] = "进程内 Teammate {0} 执行失败";
        zhEntries[StringKey.CleanupTeammateAgentFailedLog] = "清理 Teammate {0} 的 Agent 资源失败";
        zhEntries[StringKey.CleanupTeammateAttemptFailedLog] = "尝试清理 Teammate {0} 失败";
    }

    private static void RegisterSyncEntriesPart20(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === LocalShellTask ===
        defaultEntries[StringKey.LocalShellTaskStartLog] = "Executing local shell task: {0}, command: {1}";
        defaultEntries[StringKey.CommandTimeout] = "Command execution timeout";
        defaultEntries[StringKey.LocalShellTaskFailedLog] = "Local shell task {0} execution failed";
        defaultEntries[StringKey.LocalPowershellTaskStartLog] = "Executing local PowerShell task: {0}, command: {1}";
        defaultEntries[StringKey.LocalPowershellTaskFailedLog] = "Local PowerShell task {0} execution failed";

        zhEntries[StringKey.LocalShellTaskStartLog] = "执行本地 Shell 任务: {0}, 命令: {1}";
        zhEntries[StringKey.CommandTimeout] = "命令执行超时";
        zhEntries[StringKey.LocalShellTaskFailedLog] = "本地 Shell 任务 {0} 执行失败";
        zhEntries[StringKey.LocalPowershellTaskStartLog] = "执行本地 PowerShell 任务: {0}, 命令: {1}";
        zhEntries[StringKey.LocalPowershellTaskFailedLog] = "本地 PowerShell 任务 {0} 执行失败";

        // === HighWaterMarkManager ===
        defaultEntries[StringKey.LockAcquireTimeout] = "Lock acquire timeout: {0}";

        zhEntries[StringKey.LockAcquireTimeout] = "获取锁超时: {0}";

        // === TaskFileWriter ===
        defaultEntries[StringKey.DeleteTempFileFailedLog] = "Failed to delete temp file: {0}";

        zhEntries[StringKey.DeleteTempFileFailedLog] = "删除临时文件失败: {0}";

        // === StructuredTaskMarkdown ===
        defaultEntries[StringKey.TaskHeader] = "# Task: {0}";
        defaultEntries[StringKey.LabelPriority] = "- **Priority**: {0}";
        defaultEntries[StringKey.LabelCreatedAt] = "- **Created**: {0}";
        defaultEntries[StringKey.LabelWorkScope] = "- **Work scope**: {0}";
        defaultEntries[StringKey.LabelParentTask] = "- **Parent task**: {0}";
        defaultEntries[StringKey.SectionDescription] = "## Description";
        defaultEntries[StringKey.StructuredTaskCount] = "## Structured tasks ({0})";
        defaultEntries[StringKey.TaskOrderDescription] = "### {0} Task {1}: {2}";
        defaultEntries[StringKey.LabelTaskStatus] = "- **Status**: {0}";
        defaultEntries[StringKey.LabelTaskResult] = "- **Result**: {0}";
        defaultEntries[StringKey.LabelPossibilities] = "**Possibilities**:";
        defaultEntries[StringKey.ExclusionReasonSuffix] = " ← Exclusion reason: {0}";

        zhEntries[StringKey.TaskHeader] = "# 任务: {0}";
        zhEntries[StringKey.LabelPriority] = "- **优先级**: {0}";
        zhEntries[StringKey.LabelCreatedAt] = "- **创建时间**: {0}";
        zhEntries[StringKey.LabelWorkScope] = "- **工作范围**: {0}";
        zhEntries[StringKey.LabelParentTask] = "- **父任务**: {0}";
        zhEntries[StringKey.SectionDescription] = "## 描述";
        zhEntries[StringKey.StructuredTaskCount] = "## 结构化任务 ({0})";
        zhEntries[StringKey.TaskOrderDescription] = "### {0} 任务 {1}: {2}";
        zhEntries[StringKey.LabelTaskStatus] = "- **状态**: {0}";
        zhEntries[StringKey.LabelTaskResult] = "- **结果**: {0}";
        zhEntries[StringKey.LabelPossibilities] = "**可能性**:";
        zhEntries[StringKey.ExclusionReasonSuffix] = " ← 排除原因: {0}";
    }

    private static void RegisterSyncEntriesPart21(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === ToolPortingPlanRunner ===
        defaultEntries[StringKey.PortingPlanStartLog] = "Tool porting parallel plan execution started";
        defaultEntries[StringKey.StartTimeLog] = "Start time: {0} UTC";
        defaultEntries[StringKey.FirstWaveTaskCount] = "First wave tasks: {0} (no dependencies)";
        defaultEntries[StringKey.SecondWaveTaskCount] = "Second wave tasks: {0} (conditional trigger)";
        defaultEntries[StringKey.SuggestedAgentCount] = "Suggested agent count: {0}";
        defaultEntries[StringKey.ExecutionReport] = "Execution report";
        defaultEntries[StringKey.TotalTaskCount] = "Total tasks: {0}";
        defaultEntries[StringKey.CompletedCount] = "Completed: {0}";
        defaultEntries[StringKey.FailedCount] = "Failed: {0}";
        defaultEntries[StringKey.PendingCount] = "Pending: {0}";
        defaultEntries[StringKey.CompletionRate] = "Completion rate: {0:F1}%";
        defaultEntries[StringKey.ExecutionDuration] = "Execution duration: {0:F2} seconds";
        defaultEntries[StringKey.FailedTaskList] = "Failed task list:";
        defaultEntries[StringKey.TaskDetails] = "Task details:";
        defaultEntries[StringKey.AgentCountLabel] = "{0} ({1} agents) - {2}";
        defaultEntries[StringKey.ExecutionResultLabel] = "Execution result: {0}";
        defaultEntries[StringKey.SuccessLabel] = "success";
        defaultEntries[StringKey.FailedLabel] = "failed";
        defaultEntries[StringKey.PortingPlanTitle] = "# Tool Porting Parallel Plan";
        defaultEntries[StringKey.SectionOverview] = "## Overview";
        defaultEntries[StringKey.TotalTasksLabel] = "- **Total tasks**: {0}";
        defaultEntries[StringKey.FirstWaveLabel] = "- **First wave tasks**: {0} (no dependencies, can start immediately in parallel)";
        defaultEntries[StringKey.SecondWaveLabel] = "- **Second wave tasks**: {0} (conditional trigger)";
        defaultEntries[StringKey.SuggestedAgentsLabel] = "- **Suggested agent count**: {0}";

        zhEntries[StringKey.PortingPlanStartLog] = "工具移植并行计划执行开始";
        zhEntries[StringKey.StartTimeLog] = "启动时间: {0} UTC";
        zhEntries[StringKey.FirstWaveTaskCount] = "第一波任务数: {0} (无依赖)";
        zhEntries[StringKey.SecondWaveTaskCount] = "第二波任务数: {0} (条件触发)";
        zhEntries[StringKey.SuggestedAgentCount] = "建议智能体总数: {0}";
        zhEntries[StringKey.ExecutionReport] = "执行报告";
        zhEntries[StringKey.TotalTaskCount] = "总任务数: {0}";
        zhEntries[StringKey.CompletedCount] = "已完成: {0}";
        zhEntries[StringKey.FailedCount] = "失败: {0}";
        zhEntries[StringKey.PendingCount] = "待处理: {0}";
        zhEntries[StringKey.CompletionRate] = "完成率: {0:F1}%";
        zhEntries[StringKey.ExecutionDuration] = "执行时长: {0:F2} 秒";
        zhEntries[StringKey.FailedTaskList] = "失败任务列表:";
        zhEntries[StringKey.TaskDetails] = "任务详情:";
        zhEntries[StringKey.AgentCountLabel] = "{0} ({1} 智能体) - {2}";
        zhEntries[StringKey.ExecutionResultLabel] = "执行结果: {0}";
        zhEntries[StringKey.SuccessLabel] = "成功";
        zhEntries[StringKey.FailedLabel] = "失败";
        zhEntries[StringKey.PortingPlanTitle] = "# 工具移植并行计划";
        zhEntries[StringKey.SectionOverview] = "## 概览";
        zhEntries[StringKey.TotalTasksLabel] = "- **总任务数**: {0}";
        zhEntries[StringKey.FirstWaveLabel] = "- **第一波任务**: {0} (无依赖，可立即并行启动)";
        zhEntries[StringKey.SecondWaveLabel] = "- **第二波任务**: {0} (条件触发)";
        zhEntries[StringKey.SuggestedAgentsLabel] = "- **建议智能体总数**: {0}";
    }

    private static void RegisterSyncEntriesPart22(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        defaultEntries[StringKey.FirstWaveImmediateStart] = "## First wave tasks (start immediately)";
        defaultEntries[StringKey.FirstWaveTableHeader] = "| Task | Agents | Priority | Work scope |";
        defaultEntries[StringKey.AgentScopeLabel] = "Agent{0}: {1}";
        defaultEntries[StringKey.SecondWaveConditionalTrigger] = "## Second wave tasks (conditional trigger)";
        defaultEntries[StringKey.SecondWaveTableHeader] = "| Task | Agents | Priority | Dependencies | Work scope |";
        defaultEntries[StringKey.SectionExecutionOrder] = "## Execution order";
        defaultEntries[StringKey.PhaseLabel] = "Phase {0}: {1}";
        defaultEntries[StringKey.SectionDependencyGraph] = "## Dependency graph";
        defaultEntries[StringKey.FirstWaveParallelStart] = "First wave (parallel start)";
        defaultEntries[StringKey.IndependentLabel] = "[Independent]";
        defaultEntries[StringKey.FullTaskScope] = "Full task";
        defaultEntries[StringKey.FirstWaveDescription] = "First wave: 9 independent tasks start in parallel";
        defaultEntries[StringKey.SecondWaveDescription] = "Second wave: 3 dependent tasks conditionally triggered";

        zhEntries[StringKey.FirstWaveImmediateStart] = "## 第一波任务（立即启动）";
        zhEntries[StringKey.FirstWaveTableHeader] = "| 任务 | 智能体数 | 优先级 | 工作范围 |";
        zhEntries[StringKey.AgentScopeLabel] = "智能体{0}: {1}";
        zhEntries[StringKey.SecondWaveConditionalTrigger] = "## 第二波任务（条件触发）";
        zhEntries[StringKey.SecondWaveTableHeader] = "| 任务 | 智能体数 | 优先级 | 依赖任务 | 工作范围 |";
        zhEntries[StringKey.SectionExecutionOrder] = "## 执行顺序";
        zhEntries[StringKey.PhaseLabel] = "阶段 {0}: {1}";
        zhEntries[StringKey.SectionDependencyGraph] = "## 依赖关系图";
        zhEntries[StringKey.FirstWaveParallelStart] = "第一波（并行启动）";
        zhEntries[StringKey.IndependentLabel] = "[独立]";
        zhEntries[StringKey.FullTaskScope] = "完整任务";
        zhEntries[StringKey.FirstWaveDescription] = "第一波：9个独立任务并行启动";
        zhEntries[StringKey.SecondWaveDescription] = "第二波：3个依赖任务条件触发";

        // === ToolPortingScheduler ===
        defaultEntries[StringKey.Task01Desc] = "Agent scheduling core framework: scheduler interface, state management, lifecycle management, memory snapshot";
        defaultEntries[StringKey.Task03Desc] = "MCP tool interop system: MCP client, authentication, resource management, collapse classification";
        defaultEntries[StringKey.Task04Desc] = "Task lifecycle management: create, get, list, update, stop, output";
        defaultEntries[StringKey.Task05Desc] = "Web features: Web search, content fetch, URL pre-approval, HTML extraction";
        defaultEntries[StringKey.Task07Desc] = "Shell security enhancement (Bash): permission management, security validation, destructive command detection, path validation";
        defaultEntries[StringKey.Task08Desc] = "Shell security enhancement (PowerShell): permission management, security validation, Git safety check, CLM types";
        defaultEntries[StringKey.Task09Desc] = "LSP language server support: LSP client, formatters, symbol context, schema definitions";
        defaultEntries[StringKey.Task10Desc] = "Configuration and scheduled tasks: config management, Cron task manager (create, delete, list)";
        defaultEntries[StringKey.Task11Desc] = "File operations enhancement: file edit tool, type definitions, image processor, read limits";
        defaultEntries[StringKey.Task02Desc] = "User interaction and plan mode: AskUserQuestionTool, PlanMode tools, 5 built-in Agents";
        defaultEntries[StringKey.Task06Desc] = "Todo and tool search: TodoWriteTool, ToolSearchTool, persistent storage";
        defaultEntries[StringKey.Task12Desc] = "Skills and messaging system: SkillTool, SendMessageTool, multi-Agent generation, sub-Agent management";
        defaultEntries[StringKey.TaskStarted] = "Task started";
        defaultEntries[StringKey.TaskCompletedMsg] = "Task completed";
    }

    private static void RegisterSyncEntriesPart23(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.Task01Desc] = "Agent 调度核心框架：调度器接口、状态管理、生命周期管理、内存快照";
        zhEntries[StringKey.Task03Desc] = "MCP 工具互操作体系：MCP客户端、认证、资源管理、折叠分类";
        zhEntries[StringKey.Task04Desc] = "任务生命周期管理：创建、获取、列出、更新、停止、输出";
        zhEntries[StringKey.Task05Desc] = "Web 功能实现：Web搜索、内容获取、URL预批准、HTML提取";
        zhEntries[StringKey.Task07Desc] = "Shell 安全增强(Bash)：权限管理、安全验证、破坏性命令检测、路径验证";
        zhEntries[StringKey.Task08Desc] = "Shell 安全增强(PowerShell)：权限管理、安全验证、Git安全检查、CLM类型";
        zhEntries[StringKey.Task09Desc] = "LSP 语言服务器支持：LSP客户端、格式化器、符号上下文、模式定义";
        zhEntries[StringKey.Task10Desc] = "配置与定时任务：配置管理、Cron任务管理器（创建、删除、列出）";
        zhEntries[StringKey.Task11Desc] = "文件操作增强：文件编辑工具、类型定义、图像处理器、读取限制";
        zhEntries[StringKey.Task02Desc] = "用户交互与计划模式：AskUserQuestionTool、PlanMode工具、5个内置Agent";
        zhEntries[StringKey.Task06Desc] = "待办与工具搜索：TodoWriteTool、ToolSearchTool、持久化存储";
        zhEntries[StringKey.Task12Desc] = "技能与消息系统：SkillTool、SendMessageTool、多Agent生成、子Agent管理";
        zhEntries[StringKey.TaskStarted] = "任务已启动";
        zhEntries[StringKey.TaskCompletedMsg] = "任务完成";

        // === FileBasedTaskService ===
        defaultEntries[StringKey.CreateTaskDirLog] = "Created task directory: {0}";
        defaultEntries[StringKey.CreateTaskLog] = "Created task: {0} - {1}";
        defaultEntries[StringKey.CreateTaskFailedLog] = "Failed to create task";
        defaultEntries[StringKey.ListTaskFailedLog] = "Failed to list tasks";
        defaultEntries[StringKey.TaskNotExist] = "Task {0} does not exist";
        defaultEntries[StringKey.UpdateTaskLog] = "Updated task: {0}";
        defaultEntries[StringKey.UpdateTaskFailedLog] = "Failed to update task: {0}";
        defaultEntries[StringKey.SetTaskDepFailedLog] = "Failed to set task dependency: {0}";
        defaultEntries[StringKey.RemoveTaskDepFailedLog] = "Failed to remove task dependency: {0}";
        defaultEntries[StringKey.DeleteTaskFileFailedLog] = "Failed to delete task file: {0}";
        defaultEntries[StringKey.TaskListResetLog] = "Task list reset, max ID: {0}";

        zhEntries[StringKey.CreateTaskDirLog] = "创建任务目录: {0}";
        zhEntries[StringKey.CreateTaskLog] = "创建任务: {0} - {1}";
        zhEntries[StringKey.CreateTaskFailedLog] = "创建任务失败";
        zhEntries[StringKey.ListTaskFailedLog] = "列出任务失败";
        zhEntries[StringKey.TaskNotExist] = "任务 {0} 不存在";
        zhEntries[StringKey.UpdateTaskLog] = "更新任务: {0}";
        zhEntries[StringKey.UpdateTaskFailedLog] = "更新任务失败: {0}";
        zhEntries[StringKey.SetTaskDepFailedLog] = "设置任务依赖失败: {0}";
        zhEntries[StringKey.RemoveTaskDepFailedLog] = "移除任务依赖失败: {0}";
        zhEntries[StringKey.DeleteTaskFileFailedLog] = "删除任务文件失败: {0}";
        zhEntries[StringKey.TaskListResetLog] = "任务列表已重置，最高ID: {0}";
    }

    private static void RegisterSyncEntriesPart24(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === TaskExecutor ===
        defaultEntries[StringKey.StartTaskLog] = "Starting task: {0} (requires {1} agents)";
        defaultEntries[StringKey.TaskCancelledMsg] = "Task cancelled";
        defaultEntries[StringKey.TaskCancelledLog] = "Task cancelled: {0}";
        defaultEntries[StringKey.TaskExecErrorLog] = "Task execution error: {0}";
        defaultEntries[StringKey.AgentCoordinatorNotInit] = "AgentCoordinator not initialized";
        defaultEntries[StringKey.AgentTaskInstructions] = "This is agent {0}/{1} for task '{2}'. {3}";
        defaultEntries[StringKey.CreateSubAgentLog] = "[Task {0}] Created sub Agent {1} ({2}/{3})";
        defaultEntries[StringKey.TaskAllAgentsSuccessLog] = "Task completed: {0} (all {1} agents succeeded)";
        defaultEntries[StringKey.TaskPartialSuccessLog] = "Task partially completed: {0} ({1}/{2} agents succeeded)";
        defaultEntries[StringKey.AllAgentsFailedMsg] = "All agents failed: {0}";
        defaultEntries[StringKey.TaskFailedLog] = "Task failed: {0} - {1}";
        defaultEntries[StringKey.CleanupAgentFailedLog] = "Exception while cleaning up Agent {0}";
        defaultEntries[StringKey.SimModeExecLog] = "[Simulated mode] Executing task: {0}";
        defaultEntries[StringKey.SimModeCompleteLog] = "[Simulated] All {0} agents completed execution";
        defaultEntries[StringKey.ExecTaskLabel] = "Execute task: {0}";
        defaultEntries[StringKey.TaskDescLabel] = "Task description: {0}";
        defaultEntries[StringKey.AgentIndexLabel] = "Agent index: {0}/{1}";
        defaultEntries[StringKey.PriorityLabel] = "Priority: {0}";
        defaultEntries[StringKey.DepsLabel] = "Dependencies: {0}";
        defaultEntries[StringKey.TaskExecReportTitle] = "=== Task execution report: {0} ===";
        defaultEntries[StringKey.ExecTimeLabel] = "Execution time: {0} ~ {1}";
        defaultEntries[StringKey.TotalDurationLabel] = "Total duration: {0:F2} seconds";
        defaultEntries[StringKey.AgentCountLabel2] = "Agent count: {0}";
        defaultEntries[StringKey.SuccessFailCount] = "Success: {0} / Failed: {1}";
        defaultEntries[StringKey.AgentResultHeader] = "--- Agent {0} ({1}) ---";
        defaultEntries[StringKey.StatusSuccess] = "Success";
        defaultEntries[StringKey.StatusFailed] = "Failed";
        defaultEntries[StringKey.ExecDurationLabel] = "Execution duration: {0} ms";
        defaultEntries[StringKey.OutputLabel] = "Output:\n{0}";
        defaultEntries[StringKey.ErrorLabel] = "Error: {0}";
        defaultEntries[StringKey.MergedOutputTitle] = "=== Merged output ===";
        defaultEntries[StringKey.MultiAgentResultTitle] = "Collaboration results from multiple agents:";
        defaultEntries[StringKey.AgentContributionHeader] = "--- Agent {0}'s contribution ---";
    }

    private static void RegisterSyncEntriesPart25(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.StartTaskLog] = "启动任务: {0} (需要 {1} 个智能体)";
        zhEntries[StringKey.TaskCancelledMsg] = "任务被取消";
        zhEntries[StringKey.TaskCancelledLog] = "任务被取消: {0}";
        zhEntries[StringKey.TaskExecErrorLog] = "任务执行异常: {0}";
        zhEntries[StringKey.AgentCoordinatorNotInit] = "AgentCoordinator 未初始化";
        zhEntries[StringKey.AgentTaskInstructions] = "这是任务 '{2}' 的第 {0}/{1} 个智能体。{3}";
        zhEntries[StringKey.CreateSubAgentLog] = "[任务 {0}] 创建子 Agent {1} ({2}/{3})";
        zhEntries[StringKey.TaskAllAgentsSuccessLog] = "任务完成: {0} (所有 {1} 个智能体执行成功)";
        zhEntries[StringKey.TaskPartialSuccessLog] = "任务部分完成: {0} ({1}/{2} 个智能体成功)";
        zhEntries[StringKey.AllAgentsFailedMsg] = "所有智能体执行失败: {0}";
        zhEntries[StringKey.TaskFailedLog] = "任务失败: {0} - {1}";
        zhEntries[StringKey.CleanupAgentFailedLog] = "清理 Agent {0} 时发生异常";
        zhEntries[StringKey.SimModeExecLog] = "[模拟模式] 执行任务: {0}";
        zhEntries[StringKey.SimModeCompleteLog] = "[模拟] 所有 {0} 个智能体执行完成";
        zhEntries[StringKey.ExecTaskLabel] = "执行任务: {0}";
        zhEntries[StringKey.TaskDescLabel] = "任务描述: {0}";
        zhEntries[StringKey.AgentIndexLabel] = "智能体编号: {0}/{1}";
        zhEntries[StringKey.PriorityLabel] = "优先级: {0}";
        zhEntries[StringKey.DepsLabel] = "依赖任务: {0}";
        zhEntries[StringKey.TaskExecReportTitle] = "=== 任务执行报告: {0} ===";
        zhEntries[StringKey.ExecTimeLabel] = "执行时间: {0} ~ {1}";
        zhEntries[StringKey.TotalDurationLabel] = "总耗时: {0:F2} 秒";
        zhEntries[StringKey.AgentCountLabel2] = "智能体数量: {0}";
        zhEntries[StringKey.SuccessFailCount] = "成功: {0} / 失败: {1}";
        zhEntries[StringKey.AgentResultHeader] = "--- 智能体 {0} ({1}) ---";
        zhEntries[StringKey.StatusSuccess] = "成功";
        zhEntries[StringKey.StatusFailed] = "失败";
        zhEntries[StringKey.ExecDurationLabel] = "执行耗时: {0} ms";
        zhEntries[StringKey.OutputLabel] = "输出:\n{0}";
        zhEntries[StringKey.ErrorLabel] = "错误: {0}";
        zhEntries[StringKey.MergedOutputTitle] = "=== 合并输出 ===";
        zhEntries[StringKey.MultiAgentResultTitle] = "多个智能体的协作结果:";
        zhEntries[StringKey.AgentContributionHeader] = "--- 智能体 {0} 的贡献 ---";

        // === ParallelExecutionEngine ===
        defaultEntries[StringKey.SimModeOnlyCtor] = "This constructor is for simulation mode only";
        defaultEntries[StringKey.StartParallelPlanLog] = "Starting parallel tool porting plan execution";
        defaultEntries[StringKey.TotalTaskCountLog] = "Total task count: {0}";
        defaultEntries[StringKey.ExecCancelledLog] = "Execution cancelled";
        defaultEntries[StringKey.ParallelPlanCompleteLog] = "Parallel plan execution completed. Completion rate: {0:F1}%";
        defaultEntries[StringKey.DepsMetTaskReadyLog] = "Dependencies met, task {0} is now ready to start";

        zhEntries[StringKey.SimModeOnlyCtor] = "此构造函数仅用于模拟模式";
        zhEntries[StringKey.StartParallelPlanLog] = "开始执行并行工具移植计划";
        zhEntries[StringKey.TotalTaskCountLog] = "总任务数量: {0}";
        zhEntries[StringKey.ExecCancelledLog] = "执行被取消";
        zhEntries[StringKey.ParallelPlanCompleteLog] = "并行计划执行完成。完成率: {0:F1}%";
        zhEntries[StringKey.DepsMetTaskReadyLog] = "依赖满足，任务 {0} 现在可以启动";
    }

    private static void RegisterSyncEntriesPart26(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === AgentTaskResult ===
        defaultEntries[StringKey.AgentTaskResultFormat] = "[{0}] Task {1} (Agent: {2}, Duration: {3}ms)";

        zhEntries[StringKey.AgentTaskResultFormat] = "[{0}] 任务 {1} (Agent: {2}, 耗时: {3}ms)";

        // === TaskRuntime ===
        defaultEntries[StringKey.RuntimeCreateTaskLog] = "Created task: {0} - {1}";
        defaultEntries[StringKey.RuntimeTaskNotExist] = "Task {0} does not exist";
        defaultEntries[StringKey.RuntimeUpdateTaskLog] = "Updated task: {0} → {1}";
        defaultEntries[StringKey.DepTaskNotExist] = "Dependency task {0} does not exist";
        defaultEntries[StringKey.RuntimeSetDepLog] = "Set dependency: {0} → {1}";
        defaultEntries[StringKey.DepNotExist] = "Dependency {0} does not exist";
        defaultEntries[StringKey.PersistTasksLog] = "Persisted {0} tasks";
        defaultEntries[StringKey.CrashRecoveryMsg] = "Process crashed, task recovered to pending";
        defaultEntries[StringKey.RecoverTasksLog] = "Recovered {0} tasks";
        defaultEntries[StringKey.RemoteAgentTaskExecutorNotRegistered] = "RemoteAgentTaskExecutor not registered";
        defaultEntries[StringKey.WorkflowTaskExecutorNotRegistered] = "WorkflowTaskExecutor not registered";
        defaultEntries[StringKey.MonitorMcpTaskExecutorNotRegistered] = "MonitorMcpTaskExecutor not registered";
        defaultEntries[StringKey.LocalShellTaskExecutorNotRegistered] = "LocalShellTaskExecutor not registered";
        defaultEntries[StringKey.InProcessTeammateTaskExecutorNotRegistered] = "InProcessTeammateTaskExecutor not registered";

        zhEntries[StringKey.RuntimeCreateTaskLog] = "创建任务: {0} - {1}";
        zhEntries[StringKey.RuntimeTaskNotExist] = "任务 {0} 不存在";
        zhEntries[StringKey.RuntimeUpdateTaskLog] = "更新任务: {0} → {1}";
        zhEntries[StringKey.DepTaskNotExist] = "依赖任务 {0} 不存在";
        zhEntries[StringKey.RuntimeSetDepLog] = "设置依赖: {0} → {1}";
        zhEntries[StringKey.DepNotExist] = "依赖 {0} 不存在";
        zhEntries[StringKey.PersistTasksLog] = "持久化 {0} 个任务";
        zhEntries[StringKey.CrashRecoveryMsg] = "进程崩溃，任务恢复为待执行";
        zhEntries[StringKey.RecoverTasksLog] = "恢复 {0} 个任务";
        zhEntries[StringKey.RemoteAgentTaskExecutorNotRegistered] = "RemoteAgentTaskExecutor 未注册";
        zhEntries[StringKey.WorkflowTaskExecutorNotRegistered] = "WorkflowTaskExecutor 未注册";
        zhEntries[StringKey.MonitorMcpTaskExecutorNotRegistered] = "MonitorMcpTaskExecutor 未注册";
        zhEntries[StringKey.LocalShellTaskExecutorNotRegistered] = "LocalShellTaskExecutor 未注册";
        zhEntries[StringKey.InProcessTeammateTaskExecutorNotRegistered] = "InProcessTeammateTaskExecutor 未注册";
    }

    private static void RegisterSyncEntriesPart27(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        // === BuiltInAgentToolHandlers (additional) ===
        defaultEntries[StringKey.GeneralAgentDesc] = "Use General Agent to handle various tasks";
        defaultEntries[StringKey.ParamTask] = "Task description";
        defaultEntries[StringKey.ParamInput] = "Input content, optional";
        defaultEntries[StringKey.GeneralAgentCalledLog] = "Calling GeneralPurposeAgent, task: {0}";
        defaultEntries[StringKey.GeneralTaskFailed] = "Task execution failed: {0}";
        defaultEntries[StringKey.GeneralAgentErrorLog] = "Error calling GeneralPurposeAgent";
        defaultEntries[StringKey.GuideAgentDesc] = $"Use {BrandConstants.ProductName} Guide Agent to get usage help";
        defaultEntries[StringKey.ParamQuestion] = "Question or help needed";
        defaultEntries[StringKey.ParamFeature] = "Feature name, optional";
        defaultEntries[StringKey.GuideAgentCalledLog] = "Calling JoinCodeGuideAgent, question: {0}";
        defaultEntries[StringKey.GuideFailed] = "Failed to get help: {0}";
        defaultEntries[StringKey.GuideAgentErrorLog] = "Error calling JoinCodeGuideAgent";
        defaultEntries[StringKey.ListAgentsDesc] = "List all available built-in agents";
        defaultEntries[StringKey.AvailableBuiltInAgentsTitle] = "# Available Built-in Agents";
        defaultEntries[StringKey.SyncLabelDescription] = "- Description: {0}";
        defaultEntries[StringKey.UsageInstructions] = "## Usage instructions";
        defaultEntries[StringKey.PlanAgentUsage] = "- `plan_agent`: Create task plan";
        defaultEntries[StringKey.ExploreAgentUsage] = "- `explore_agent`: Explore codebase";
        defaultEntries[StringKey.VerificationAgentUsage] = "- `verification_agent`: Verify code";
        defaultEntries[StringKey.GeneralAgentUsage] = "- `general_agent`: General task processing";
        defaultEntries[StringKey.GuideAgentUsage] = "- `guide_agent`: Get usage help";
        defaultEntries[StringKey.PlanGenerated] = "[Plan generated] ID: {0}";
        defaultEntries[StringKey.ExploreCompleted] = "[Explore completed] ID: {0}";
        defaultEntries[StringKey.VerificationCompleted] = "[Verification completed] ID: {0}";
        defaultEntries[StringKey.TaskCompleted] = "[Task completed] ID: {0}";
        defaultEntries[StringKey.HelpInfo] = "[Help info] ID: {0}";
        defaultEntries[StringKey.LabelDurationMs] = "Duration: {0}ms";
        defaultEntries[StringKey.LabelTokenUsage] = "Token: {0}/{1}";
    }

    private static void RegisterSyncEntriesPart28(Dictionary<string, string> defaultEntries, Dictionary<string, string> zhEntries) {
        zhEntries[StringKey.GeneralAgentDesc] = "使用通用 Agent 处理各种任务";
        zhEntries[StringKey.ParamTask] = "任务描述";
        zhEntries[StringKey.ParamInput] = "输入内容，可选";
        zhEntries[StringKey.GeneralAgentCalledLog] = "调用 GeneralPurposeAgent，任务: {0}";
        zhEntries[StringKey.GeneralTaskFailed] = "任务执行失败: {0}";
        zhEntries[StringKey.GeneralAgentErrorLog] = "调用 GeneralPurposeAgent 时出错";
        zhEntries[StringKey.GuideAgentDesc] = $"使用 {BrandConstants.ProductName} 引导 Agent 获取使用帮助";
        zhEntries[StringKey.ParamQuestion] = "问题或需要的帮助";
        zhEntries[StringKey.ParamFeature] = "功能名称，可选";
        zhEntries[StringKey.GuideAgentCalledLog] = "调用 JoinCodeGuideAgent，问题: {0}";
        zhEntries[StringKey.GuideFailed] = "获取帮助失败: {0}";
        zhEntries[StringKey.GuideAgentErrorLog] = "调用 JoinCodeGuideAgent 时出错";
        zhEntries[StringKey.ListAgentsDesc] = "列出所有可用的内置 Agent";
        zhEntries[StringKey.AvailableBuiltInAgentsTitle] = "# 可用内置 Agent 列表";
        zhEntries[StringKey.SyncLabelDescription] = "- 描述: {0}";
        zhEntries[StringKey.UsageInstructions] = "## 使用说明";
        zhEntries[StringKey.PlanAgentUsage] = "- `plan_agent`: 制定任务计划";
        zhEntries[StringKey.ExploreAgentUsage] = "- `explore_agent`: 探索代码库";
        zhEntries[StringKey.VerificationAgentUsage] = "- `verification_agent`: 验证代码";
        zhEntries[StringKey.GeneralAgentUsage] = "- `general_agent`: 通用任务处理";
        zhEntries[StringKey.GuideAgentUsage] = "- `guide_agent`: 获取使用帮助";
        zhEntries[StringKey.PlanGenerated] = "[计划已生成] ID: {0}";
        zhEntries[StringKey.ExploreCompleted] = "[探索完成] ID: {0}";
        zhEntries[StringKey.VerificationCompleted] = "[验证完成] ID: {0}";
        zhEntries[StringKey.TaskCompleted] = "[任务完成] ID: {0}";
        zhEntries[StringKey.HelpInfo] = "[帮助信息] ID: {0}";
        zhEntries[StringKey.LabelDurationMs] = "耗时: {0}ms";
        zhEntries[StringKey.LabelTokenUsage] = "Token: {0}/{1}";
    }
}