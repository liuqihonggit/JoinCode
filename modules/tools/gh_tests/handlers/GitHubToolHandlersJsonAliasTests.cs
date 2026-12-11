namespace Gh.Tests;

/// <summary>
/// --json 字段解析与状态语义回归 — 对应真实使用中踩到的四类"静默错误"：
/// <list type="number">
/// <item>camelCase 字段（mergedAt/headSha/displayTitle…）落空返回 <c>{}</c>，被误读成"没有该信息"</item>
/// <item><c>--state merged</c> 把非法 state 透传给 REST，返回空列表</item>
/// <item>PR 列表把已合并的 PR 显示成 closed</item>
/// <item>pr checks 用 limit 计数器统计 pass 压缩，输出"limit=2147483647"这种不存在的限制</item>
/// </list>
/// </summary>
public sealed partial class GitHubToolHandlersTests {
    /// <summary>系统 gh 的 --json 是 camelCase，REST 是 snake_case — 必须能对上，否则 {}</summary>
    [Fact]
    public async Task PrView_WithJson_CamelCaseFields_ResolveToSnakeCase() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """{"number":903,"state":"closed","merged_at":"2026-12-07T15:17:12Z","closed_at":"2026-12-07T15:17:12Z","created_at":"2026-12-07T10:00:00Z"}""",
        };

        var result = await _handler.GhPrViewAsync("903", common: new GitHubCommonOptions { JsonFields = "mergedAt,closedAt,createdAt", Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText()!;
        text.Should().Contain("\"mergedAt\":\"2026-12-07T15:17:12Z\"");
        text.Should().Contain("\"closedAt\":\"2026-12-07T15:17:12Z\"");
        text.Should().Contain("\"createdAt\":\"2026-12-07T10:00:00Z\"");
    }

    /// <summary>REST 对 merged/closed 都返回 state=closed；--json state 必须像系统 gh 一样返回 MERGED</summary>
    [Fact]
    public async Task PrView_WithJson_State_MergedMapsToMerged() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """{"number":903,"state":"closed","merged":true,"merged_at":"2026-12-07T15:17:12Z"}""",
        };

        var result = await _handler.GhPrViewAsync("903", common: new GitHubCommonOptions { JsonFields = "state", Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        result.GetFirstText()!.Should().Contain("\"state\":\"MERGED\"");
    }

    /// <summary>系统 gh 的 mergeCommit 是对象 {oid}，REST 只有 merge_commit_sha 字符串 — 形状要对齐，脚本才不用改</summary>
    [Fact]
    public async Task PrView_WithJson_MergeCommit_WrappedAsOidObject() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """{"number":903,"state":"closed","merge_commit_sha":"821c0bb85aaa"}""",
        };

        var result = await _handler.GhPrViewAsync("903", common: new GitHubCommonOptions { JsonFields = "mergeCommit", Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        result.GetFirstText()!.Should().Contain("\"mergeCommit\":{\"oid\":\"821c0bb85aaa\"}");
    }

    /// <summary>run 列表的 headSha/displayTitle 同属 camelCase→snake_case；顺带覆盖 isDraft/url/author 三个结构别名</summary>
    [Fact]
    public async Task RunList_WithJson_HeadShaAndDisplayTitle_Resolve() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """{"total_count":1,"workflow_runs":[{"id":7,"head_sha":"60388db","display_title":"fix: x","status":"completed","conclusion":"success"}]}""",
        };

        var result = await _handler.GhRunListAsync(common: new GitHubCommonOptions { JsonFields = "id,headSha,displayTitle,status", Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText()!;
        text.Should().Contain("\"headSha\":\"60388db\"");
        text.Should().Contain("\"displayTitle\":\"fix: x\"");
        text.Should().Contain("\"id\":7");
    }

    /// <summary>结构别名：isDraft→draft, url→html_url, author→user</summary>
    [Fact]
    public async Task PrView_WithJson_StructuralAliases_Resolve() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """{"number":1,"draft":true,"html_url":"https://github.com/o/r/pull/1","user":{"login":"me"}}""",
        };

        var result = await _handler.GhPrViewAsync("1", common: new GitHubCommonOptions { JsonFields = "isDraft,url,author", Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        var text = result.GetFirstText()!;
        text.Should().Contain("\"isDraft\":true");
        text.Should().Contain("\"url\":\"https://github.com/o/r/pull/1\"");
        text.Should().Contain("\"author\":{\"login\":\"me\"}");
    }

    /// <summary>字段全落空必须是错误，不能返回 {}</summary>
    [Fact]
    public async Task PrView_WithJson_UnknownField_ReturnsErrorInsteadOfEmptyObject() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """{"number":903,"title":"t","state":"closed"}""",
        };

        var result = await _handler.GhPrViewAsync("903", common: new GitHubCommonOptions { JsonFields = "noSuchField", Repo = "owner/repo" });

        result.IsError.Should().BeTrue("字段写错要报错，静默 {} 会被读成'该记录没有此信息'");
        var text = result.GetFirstText()!;
        text.Should().Contain("无法解析");
        text.Should().Contain("可用字段");
        text.Should().Contain("number");
    }

    /// <summary>空数组只是没数据，字段名对错无从判断 — 不能借机报"字段无法解析"</summary>
    [Fact]
    public async Task RunList_WithJson_EmptyArray_DoesNotReportUnknownField() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """{"total_count":0,"workflow_runs":[]}""",
        };

        var result = await _handler.GhRunListAsync(common: new GitHubCommonOptions { JsonFields = "headSha", Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        result.GetFirstText()!.Should().Contain("[]");
    }

    /// <summary>--state merged 过去直接把 merged 透传给 REST（非法取值）→ 空列表；现在翻成 closed 再本地按 merged_at 过滤</summary>
    [Fact]
    public async Task PrList_StateMerged_QueriesClosedAndFiltersByMergedAt() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """
                [{"number":10,"title":"merged one","state":"closed","merged_at":"2026-12-07T15:17:12Z"},
                 {"number":11,"title":"closed but not merged","state":"closed","merged_at":null}]
                """,
        };

        var result = await _handler.GhPrListAsync(state: "merged", common: new GitHubCommonOptions { Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        _api.LastQuery["state"].Should().Be("closed", "REST /pulls 只接受 open/closed/all");
        var text = result.GetFirstText()!;
        text.Should().Contain("merged one");
        text.Should().NotContain("closed but not merged");
        text.Should().Contain("merged\t", "已合并的 PR 状态列应显示 merged 而非 closed");
    }

    /// <summary>列表项没有 merged 布尔字段，但有 merged_at；--json state 同样归一化为 MERGED</summary>
    [Fact]
    public async Task PrList_WithJson_State_MergedAtMapsToMerged() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """[{"number":10,"title":"merged one","state":"closed","merged_at":"2026-12-07T15:17:12Z"}]""",
        };

        var result = await _handler.GhPrListAsync(common: new GitHubCommonOptions { JsonFields = "state", Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        result.GetFirstText()!.Should().Contain("\"state\":\"MERGED\"");
    }

    /// <summary>走 search API 时"已合并"的限定词是 is:merged，state:merged 不成立</summary>
    [Fact]
    public async Task PrList_StateMerged_WithSearchFilters_UsesIsMergedQualifier() {
        _api.NextResponse = new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """{"total_count":0,"items":[]}""",
        };

        var result = await _handler.GhPrListAsync(state: "merged", author: "someone", common: new GitHubCommonOptions { Repo = "owner/repo" });

        result.IsError.Should().BeFalse();
        _api.LastPath.Should().Be("search/issues");
        _api.LastQuery["q"].Should().Contain("is:merged");
        _api.LastQuery["q"].Should().NotContain("state:merged");
    }

    /// <summary>pass 压缩不是 limit 截断 — 提示不能出现"limit=2147483647"</summary>
    [Fact]
    public async Task PrChecks_PassCapWithoutLimit_ReportsAllFlagNotPhantomLimit() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = """{"head":{"sha":"abc"}}""" });
        _api.EnqueueResponse(new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """
                {"check_runs":[{"name":"p1","conclusion":"success"},{"name":"p2","conclusion":"success"},
                               {"name":"p3","conclusion":"success"},{"name":"p4","conclusion":"success"},
                               {"name":"p5","conclusion":"success"},{"name":"p6","conclusion":"success"},
                               {"name":"p7","conclusion":"success"},{"name":"f1","conclusion":"failure"}]}
                """,
        });

        var result = await _handler.GhPrChecksAsync("42", common: new GitHubCommonOptions { Repo = "owner/repo" });

        var text = result.GetFirstText()!;
        text.Should().Contain("pass 未列出");
        text.Should().Contain("--all");
        text.Should().NotContain("limit=", "没传 --limit 就不该报 limit");
        text.Should().Contain("f1\tfail");
    }

    /// <summary>真正传了 --limit 时要报具体值</summary>
    [Fact]
    public async Task PrChecks_WithLimit_ReportsActualLimit() {
        _api.EnqueueResponse(new GitHubApiResponse { Success = true, StatusCode = 200, Body = """{"head":{"sha":"abc"}}""" });
        _api.EnqueueResponse(new GitHubApiResponse {
            Success = true,
            StatusCode = 200,
            Body = """
                {"check_runs":[{"name":"f1","conclusion":"failure"},{"name":"f2","conclusion":"failure"},
                                {"name":"f3","conclusion":"failure"},{"name":"f4","conclusion":"failure"}]}
                """,
        });

        var result = await _handler.GhPrChecksAsync("42", limit: 2, common: new GitHubCommonOptions { Repo = "owner/repo" });

        var text = result.GetFirstText()!;
        text.Should().Contain("check 未列出(limit=2)");
    }
}
