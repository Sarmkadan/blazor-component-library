namespace BlazorComponentLibrary.Components.Pagination;

using Microsoft.AspNetCore.Components;

/// <summary>
/// A pagination component that displays page numbers with ellipsis logic and supports keyboard navigation.
/// </summary>
public sealed partial class Pagination : LibraryComponentBase
{
    /// <summary>
    /// Smallest layout the window algorithm can produce: first page, last page, the current page, and two ellipses.
    /// </summary>
    private const int MinimumPageEntries = 5;

    private int _currentPage = 1;

    /// <summary>
    /// Gets or sets the current page number (1-based). Values outside 1 to <see cref="TotalPages"/> are clamped
    /// for display and navigation; the parameter value itself is never modified by the component.
    /// </summary>
    [Parameter]
    public int CurrentPage { get; set; } = 1;

    /// <summary>
    /// Gets or sets the total number of pages. Values below 1 are treated as 1, and the control is hidden when
    /// the effective count is 1.
    /// </summary>
    [Parameter]
    public int TotalPages { get; set; } = 1;

    /// <summary>
    /// Gets or sets the number of sibling pages to show on each side of the current page. Negative values are
    /// treated as 0. The window is reduced when needed so the page entries fit within <see cref="MaxVisiblePages"/>.
    /// Defaults to 1.
    /// </summary>
    [Parameter]
    public int SiblingCount { get; set; } = 1;

    /// <summary>
    /// Gets or sets the maximum number of page entries (page numbers and ellipses) rendered between the
    /// previous and next buttons. Values below 5 behave as 5, the smallest layout that still shows the first
    /// and last pages, the current page, and two ellipses. Defaults to 7.
    /// </summary>
    [Parameter]
    public int MaxVisiblePages { get; set; } = 7;


    /// <summary>
    /// Gets or sets the inline style for the pagination container.
    /// </summary>
    [Parameter]
    public string? Style { get; set; }

    /// <summary>
    /// Event callback that fires when the page changes.
    /// </summary>
    [Parameter]
    public EventCallback<int> CurrentPageChanged { get; set; }

    internal IEnumerable<PageItem> PageItems =>
        CreatePageItems(_currentPage, TotalPages, MaxVisiblePages, SiblingCount);

    private bool ShowFirstPage => TotalPages > Math.Max(MaxVisiblePages, MinimumPageEntries);
    private bool ShowLastPage => TotalPages > Math.Max(MaxVisiblePages, MinimumPageEntries);

    /// <summary>
    /// Builds the page entries for a pager. The current page is clamped to the valid range first. Pages are
    /// shown in full when they fit in <paramref name="maxVisiblePages"/>; otherwise a window of
    /// <c>2 * siblingCount + 3</c> entries around the current page is shown, anchored to the start or end
    /// when the current page is near an edge so the width stays constant. Gaps are never a single page, so
    /// an ellipsis always hides at least two pages.
    /// </summary>
    internal static IReadOnlyList<PageItem> CreatePageItems(int currentPage, int totalPages, int maxVisiblePages, int siblingCount)
    {
        int lastPage = Math.Max(1, totalPages);
        int page = Math.Clamp(currentPage, 1, lastPage);
        int maxEntries = Math.Max(maxVisiblePages, MinimumPageEntries);
        var items = new List<PageItem>();

        if (lastPage <= maxEntries)
        {
            for (int i = 1; i <= lastPage; i++)
            {
                items.Add(new PageItem(i, PageItemType.Page));
            }

            return items;
        }

        // First page, last page, and two ellipses use four entries; the rest is split between sibling pages
        // on both sides of the current page, so 2 * siblings + 3 page entries fit in the window.
        int siblings = Math.Min(Math.Max(0, siblingCount), (maxEntries - MinimumPageEntries) / 2);
        int windowStart;
        int windowEnd;

        if (page <= siblings + 3)
        {
            // Near the start: keep the window anchored at page 2 so the width does not shrink.
            windowStart = 2;
            windowEnd = 2 * siblings + 3;
        }
        else if (page >= lastPage - siblings - 2)
        {
            // Near the end: keep the window anchored at the page before the last one.
            windowStart = lastPage - 2 * siblings - 2;
            windowEnd = lastPage - 1;
        }
        else
        {
            windowStart = page - siblings;
            windowEnd = page + siblings;
        }

        items.Add(new PageItem(1, PageItemType.Page));

        if (windowStart > 2)
        {
            items.Add(new PageItem(0, PageItemType.Ellipsis));
        }

        for (int i = windowStart; i <= windowEnd; i++)
        {
            items.Add(new PageItem(i, PageItemType.Page));
        }

        if (windowEnd < lastPage - 1)
        {
            items.Add(new PageItem(0, PageItemType.Ellipsis));
        }

        items.Add(new PageItem(lastPage, PageItemType.Page));

        return items;
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        base.OnParametersSet();
        _currentPage = Math.Clamp(CurrentPage, 1, Math.Max(1, TotalPages));
    }

    private async Task NavigateToPage(int pageNumber)
    {
        int effectiveTotalPages = Math.Max(1, TotalPages);

        if (pageNumber >= 1 && pageNumber <= effectiveTotalPages && pageNumber != _currentPage)
        {
            _currentPage = pageNumber;
            await CurrentPageChanged.InvokeAsync(pageNumber);
        }
    }

    internal record PageItem(int Number, PageItemType Type);
    internal enum PageItemType { Page, Ellipsis }
}
