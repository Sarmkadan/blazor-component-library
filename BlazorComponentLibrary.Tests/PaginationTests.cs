using Bunit;
using Microsoft.AspNetCore.Components;
using Xunit;
using BlazorComponentLibrary.Components.Pagination;

namespace BlazorComponentLibrary.Tests;

/// <summary>
/// Rendering tests for the <see cref="Pagination"/> component: current-page clamping, entry limits, and navigation.
/// </summary>
public sealed class PaginationTests : TestContext
{
    /// <summary>
    /// Verifies that a current page above the total marks the clamped last page as the active page.
    /// </summary>
    [Fact]
    public void Render_CurrentPageAboveTotal_MarksLastPageAsCurrent()
    {
        // Arrange
        // Act
        var cut = RenderComponent<Pagination>(parameters => parameters
            .Add(p => p.CurrentPage, 99)
            .Add(p => p.TotalPages, 10));

        // Assert
        var current = cut.FindAll("[aria-current='page']");
        Assert.Single(current);
        Assert.Equal("10", current[0].TextContent.Trim());
    }

    /// <summary>
    /// Verifies that a current page below one marks the clamped first page as the active page.
    /// </summary>
    [Fact]
    public void Render_CurrentPageBelowOne_MarksFirstPageAsCurrent()
    {
        // Arrange
        // Act
        var cut = RenderComponent<Pagination>(parameters => parameters
            .Add(p => p.CurrentPage, 0)
            .Add(p => p.TotalPages, 5));

        // Assert
        var current = cut.FindAll("[aria-current='page']");
        Assert.Single(current);
        Assert.Equal("1", current[0].TextContent.Trim());
    }

    /// <summary>
    /// Verifies that the rendered page entries never exceed MaxVisiblePages for any current page.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(25)]
    [InlineData(50)]
    public void Render_ManyPages_NeverRendersMoreEntriesThanMaxVisiblePages(int currentPage)
    {
        // Arrange
        const int maxVisiblePages = 7;

        // Act
        var cut = RenderComponent<Pagination>(parameters => parameters
            .Add(p => p.CurrentPage, currentPage)
            .Add(p => p.TotalPages, 50)
            .Add(p => p.SiblingCount, 5)
            .Add(p => p.MaxVisiblePages, maxVisiblePages));

        // Assert
        var pageButtons = cut.FindAll("button[aria-label^='Go to page ']").Count;
        var ellipses = cut.FindAll(".bcl-pagination__item--ellipsis").Count;
        Assert.True(pageButtons + ellipses <= maxVisiblePages,
            $"Rendered {pageButtons} pages and {ellipses} ellipses for MaxVisiblePages={maxVisiblePages}.");
    }

    /// <summary>
    /// Verifies that the previous button is rendered and disabled on the first page.
    /// </summary>
    [Fact]
    public void Render_FirstPage_PreviousButtonIsRenderedAndDisabled()
    {
        // Arrange
        // Act
        var cut = RenderComponent<Pagination>(parameters => parameters
            .Add(p => p.CurrentPage, 1)
            .Add(p => p.TotalPages, 5));

        // Assert
        var previous = cut.Find("button[aria-label='Go to previous page']");
        Assert.True(previous.HasAttribute("disabled"));
    }

    /// <summary>
    /// Verifies that the next button is rendered and disabled on the last page.
    /// </summary>
    [Fact]
    public void Render_LastPage_NextButtonIsRenderedAndDisabled()
    {
        // Arrange
        // Act
        var cut = RenderComponent<Pagination>(parameters => parameters
            .Add(p => p.CurrentPage, 5)
            .Add(p => p.TotalPages, 5));

        // Assert
        var next = cut.Find("button[aria-label='Go to next page']");
        Assert.True(next.HasAttribute("disabled"));
    }

    /// <summary>
    /// Verifies that clicking next from an out-of-range current page raises CurrentPageChanged with the clamped page plus one.
    /// </summary>
    [Fact]
    public void Click_NextFromOutOfRangePage_RaisesCurrentPageChangedWithClampedPlusOne()
    {
        // Arrange
        int? received = null;
        var cut = RenderComponent<Pagination>(parameters => parameters
            .Add(p => p.CurrentPage, 0)
            .Add(p => p.TotalPages, 5)
            .Add(p => p.CurrentPageChanged, EventCallback.Factory.Create<int>(this, value => received = value)));

        // Act
        cut.Find("button[aria-label='Go to next page']").Click();

        // Assert
        Assert.Equal(2, received);
    }
}
