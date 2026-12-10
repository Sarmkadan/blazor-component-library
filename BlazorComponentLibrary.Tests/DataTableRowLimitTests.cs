using BlazorComponentLibrary.Components.DataTable;
using BlazorComponentLibrary.Exceptions;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Xunit;

/// <summary>
/// Tests for the <see cref="DataTable{TItem}.MaxRows"/> limit and the automatic virtualization switch
/// controlled by <see cref="DataTable{TItem}.VirtualizationThreshold"/>.
/// </summary>
public sealed class DataTableRowLimitTests : TestContext
{
    private sealed record Row(string Name, int Score);

    private static RenderFragment<Row> RowTemplate => item => builder =>
    {
        builder.OpenElement(0, "td");
        builder.AddContent(1, item.Name);
        builder.CloseElement();
    };

    private static List<Row> Rows(int count, string prefix = "row") =>
        Enumerable.Range(0, count).Select(i => new Row($"{prefix}-{i}", i)).ToList();

    /// <summary>
    /// Verifies that SetData rejects more than MaxRows items and keeps the previously set data on screen.
    /// </summary>
    [Fact]
    public async Task SetData_AboveMaxRows_ThrowsAndKeepsPreviousData()
    {
        // Arrange
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.MaxRows, 3));
        await cut.InvokeAsync(() => cut.Instance.SetData(Rows(2, "old")));

        // Act
        var act = () => cut.InvokeAsync(() => cut.Instance.SetData(Rows(4, "new")));

        // Assert
        await act.Should().ThrowAsync<DataTableException>();
        cut.Markup.Should().Contain("old-0").And.Contain("old-1");
        cut.Markup.Should().NotContain("new-0");
    }

    /// <summary>
    /// Verifies that SetData accepts exactly MaxRows items and renders all of them.
    /// </summary>
    [Fact]
    public async Task SetData_ExactlyMaxRows_IsAccepted()
    {
        // Arrange
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.MaxRows, 3));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SetData(Rows(3)));

        // Assert
        cut.FindComponents<DataTableRow<Row>>().Should().HaveCount(3);
    }

    /// <summary>
    /// Verifies that a MaxRows value of zero or less is rejected by the property setter.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void MaxRows_ZeroOrNegative_ThrowsArgumentOutOfRangeException(int value)
    {
        // Arrange
        var cut = RenderComponent<DataTable<Row>>();

        // Act
        var act = () => cut.Instance.MaxRows = value;

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Verifies that a negative VirtualizationThreshold is rejected by the property setter.
    /// </summary>
    [Fact]
    public void VirtualizationThreshold_Negative_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var cut = RenderComponent<DataTable<Row>>();

        // Act
        var act = () => cut.Instance.VirtualizationThreshold = -1;

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Verifies that a VirtualizationThreshold of zero is accepted by the property setter.
    /// </summary>
    [Fact]
    public void VirtualizationThreshold_Zero_IsAccepted()
    {
        // Arrange
        var cut = RenderComponent<DataTable<Row>>();

        // Act
        cut.Instance.VirtualizationThreshold = 0;

        // Assert
        cut.Instance.VirtualizationThreshold.Should().Be(0);
    }

    /// <summary>
    /// Verifies that Refresh re-checks a live source and throws once it has grown past MaxRows.
    /// </summary>
    [Fact]
    public async Task Refresh_LiveSourceGrownPastMaxRows_Throws()
    {
        // Arrange
        var source = Rows(3);
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.MaxRows, 3));
        await cut.InvokeAsync(() => cut.Instance.SetData(source));
        source.Add(new Row("extra", 99));

        // Act
        var act = () => cut.InvokeAsync(() => cut.Instance.Refresh());

        // Assert
        await act.Should().ThrowAsync<DataTableException>();
    }

    /// <summary>
    /// Verifies that lowering MaxRows below the bound row count throws from OnParametersSet on re-render.
    /// </summary>
    [Fact]
    public async Task SetParametersAndRender_LoweredMaxRowsBelowRowCount_Throws()
    {
        // Arrange
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.MaxRows, 5));
        await cut.InvokeAsync(() => cut.Instance.SetData(Rows(4)));

        // Act
        var act = () => cut.SetParametersAndRender(parameters => parameters.Add(c => c.MaxRows, 3));

        // Assert
        act.Should().Throw<DataTableException>();
    }

    /// <summary>
    /// Verifies that a page at or below VirtualizationThreshold renders exactly PageSize rows without Virtualize.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(500)]
    public async Task Render_PageSizeNotAboveThreshold_RendersPageSizeRowsWithoutVirtualize(int pageSize)
    {
        // Arrange
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, pageSize)
            .Add(c => c.VirtualizationThreshold, 500));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SetData(Rows(600)));

        // Assert
        cut.FindComponents<Virtualize<Row>>().Should().BeEmpty();
        cut.FindComponents<DataTableRow<Row>>().Should().HaveCount(pageSize);
    }

    /// <summary>
    /// Verifies that a page larger than VirtualizationThreshold, with more rows than the threshold, renders through Virtualize.
    /// </summary>
    [Fact]
    public async Task Render_PageSizeAndRowCountAboveThreshold_RendersThroughVirtualize()
    {
        // Arrange
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, 600)
            .Add(c => c.VirtualizationThreshold, 500)
            .Add(c => c.EnableVirtualization, false));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SetData(Rows(600)));

        // Assert
        cut.FindComponent<Virtualize<Row>>();
    }

    /// <summary>
    /// Verifies that EnableVirtualization hands every row to Virtualize regardless of PageSize.
    /// </summary>
    [Fact]
    public async Task Render_EnableVirtualization_ExposesAllRowsToVirtualize()
    {
        // Arrange
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.PageSize, 2)
            .Add(c => c.EnableVirtualization, true));

        // Act
        await cut.InvokeAsync(() => cut.Instance.SetData(Rows(10)));

        // Assert
        cut.FindComponent<Virtualize<Row>>().Instance.Items.Should().HaveCount(10);
    }

    /// <summary>
    /// Records the current behaviour of SetData when ItemsProvider is set: MaxRows is still enforced, because
    /// validation runs before the provider check. This contradicts the ItemsProvider doc comment, which says
    /// MaxRows does not apply to provider results. The test pins the implementation; if the doc comment is
    /// the intended contract, this test should be inverted together with the production code.
    /// </summary>
    [Fact]
    public async Task SetData_WithItemsProvider_StillEnforcesMaxRows_ContradictsItemsProviderDocs()
    {
        // Arrange
        DataTableItemsProvider<Row> provider = _ =>
            Task.FromResult(new DataTableItemsResult<Row>(Array.Empty<Row>(), 0));
        var cut = RenderComponent<DataTable<Row>>(parameters => parameters
            .Add(c => c.RowTemplate, RowTemplate)
            .Add(c => c.MaxRows, 3)
            .Add(c => c.ItemsProvider, provider));

        // Act
        var act = () => cut.InvokeAsync(() => cut.Instance.SetData(Rows(4)));

        // Assert
        await act.Should().ThrowAsync<DataTableException>();
    }
}
