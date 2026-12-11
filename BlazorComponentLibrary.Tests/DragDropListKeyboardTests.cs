namespace BlazorComponentLibrary.Tests;

using Bunit;
using BlazorComponentLibrary.Components.DragDropList;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Xunit;

/// <summary>
/// bUnit tests for keyboard reordering in <see cref="DragDropList{TItem}"/>: grab, move, drop,
/// cancel, the disabled state, and the polite live-region announcements.
/// </summary>
public sealed class DragDropListKeyboardTests : TestContext
{
    /// <summary>
    /// Verifies that Space grabs the focused row, ArrowDown moves it one position, and
    /// <see cref="DragDropList{TItem}.ItemsChanged"/> receives the new order.
    /// </summary>
    [Fact]
    public void SpaceThenArrowDown_MovesItemAndRaisesItemsChanged()
    {
        // Arrange
        IList<string>? changed = null;
        var cut = RenderList(new List<string> { "A", "B", "C" }, onChanged: list => changed = list);

        // Act
        cut.FindAll("li")[0].KeyDown(" ");
        cut.FindAll("li")[0].KeyDown("ArrowDown");

        // Assert
        Assert.Equal(new[] { "B", "A", "C" }, changed);
        Assert.Equal(new[] { "B", "A", "C" }, ItemTexts(cut));
    }

    /// <summary>
    /// Verifies that ArrowUp on the first grabbed row does not move it, does not raise
    /// <see cref="DragDropList{TItem}.ItemsChanged"/>, and leaves the row grabbed.
    /// </summary>
    [Fact]
    public void ArrowUpOnFirstItem_IsNoOp()
    {
        // Arrange
        var raised = 0;
        var cut = RenderList(new List<string> { "A", "B", "C" }, onChanged: _ => raised++);

        // Act
        cut.FindAll("li")[0].KeyDown("Enter");
        cut.FindAll("li")[0].KeyDown("ArrowUp");

        // Assert
        Assert.Equal(0, raised);
        Assert.Equal(new[] { "A", "B", "C" }, ItemTexts(cut));
        Assert.Contains("bcl-dnd-item--grabbed", cut.FindAll("li")[0].ClassName);
    }

    /// <summary>
    /// Verifies that Escape after several moves restores the order captured when the row was grabbed,
    /// and that <see cref="DragDropList{TItem}.ItemsChanged"/> receives the restored order.
    /// </summary>
    [Fact]
    public void Escape_RestoresOriginalOrderAndRaisesItemsChanged()
    {
        // Arrange
        IList<string>? changed = null;
        var cut = RenderList(new List<string> { "A", "B", "C" }, onChanged: list => changed = list);
        cut.FindAll("li")[0].KeyDown(" ");
        cut.FindAll("li")[1].KeyDown("ArrowDown");
        cut.FindAll("li")[2].KeyDown("ArrowDown");
        Assert.Equal(new[] { "B", "C", "A" }, changed);

        // Act
        cut.FindAll("li")[2].KeyDown("Escape");

        // Assert
        Assert.Equal(new[] { "A", "B", "C" }, changed);
        Assert.Equal(new[] { "A", "B", "C" }, ItemTexts(cut));
        Assert.DoesNotContain("bcl-dnd-item--grabbed", cut.Markup);
    }

    /// <summary>
    /// Verifies that Space and ArrowDown do nothing when <see cref="DragDropList{TItem}.Enabled"/> is false:
    /// the order is unchanged, no callback fires, and no row is grabbed.
    /// </summary>
    [Fact]
    public void KeysWhenDisabled_DoNothing()
    {
        // Arrange
        var raised = 0;
        var cut = RenderList(new List<string> { "A", "B", "C" }, onChanged: _ => raised++, enabled: false);

        // Act
        cut.FindAll("li")[0].KeyDown(" ");
        cut.FindAll("li")[0].KeyDown("ArrowDown");

        // Assert
        Assert.Equal(0, raised);
        Assert.Equal(new[] { "A", "B", "C" }, ItemTexts(cut));
        Assert.DoesNotContain("bcl-dnd-item--grabbed", cut.Markup);
    }

    /// <summary>
    /// Verifies that the live region announces the grab, each move, and the drop with 1-based positions.
    /// </summary>
    [Fact]
    public void LiveRegion_AnnouncesGrabMoveAndDrop()
    {
        // Arrange
        var cut = RenderList(new List<string> { "A", "B", "C", "D", "E" }, onChanged: _ => { });
        var live = cut.Find(".bcl-dnd-live");

        // Act & Assert
        cut.FindAll("li")[0].KeyDown(" ");
        Assert.Contains("grabbed at position 1 of 5", cut.Find(".bcl-dnd-live").TextContent);

        cut.FindAll("li")[0].KeyDown("ArrowDown");
        Assert.Contains("Item moved to position 2 of 5", cut.Find(".bcl-dnd-live").TextContent);

        cut.FindAll("li")[1].KeyDown("ArrowDown");
        Assert.Contains("Item moved to position 3 of 5", cut.Find(".bcl-dnd-live").TextContent);

        cut.FindAll("li")[2].KeyDown(" ");
        Assert.Contains("dropped at position 3 of 5", cut.Find(".bcl-dnd-live").TextContent);
        Assert.Equal("polite", live.GetAttribute("aria-live"));
    }

    private static IEnumerable<string> ItemTexts(IRenderedComponent<DragDropList<string>> cut) =>
        cut.FindAll("li").Select(li => li.TextContent.Replace("⠿", string.Empty).Trim());

    private IRenderedComponent<DragDropList<string>> RenderList(
        List<string> items,
        Action<IList<string>> onChanged,
        bool enabled = true)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        RenderFragment<string> template = item => builder => builder.AddContent(0, item);
        return RenderComponent<DragDropList<string>>(parameters => parameters
            .Add(p => p.Items, items)
            .Add(p => p.Enabled, enabled)
            .Add(p => p.ItemTemplate, template)
            .Add(p => p.ItemsChanged, onChanged));
    }
}
