using BlazorComponentLibrary.Components.DataTable;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Xunit;

/// <summary>
/// Tests for paging the rows supplied through <see cref="DataTable{TItem}.SetData"/>, without an <see cref="DataTable{TItem}.ItemsProvider"/>.
/// </summary>
public sealed class DataTableLocalPagingTests : TestContext
{
    private sealed record Row(string Name, int Score);

    private static RenderFragment<Row> RowTemplate => item => builder =>
    {
        builder.OpenElement(0, "td");
        builder.AddContent(1, item.Name);
        builder.CloseElement();
    };

    private static List<Row> CreateRows(int count) =>
        Enumerable.Range(1, count).Select(i => new Row($"Row {i:00}", i)).ToList();

    private static IReadOnlyList<string> RenderedNames(IRenderedComponent<DataTable<Row>> cut) =>
        cut.FindAll("td").Select(td => td.TextContent.Trim()).ToList();

    private static IReadOnlyList<string> NamesFrom(int first, int last) =>
        Enumerable.Range(first, last - first + 1).Select(i => $"Row {i:00}").ToList();

    private IRenderedComponent<DataTable<Row>> RenderTable(int pageSize = 10) =>
        RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, pageSize));

    /// <summary>
    /// Verifies that moving to page 2 of 25 rows with a page size of 10 renders rows 11 to 20.
    /// </summary>
    [Fact]
    public async Task GoToPageAsync_SecondPageOf25Rows_RendersRows11To20()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));

        // Act
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(1));

        // Assert
        cut.Instance.PageIndex.Should().Be(1);
        RenderedNames(cut).Should().Equal(NamesFrom(11, 20));
    }

    /// <summary>
    /// Verifies that the last page of 25 rows with a page size of 10 renders only the 5 remaining rows.
    /// </summary>
    [Fact]
    public async Task GoToPageAsync_LastPage_RendersPartialPage()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));

        // Act
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(2));

        // Assert
        RenderedNames(cut).Should().Equal(NamesFrom(21, 25));
    }

    /// <summary>
    /// Verifies that a page index past the last page is clamped to the last page.
    /// </summary>
    [Fact]
    public async Task GoToPageAsync_PastLastPage_ClampsToLastPage()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));

        // Act
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(99));

        // Assert
        cut.Instance.PageIndex.Should().Be(2);
        RenderedNames(cut).Should().Equal(NamesFrom(21, 25));
    }

    /// <summary>
    /// Verifies that SetData with fewer rows moves a page that no longer exists back to the last page.
    /// </summary>
    [Fact]
    public async Task SetData_ShrinkingData_ClampsPageToLastPage()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(2));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(12)));

        // Assert
        cut.Instance.PageIndex.Should().Be(1);
        RenderedNames(cut).Should().Equal(NamesFrom(11, 12));
    }

    /// <summary>
    /// Verifies that raising PageSize so the page count drops clamps the current page to the new last page.
    /// </summary>
    [Fact]
    public async Task PageSizeIncrease_ClampsPageToLastPage()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(2));

        // Act
        cut.SetParametersAndRender(parameters => parameters.Add(c => c.PageSize, 25));

        // Assert
        cut.Instance.PageIndex.Should().Be(0);
        cut.Instance.PageCount.Should().Be(1);
        RenderedNames(cut).Should().Equal(NamesFrom(1, 25));
    }

    /// <summary>
    /// Verifies that SortBy returns the table to the first page.
    /// </summary>
    [Fact]
    public async Task SortBy_ResetsToFirstPage()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(1));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SortBy(r => r.Name, SortDirection.Descending));

        // Assert
        cut.Instance.PageIndex.Should().Be(0);
        RenderedNames(cut).Should().Equal(NamesFrom(16, 25).Reverse());
    }

    /// <summary>
    /// Verifies that ClearSort returns the table to the first page.
    /// </summary>
    [Fact]
    public async Task ClearSort_ResetsToFirstPage()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(2));

        // Act
        await cut.InvokeAsync(() => cut.Instance.ClearSort());

        // Assert
        cut.Instance.PageIndex.Should().Be(0);
        RenderedNames(cut).Should().Equal(NamesFrom(1, 10));
    }

    /// <summary>
    /// Verifies that PageCount rounds the row count up to whole pages and that TotalCount reports the local row count.
    /// </summary>
    [Fact]
    public async Task PageCountAndTotalCount_ReportLocalRowCount()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);

        // Act
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));

        // Assert
        cut.Instance.PageCount.Should().Be(3);
        cut.Instance.TotalCount.Should().Be(25);
    }

    /// <summary>
    /// Verifies that a table with no data reports zero pages and zero rows rather than null.
    /// </summary>
    [Fact]
    public void PageCountAndTotalCount_WithoutData_AreZero()
    {
        // Arrange
        var cut = RenderTable(pageSize: 10);

        // Act
        var pageCount = cut.Instance.PageCount;
        var totalCount = cut.Instance.TotalCount;

        // Assert
        pageCount.Should().Be(0);
        totalCount.Should().Be(0);
    }

    /// <summary>
    /// Verifies that PageIndexChanged is raised with the new page index when the page changes.
    /// </summary>
    [Fact]
    public async Task PageIndexChanged_RaisedWithNewIndexWhenPageChanges()
    {
        // Arrange
        var raised = new List<int>();
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, 10)
            .Add(c => c.PageIndexChanged, (int index) => raised.Add(index)));
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));

        // Act
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(1));

        // Assert
        raised.Should().Equal(1);
    }

    /// <summary>
    /// Verifies that PageIndexChanged is not raised when GoToPageAsync targets the page already shown.
    /// </summary>
    [Fact]
    public async Task PageIndexChanged_NotRaisedWhenPageUnchanged()
    {
        // Arrange
        var raised = new List<int>();
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, 10)
            .Add(c => c.PageIndexChanged, (int index) => raised.Add(index)));
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));

        // Act
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(0));

        // Assert
        raised.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that PageIndexChanged is raised when a shrinking SetData clamps the current page.
    /// </summary>
    [Fact]
    public async Task PageIndexChanged_RaisedWhenSetDataClampsPage()
    {
        // Arrange
        var raised = new List<int>();
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, 10)
            .Add(c => c.PageIndexChanged, (int index) => raised.Add(index)));
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(25)));
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(2));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SetData(CreateRows(12)));

        // Assert
        raised.Should().Equal(2, 1);
    }

    /// <summary>
    /// Verifies that setting PageSize to zero throws, since a page must hold at least one row.
    /// </summary>
    [Fact]
    public void PageSize_Zero_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var table = new DataTable<Row>();

        // Act
        Action act = () => table.PageSize = 0;

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Verifies that GoToPageAsync rejects a negative page index.
    /// </summary>
    [Fact]
    public void GoToPageAsync_NegativeIndex_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var table = new DataTable<Row>();

        // Act
        Func<Task> act = () => table.GoToPageAsync(-1);

        // Assert
        act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }
}
