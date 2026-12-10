using BlazorComponentLibrary.Components.Pagination;
using FluentAssertions;
using Xunit;

/// <summary>
/// Tests for the Pagination component's page item generation logic.
/// </summary>
public class PaginationLogicTests
{
    /// <summary>
    /// Verifies that a single-page result contains exactly that page.
    /// </summary>
    [Fact]
    public void PageItems_WithSinglePage_ShouldContainOnlyFirstPage()
    {
        var items = Pagination.CreatePageItems(currentPage: 1, totalPages: 1, maxVisiblePages: 7, siblingCount: 1);

        items.Should().Equal(
            new Pagination.PageItem(1, Pagination.PageItemType.Page));
    }

    /// <summary>
    /// Verifies that small page counts are displayed sequentially without ellipses.
    /// </summary>
    [Fact]
    public void PageItems_WithSmallPageCount_ShouldContainSequentialPagesWithoutEllipsis()
    {
        var items = Pagination.CreatePageItems(currentPage: 3, totalPages: 5, maxVisiblePages: 7, siblingCount: 1);

        items.Should().Equal(
            Page(1),
            Page(2),
            Page(3),
            Page(4),
            Page(5));
    }

    /// <summary>
    /// Verifies that a middle current page has ellipses on both sides.
    /// </summary>
    [Fact]
    public void PageItems_WithCurrentPageInMiddle_ShouldContainBothEllipses()
    {
        var items = Pagination.CreatePageItems(currentPage: 5, totalPages: 10, maxVisiblePages: 7, siblingCount: 1);

        items.Should().Equal(
            Page(1),
            Ellipsis(),
            Page(4),
            Page(5),
            Page(6),
            Ellipsis(),
            Page(10));
    }

    /// <summary>
    /// Verifies that a current page near the start keeps the full-width window anchored at the start.
    /// </summary>
    [Fact]
    public void PageItems_WithCurrentPageNearStart_ShouldAnchorWindowAtStart()
    {
        var items = Pagination.CreatePageItems(currentPage: 2, totalPages: 10, maxVisiblePages: 7, siblingCount: 1);

        items.Should().Equal(
            Page(1),
            Page(2),
            Page(3),
            Page(4),
            Page(5),
            Ellipsis(),
            Page(10));
    }

    /// <summary>
    /// Verifies that the final current page keeps the full-width window anchored at the end.
    /// </summary>
    [Fact]
    public void PageItems_WithCurrentPageAtEnd_ShouldAnchorWindowAtEnd()
    {
        var items = Pagination.CreatePageItems(currentPage: 10, totalPages: 10, maxVisiblePages: 7, siblingCount: 1);

        items.Should().Equal(
            Page(1),
            Ellipsis(),
            Page(6),
            Page(7),
            Page(8),
            Page(9),
            Page(10));
    }

    /// <summary>
    /// Verifies that the first and last page numbers are retained for every current page.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(15)]
    public void PageItems_WithManyPages_ShouldAlwaysContainFirstAndLastPages(int currentPage)
    {
        var items = Pagination.CreatePageItems(currentPage, totalPages: 15, maxVisiblePages: 7, siblingCount: 1);

        var pageNumbers = items
            .Where(item => item.Type == Pagination.PageItemType.Page)
            .Select(item => item.Number);

        pageNumbers.Should().Contain(1).And.Contain(15);
    }

    /// <summary>
    /// Verifies that increasing the sibling count widens the range around the current page when it fits.
    /// </summary>
    [Fact]
    public void PageItems_WithLargerSiblingCount_ShouldWidenMiddleRange()
    {
        var items = Pagination.CreatePageItems(currentPage: 10, totalPages: 20, maxVisiblePages: 11, siblingCount: 3);

        items.Should().Equal(
            Page(1),
            Ellipsis(),
            Page(7),
            Page(8),
            Page(9),
            Page(10),
            Page(11),
            Page(12),
            Page(13),
            Ellipsis(),
            Page(20));
    }

    /// <summary>
    /// Verifies that a sibling count too large for MaxVisiblePages is reduced so the entries fit the limit.
    /// </summary>
    [Fact]
    public void PageItems_WithSiblingCountExceedingMaxVisiblePages_ShouldCapEntriesToMaxVisiblePages()
    {
        var items = Pagination.CreatePageItems(currentPage: 5, totalPages: 20, maxVisiblePages: 7, siblingCount: 5);

        items.Should().HaveCount(7);
        items.Should().Equal(
            Page(1),
            Ellipsis(),
            Page(4),
            Page(5),
            Page(6),
            Ellipsis(),
            Page(20));
    }

    /// <summary>
    /// Verifies that a negative sibling count is treated as zero.
    /// </summary>
    [Fact]
    public void PageItems_WithNegativeSiblingCount_ShouldBehaveAsZero()
    {
        var items = Pagination.CreatePageItems(currentPage: 5, totalPages: 10, maxVisiblePages: 7, siblingCount: -3);

        items.Should().Equal(
            Page(1),
            Ellipsis(),
            Page(5),
            Ellipsis(),
            Page(10));
    }

    /// <summary>
    /// Verifies that an out-of-range current page is clamped to the nearest valid page.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-4, 1)]
    [InlineData(99, 10)]
    public void PageItems_WithOutOfRangeCurrentPage_ShouldClampWindowToValidPage(int currentPage, int expectedPage)
    {
        var clamped = Pagination.CreatePageItems(currentPage, totalPages: 10, maxVisiblePages: 7, siblingCount: 1);
        var expected = Pagination.CreatePageItems(expectedPage, totalPages: 10, maxVisiblePages: 7, siblingCount: 1);

        clamped.Should().Equal(expected);
    }

    /// <summary>
    /// Verifies for a grid of inputs that the entry count stays within the limit, the clamped current page is
    /// shown exactly once, and every ellipsis hides at least two pages (a single hidden page is shown instead).
    /// </summary>
    [Fact]
    public void PageItems_AcrossInputGrid_ShouldRespectLimitAndNeverHideSinglePage()
    {
        for (int totalPages = 1; totalPages <= 40; totalPages++)
        {
            for (int currentPage = -2; currentPage <= totalPages + 2; currentPage++)
            {
                for (int maxVisible = 5; maxVisible <= 11; maxVisible++)
                {
                    for (int siblings = -1; siblings <= 5; siblings++)
                    {
                        var items = Pagination.CreatePageItems(currentPage, totalPages, maxVisible, siblings);
                        var clamped = Math.Clamp(currentPage, 1, totalPages);

                        items.Count.Should().BeLessThanOrEqualTo(maxVisible, "T={0} C={1} M={2} S={3}", totalPages, currentPage, maxVisible, siblings);
                        items.Count(item => item.Type == Pagination.PageItemType.Page && item.Number == clamped)
                            .Should().Be(1, "T={0} C={1} M={2} S={3}", totalPages, currentPage, maxVisible, siblings);

                        for (int i = 1; i < items.Count - 1; i++)
                        {
                            if (items[i].Type != Pagination.PageItemType.Ellipsis)
                            {
                                continue;
                            }

                            int hidden = items[i + 1].Number - items[i - 1].Number - 1;
                            hidden.Should().BeGreaterThanOrEqualTo(2, "T={0} C={1} M={2} S={3}", totalPages, currentPage, maxVisible, siblings);
                        }
                    }
                }
            }
        }
    }

    private static Pagination.PageItem Page(int number) =>
        new(number, Pagination.PageItemType.Page);

    private static Pagination.PageItem Ellipsis() =>
        new(0, Pagination.PageItemType.Ellipsis);
}
