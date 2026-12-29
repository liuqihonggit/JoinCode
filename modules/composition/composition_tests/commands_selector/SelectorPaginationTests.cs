namespace Composition.Tests.Commands;

/// <summary>选择器分页纯函数测试 — 页数、切片区间与 n/p 翻页解析（含首末页夹取与未分页回退）。</summary>
public sealed class SelectorPaginationTests {
    [Fact]
    public void GetPageCount_HandlesPagingAndDisabledPaging() {
        JoinCode.Cli.SelectorPagination.GetPageCount(0, 20).Should().Be(1);
        JoinCode.Cli.SelectorPagination.GetPageCount(20, 20).Should().Be(1);
        JoinCode.Cli.SelectorPagination.GetPageCount(21, 20).Should().Be(2);
        JoinCode.Cli.SelectorPagination.GetPageCount(25, 20).Should().Be(2);
        JoinCode.Cli.SelectorPagination.GetPageCount(25, 10).Should().Be(3);
        JoinCode.Cli.SelectorPagination.GetPageCount(10000, 0).Should().Be(1, "pageSize<=0 表示不分页");
    }

    [Fact]
    public void GetRange_ReturnsPageSliceAndClampsOverflow() {
        JoinCode.Cli.SelectorPagination.GetRange(25, 1, 20).Should().Be(new JoinCode.Cli.SelectorPageRange(0, 20));
        JoinCode.Cli.SelectorPagination.GetRange(25, 2, 20).Should().Be(new JoinCode.Cli.SelectorPageRange(20, 5));
        JoinCode.Cli.SelectorPagination.GetRange(25, 9, 20).Should().Be(new JoinCode.Cli.SelectorPageRange(20, 5), "越界页码夹回最后一页");
        JoinCode.Cli.SelectorPagination.GetRange(25, 0, 20).Should().Be(new JoinCode.Cli.SelectorPageRange(0, 20), "非正页码夹回第一页");
        JoinCode.Cli.SelectorPagination.GetRange(0, 1, 20).Should().Be(new JoinCode.Cli.SelectorPageRange(0, 0));
        JoinCode.Cli.SelectorPagination.GetRange(5, 1, 0).Should().Be(new JoinCode.Cli.SelectorPageRange(0, 5), "未分页时返回全量");
    }

    [Fact]
    public void GetNavigationTarget_ResolvesPageKeysWithinBounds() {
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("n", 1, 3, 20).Should().Be(2);
        JoinCode.Cli.SelectorPagination.GetNavigationTarget(">", 1, 3, 20).Should().Be(2);
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("下一页", 1, 3, 20).Should().Be(2);
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("p", 2, 3, 20).Should().Be(1);
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("<", 2, 3, 20).Should().Be(1);
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("上一页", 2, 3, 20).Should().Be(1);
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("n", 3, 3, 20).Should().Be(3, "末页按 n 停留在末页，由调用方提示已在最后一页");
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("p", 1, 3, 20).Should().Be(1);
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("keyword", 1, 3, 20).Should().BeNull("非翻页键交回搜索过滤");
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("n", 1, 1, 20).Should().BeNull("单页不拦截关键字 n");
        JoinCode.Cli.SelectorPagination.GetNavigationTarget("n", 1, 3, 0).Should().BeNull("未分页不拦截翻页键");
    }
}
