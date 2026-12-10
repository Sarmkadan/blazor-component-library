namespace BlazorComponentLibrary.Tests;

using Bunit;
using BlazorComponentLibrary.Components.DataTable;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

/// <summary>
/// bUnit tests for row selection in <see cref="DataTable{TItem}"/>: plain and Shift-click toggling,
/// Shift-click range selection, and the select-all and clear operations.
/// </summary>
public sealed class DataTableSelectionTests : TestContext
{
    private static readonly int[] Items = { 1, 2, 3, 4, 5, 6 };

    /// <summary>
    /// Verifies that a plain click selects the clicked row, then deselects it on a second click,
    /// raising <see cref="DataTable{TItem}.SelectedItemsChanged"/> once per click.
    /// </summary>
    [Fact]
    public void PlainClick_TogglesRowAndRaisesSelectedItemsChangedOnce()
    {
        // Arrange
        var snapshots = new List<HashSet<int>>();
        var cut = RenderTable(snapshots);

        // Act
        ClickRow(cut, 1, shiftKey: false);

        // Assert
        cut.Instance.SelectedItems.Should().BeEquivalentTo(new[] { 2 });
        snapshots.Should().HaveCount(1);
        snapshots[0].Should().BeEquivalentTo(new[] { 2 });

        // Act
        ClickRow(cut, 1, shiftKey: false);

        // Assert
        cut.Instance.SelectedItems.Should().BeEmpty();
        snapshots.Should().HaveCount(2);
    }

    /// <summary>
    /// Verifies that Shift-clicking after an anchor selects every row between the anchor and the
    /// clicked row when the clicked row is below the anchor, with a single callback for the range.
    /// </summary>
    [Fact]
    public void ShiftClick_AfterAnchor_SelectsRangeDownwardWithSingleCallback()
    {
        // Arrange
        var snapshots = new List<HashSet<int>>();
        var cut = RenderTable(snapshots);
        ClickRow(cut, 1, shiftKey: false);

        // Act
        ClickRow(cut, 4, shiftKey: true);

        // Assert
        cut.Instance.SelectedItems.Should().BeEquivalentTo(new[] { 2, 3, 4, 5 });
        snapshots.Should().HaveCount(2);
        snapshots[1].Should().BeEquivalentTo(new[] { 2, 3, 4, 5 });
    }

    /// <summary>
    /// Verifies that Shift-clicking above the anchor selects the contiguous range in the upward
    /// direction, with a single callback for the range.
    /// </summary>
    [Fact]
    public void ShiftClick_AboveAnchor_SelectsRangeUpwardWithSingleCallback()
    {
        // Arrange
        var snapshots = new List<HashSet<int>>();
        var cut = RenderTable(snapshots);
        ClickRow(cut, 3, shiftKey: false);

        // Act
        ClickRow(cut, 0, shiftKey: true);

        // Assert
        cut.Instance.SelectedItems.Should().BeEquivalentTo(new[] { 1, 2, 3, 4 });
        snapshots.Should().HaveCount(2);
        snapshots[1].Should().BeEquivalentTo(new[] { 1, 2, 3, 4 });
    }

    /// <summary>
    /// Verifies that Shift-clicking with no prior anchor behaves as a plain toggle, selecting only
    /// the clicked row and raising <see cref="DataTable{TItem}.SelectedItemsChanged"/> once.
    /// </summary>
    [Fact]
    public void ShiftClick_WithoutAnchor_TogglesOnlyClickedRow()
    {
        // Arrange
        var snapshots = new List<HashSet<int>>();
        var cut = RenderTable(snapshots);

        // Act
        ClickRow(cut, 2, shiftKey: true);

        // Assert
        cut.Instance.SelectedItems.Should().BeEquivalentTo(new[] { 3 });
        snapshots.Should().HaveCount(1);
    }

    /// <summary>
    /// Verifies that SelectAllInViewAsync selects every item in the current view and raises
    /// <see cref="DataTable{TItem}.SelectedItemsChanged"/> once.
    /// </summary>
    [Fact]
    public async Task SelectAllInViewAsync_SelectsAllItemsWithSingleCallback()
    {
        // Arrange
        var snapshots = new List<HashSet<int>>();
        var cut = RenderTable(snapshots);

        // Act
        await cut.InvokeAsync(() => cut.Instance.SelectAllInViewAsync());

        // Assert
        cut.Instance.SelectedItems.Should().BeEquivalentTo(Items);
        snapshots.Should().HaveCount(1);
    }

    /// <summary>
    /// Verifies that ClearSelectionAsync does not raise <see cref="DataTable{TItem}.SelectedItemsChanged"/>
    /// when nothing is selected.
    /// </summary>
    [Fact]
    public async Task ClearSelectionAsync_WhenEmpty_DoesNotRaiseSelectedItemsChanged()
    {
        // Arrange
        var snapshots = new List<HashSet<int>>();
        var cut = RenderTable(snapshots);

        // Act
        await cut.InvokeAsync(() => cut.Instance.ClearSelectionAsync());

        // Assert
        cut.Instance.SelectedItems.Should().BeEmpty();
        snapshots.Should().BeEmpty();
    }

    /// <summary>
    /// Verifies that ClearSelectionAsync empties a non-empty selection and raises
    /// <see cref="DataTable{TItem}.SelectedItemsChanged"/> once.
    /// </summary>
    [Fact]
    public async Task ClearSelectionAsync_WithSelection_ClearsAndRaisesSelectedItemsChangedOnce()
    {
        // Arrange
        var snapshots = new List<HashSet<int>>();
        var cut = RenderTable(snapshots);
        await cut.InvokeAsync(() => cut.Instance.SelectAllInViewAsync());

        // Act
        await cut.InvokeAsync(() => cut.Instance.ClearSelectionAsync());

        // Assert
        cut.Instance.SelectedItems.Should().BeEmpty();
        snapshots.Should().HaveCount(2);
        snapshots[1].Should().BeEmpty();
    }

    /// <summary>
    /// Renders a selection-enabled table over <see cref="Items"/> that records a snapshot of the
    /// selection each time <see cref="DataTable{TItem}.SelectedItemsChanged"/> fires.
    /// </summary>
    /// <param name="snapshots">The list that receives a copy of the selection on every callback.</param>
    /// <returns>The rendered table, with its data already set.</returns>
    private IRenderedComponent<DataTable<int>> RenderTable(List<HashSet<int>> snapshots)
    {
        var cut = RenderComponent<DataTable<int>>(parameters => parameters
            .Add(p => p.EnableSelection, true)
            .Add(p => p.PageSize, 100)
            .Add(p => p.RowTemplate, item => builder =>
            {
                builder.OpenElement(0, "td");
                builder.AddContent(1, item);
                builder.CloseElement();
            })
            .Add(p => p.SelectedItemsChanged, (ISet<int> selected) => snapshots.Add(new HashSet<int>(selected))));

        cut.InvokeAsync(() => cut.Instance.SetData(Items));
        return cut;
    }

    /// <summary>
    /// Clicks the body row at <paramref name="rowIndex"/> with the given Shift key state.
    /// </summary>
    /// <param name="cut">The rendered table.</param>
    /// <param name="rowIndex">The zero-based index of the body row to click.</param>
    /// <param name="shiftKey">Whether the Shift key is held during the click.</param>
    private static void ClickRow(IRenderedComponent<DataTable<int>> cut, int rowIndex, bool shiftKey) =>
        cut.FindAll("tbody tr")[rowIndex].Click(new MouseEventArgs { ShiftKey = shiftKey });
}
