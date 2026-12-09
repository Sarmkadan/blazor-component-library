using BlazorComponentLibrary.Components.DataTable;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Xunit;

/// <summary>
/// Tests for the asynchronous <see cref="DataTable{TItem}.ItemsProvider"/> data source.
/// </summary>
public sealed class DataTableItemsProviderTests : TestContext
{
    private sealed record Row(string Name, int Score);

    private static RenderFragment<Row> RowTemplate => item => builder =>
    {
        builder.OpenElement(0, "td");
        builder.AddContent(1, item.Name);
        builder.CloseElement();
    };

    /// <summary>
    /// Verifies that rendering a provider-backed table requests the first page and renders its rows.
    /// </summary>
    [Fact]
    public void Render_ShouldRequestFirstPageAndRenderReturnedRows()
    {
        // Arrange
        var requests = new List<DataTableItemsRequest>();
        DataTableItemsProvider<Row> provider = request =>
        {
            requests.Add(request);
            return Task.FromResult(new DataTableItemsResult<Row>(new[] { new Row("alpha", 1) }, 7));
        };

        // Act
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, 2)
            .Add(c => c.ItemsProvider, provider));

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("alpha"));
        requests.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new DataTableItemsRequest(0, 2, null, SortDirection.Ascending));
        cut.Instance.TotalCount.Should().Be(7);
    }

    /// <summary>
    /// Verifies that GoToPageAsync requests the window that starts at the page's first row.
    /// </summary>
    [Fact]
    public async Task GoToPageAsync_ShouldRequestWindowOfRequestedPage()
    {
        // Arrange
        var requests = new List<DataTableItemsRequest>();
        DataTableItemsProvider<Row> provider = request =>
        {
            requests.Add(request);
            return Task.FromResult(new DataTableItemsResult<Row>(Array.Empty<Row>(), 10));
        };
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, 2)
            .Add(c => c.ItemsProvider, provider));

        // Act
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(2));

        // Assert
        requests.Last().Should().BeEquivalentTo(new DataTableItemsRequest(4, 2, null, SortDirection.Ascending));
    }

    /// <summary>
    /// Verifies that SortByAsync passes the sort property and direction to the provider and returns to the first page.
    /// </summary>
    [Fact]
    public async Task SortByAsync_ShouldPassSortAndResetToFirstPage()
    {
        // Arrange
        var requests = new List<DataTableItemsRequest>();
        DataTableItemsProvider<Row> provider = request =>
        {
            requests.Add(request);
            return Task.FromResult(new DataTableItemsResult<Row>(Array.Empty<Row>(), 10));
        };
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, 2)
            .Add(c => c.ItemsProvider, provider));
        await cut.InvokeAsync(() => cut.Instance.GoToPageAsync(3));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SortByAsync("Score", SortDirection.Descending));

        // Assert
        requests.Last().Should().BeEquivalentTo(new DataTableItemsRequest(0, 2, "Score", SortDirection.Descending));
    }

    /// <summary>
    /// Verifies that a response superseded by a newer request is discarded instead of overwriting the view.
    /// </summary>
    [Fact]
    public async Task StaleResponse_ShouldBeDiscarded()
    {
        // Arrange
        var pending = new TaskCompletionSource<DataTableItemsResult<Row>>();
        var calls = 0;
        DataTableItemsProvider<Row> provider = _ =>
        {
            calls++;
            return calls == 1
                ? pending.Task
                : Task.FromResult(new DataTableItemsResult<Row>(new[] { new Row("fresh", 2) }, 1));
        };
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.ItemsProvider, provider));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SortByAsync("Name"));
        pending.SetResult(new DataTableItemsResult<Row>(new[] { new Row("stale", 1) }, 1));

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("fresh"));
        cut.Markup.Should().NotContain("stale");
    }

    /// <summary>
    /// Verifies that paging without an ItemsProvider fails, since there is no remote source to page.
    /// </summary>
    [Fact]
    public void GoToPageAsync_WithoutItemsProvider_ShouldThrowInvalidOperationException()
    {
        // Arrange
        var table = new DataTable<Row>();

        // Act
        Func<Task> act = () => table.GoToPageAsync(1);

        // Assert
        act.Should().ThrowAsync<InvalidOperationException>();
    }

    /// <summary>
    /// Verifies that a table without an ItemsProvider still renders rows supplied through SetData.
    /// </summary>
    [Fact]
    public void SetData_WithoutItemsProvider_ShouldRenderLocalRows()
    {
        // Arrange
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate));

        // Act
        cut.InvokeAsync(() => cut.Instance.SetData(new[] { new Row("local", 3) }));

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("local"));
        cut.Instance.TotalCount.Should().BeNull();
    }
}
