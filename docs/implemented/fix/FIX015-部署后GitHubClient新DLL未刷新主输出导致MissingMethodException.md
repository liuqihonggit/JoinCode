# FIX015 部署后 GitHubClient 新 DLL 未刷新主输出导致 MissingMethodException

> 状态：fixed · 日期：2026-12-19 · 关联：ADR 0229 / TASK314

## 1. 真机复现

改造 `GitHubApiClient` 后执行 `Deploy-JccDev.ps1 -Configuration Debug` 成功（指针切到 `dev-c6-8df5dd969ae8555`），但随后：

```text
$ JCC_GITHUB_API_URL=http://127.0.0.1:1/ JCC_GITHUB_API_FALLBACK_URLS=https://api.github.com/ jcc gh api rate_limit
Unhandled exception. System.TypeInitializationException: The type initializer for 'JoinCode.Gh.GhDispatcher' threw an exception.
 ---> System.MissingMethodException: Method not found: 'Void IO.ProcessService.GitHubApiClient..ctor(HttpClient, IFileSystem, ILogger`1<GitHubApiClient>, Func`1<String>, IDownloader, System.TimeProvider)'.
   at JoinCode.Gh.GhHost.BuildHandler()
   at JoinCode.Gh.GhDispatcher..cctor()
```

## 2. 根因

`modules/apps/cli/JoinCode.csproj` 的 `CopyJccGhRuntimeFiles` 对 gh 卫星项目的支持 DLL 使用：

```xml
<Copy SourceFiles="@(JccGhSupportFiles)" DestinationFolder="$(TargetDir)"
      Condition="!Exists('$(TargetDir)%(Filename)%(Extension)')" SkipUnchangedFiles="true" />
```

规则本意是防止 gh 输出里的旧共享 DLL 覆盖主项目新 DLL，但副作用是：**主项目输出目录中一旦已存在同名文件，就永不刷新**。

实测证据：部署目录根 `JoinCode.GitHub.Client.dll` 为 12-14 旧版（91136 B），而 `tools/JoinCode.GitHub.Client.dll` 为新版（104960 B）；`artifacts/bin/JoinCode/.../JoinCode.GitHub.Client.dll` 也停留在 12-14。部署顺序中主项目产物最后拷贝，把 gh 插件刚铺好的新版又盖回旧版，`jcc-gh` 调用方是新签名、依赖是旧 DLL → `MissingMethodException`。

## 3. 修复

`JoinCode.csproj` 新增 gh 自有依赖显式跟进拷贝：

```xml
<JccGhOwnedFiles Include="$(JccGhOutputDir)JoinCode.GitHub.Client.*" />
<Copy SourceFiles="@(JccGhOwnedFiles)" DestinationFolder="$(TargetDir)" SkipUnchangedFiles="true" />
```

共享程序集继续保留 `!Exists` 保护（避免卫星旧 DLL 盖主项目新 DLL）；gh 自有程序集无条件按最新覆盖。备选的时间戳判断方案因 MSBuild 属性函数白名单不允许 `File.GetLastWriteTimeUtc` 而放弃。

## 4. 验收表

| 基建实现 | 消费点 | 已实现 | 已验收（真机验收记录） |
|---|---|---|---|
| `JoinCode.csproj` 新增 `JccGhOwnedFiles` 拷贝 | 主项目构建输出 → 部署目录 | ✅ | ✅ 重编主项目后 `artifacts/bin/JoinCode/.../JoinCode.GitHub.Client.dll` 更新为 22:37 新版（104960 B）；重新部署指针 `dev-c6-8df5dde08ca2b49` |
| 部署后 `jcc gh` 正常运行 | `jcc gh api rate_limit` | ✅ | ✅ 真机 A/B/C/D 均按预期返回，无 MissingMethodException（详见 TASK314 §4） |
