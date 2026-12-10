namespace BlazorComponentLibrary.Tests;

using Bunit;
using BlazorComponentLibrary.Components.Tabs;
using Microsoft.AspNetCore.Components;
using Xunit;

/// <summary>
/// bUnit tests for the <see cref="Tabs"/> header (tab buttons, ARIA state, keyboard navigation)
/// and for <see cref="TabPanel"/> registration and disposal.
/// </summary>
public sealed class TabsTests : TestContext
{
    private static readonly (int Index, string Label)[] ThreePanels =
    [
        (0, "First"),
        (1, "Second"),
        (2, "Third"),
    ];

    /// <summary>
    /// Verifies that the header renders one tab button per registered panel, labelled from <see cref="TabPanel.Label"/>.
    /// </summary>
    [Fact]
    public void Header_RendersOneButtonPerPanel()
    {
        // Arrange & Act
        var cut = RenderTabs(ThreePanels, activeIndex: 0);

        // Assert
        var tabs = cut.FindAll("[role='tab']");
        Assert.Equal(3, tabs.Count);
        Assert.Equal(new[] { "First", "Second", "Third" }, tabs.Select(tab => tab.TextContent.Trim()));
    }

    /// <summary>
    /// Verifies that clicking an inactive tab raises <see cref="Tabs.ActiveIndexChanged"/> exactly once with that panel's index.
    /// </summary>
    [Fact]
    public void ClickInactiveTab_FiresActiveIndexChangedOnce()
    {
        // Arrange
        var changes = new List<int>();
        var cut = RenderTabs(ThreePanels, activeIndex: 0, onChanged: changes.Add);

        // Act
        cut.FindAll("[role='tab']")[2].Click();

        // Assert
        Assert.Equal(new[] { 2 }, changes);
        Assert.Equal(2, cut.Instance.ActiveIndex);
    }

    /// <summary>
    /// Verifies that ArrowRight on the last tab wraps to the first tab.
    /// </summary>
    [Fact]
    public void ArrowRight_OnLastTab_WrapsToFirst()
    {
        // Arrange
        var changes = new List<int>();
        var cut = RenderTabs(ThreePanels, activeIndex: 2, onChanged: changes.Add);

        // Act
        cut.Find("[role='tablist']").KeyDown("ArrowRight");

        // Assert
        Assert.Equal(new[] { 0 }, changes);
        Assert.Equal(0, cut.Instance.ActiveIndex);
    }

    /// <summary>
    /// Verifies that ArrowLeft on the first tab wraps to the last tab.
    /// </summary>
    [Fact]
    public void ArrowLeft_OnFirstTab_WrapsToLast()
    {
        // Arrange
        var changes = new List<int>();
        var cut = RenderTabs(ThreePanels, activeIndex: 0, onChanged: changes.Add);

        // Act
        cut.Find("[role='tablist']").KeyDown("ArrowLeft");

        // Assert
        Assert.Equal(new[] { 2 }, changes);
        Assert.Equal(2, cut.Instance.ActiveIndex);
    }

    /// <summary>
    /// Verifies that arrow keys step by panel position rather than by <see cref="TabPanel.Index"/> value,
    /// so non-contiguous indices still navigate to the adjacent panel.
    /// </summary>
    [Fact]
    public void ArrowRight_WithNonContiguousIndices_ActivatesNextPanelByPosition()
    {
        // Arrange
        var panels = new[] { (10, "A"), (20, "B"), (30, "C") };
        var changes = new List<int>();
        var cut = RenderTabs(panels, activeIndex: 10, onChanged: changes.Add);

        // Act
        cut.Find("[role='tablist']").KeyDown("ArrowRight");

        // Assert
        Assert.Equal(new[] { 20 }, changes);
        Assert.Equal(20, cut.Instance.ActiveIndex);
    }

    /// <summary>
    /// Verifies that Home activates the first tab and End activates the last tab, from a middle tab.
    /// </summary>
    [Theory]
    [InlineData("Home", 0)]
    [InlineData("End", 2)]
    public void HomeAndEnd_ActivateFirstAndLastTab(string key, int expectedIndex)
    {
        // Arrange
        var cut = RenderTabs(ThreePanels, activeIndex: 1);

        // Act
        cut.Find("[role='tablist']").KeyDown(key);

        // Assert
        Assert.Equal(expectedIndex, cut.Instance.ActiveIndex);
    }

    /// <summary>
    /// Verifies that exactly one tab reports <c>aria-selected="true"</c>, and it is the active one.
    /// </summary>
    [Fact]
    public void AriaSelected_IsTrueOnlyForActiveTab()
    {
        // Arrange & Act
        var cut = RenderTabs(ThreePanels, activeIndex: 1);

        // Assert
        var tabs = cut.FindAll("[role='tab']");
        Assert.Equal(1, tabs.Count(tab => tab.GetAttribute("aria-selected") == "true"));
        Assert.Equal("true", tabs[1].GetAttribute("aria-selected"));
        Assert.Equal("false", tabs[0].GetAttribute("aria-selected"));
        Assert.Equal("false", tabs[2].GetAttribute("aria-selected"));
    }

    /// <summary>
    /// Verifies that the roving tabindex gives only the active tab a tab stop (<c>tabindex="0"</c>).
    /// </summary>
    [Fact]
    public void RovingTabIndex_OnlyActiveTabIsTabbable()
    {
        // Arrange & Act
        var cut = RenderTabs(ThreePanels, activeIndex: 2);

        // Assert
        var tabs = cut.FindAll("[role='tab']");
        Assert.Equal("-1", tabs[0].GetAttribute("tabindex"));
        Assert.Equal("-1", tabs[1].GetAttribute("tabindex"));
        Assert.Equal("0", tabs[2].GetAttribute("tabindex"));
    }

    /// <summary>
    /// Verifies that each tab button controls its panel and that the panel is labelled by its tab button.
    /// </summary>
    [Fact]
    public void TabAndPanel_AreLinkedByAriaControlsAndLabelledBy()
    {
        // Arrange & Act
        var cut = RenderTabs(ThreePanels, activeIndex: 0);

        // Assert
        var tab = cut.FindAll("[role='tab']")[1];
        var panel = cut.FindAll("[role='tabpanel']")[1];
        Assert.Equal(panel.Id, tab.GetAttribute("aria-controls"));
        Assert.Equal(tab.Id, panel.GetAttribute("aria-labelledby"));
    }

    /// <summary>
    /// Verifies that disposing (removing) a panel removes its tab button from the header.
    /// </summary>
    [Fact]
    public void DisposingPanel_RemovesItsTabButton()
    {
        // Arrange
        var cut = RenderTabs(ThreePanels, activeIndex: 0);

        // Act
        cut.SetParametersAndRender(parameters => parameters
            .Add(p => p.ChildContent, Panels(ThreePanels[0], ThreePanels[2])));

        // Assert
        var labels = cut.FindAll("[role='tab']").Select(tab => tab.TextContent.Trim()).ToList();
        Assert.Equal(new[] { "First", "Third" }, labels);
    }

    private IRenderedComponent<Tabs> RenderTabs(
        (int Index, string Label)[] panels,
        int activeIndex,
        Action<int>? onChanged = null) =>
        RenderComponent<Tabs>(parameters =>
        {
            parameters.Add(p => p.ActiveIndex, activeIndex);
            parameters.Add(p => p.ActiveIndexChanged, EventCallback.Factory.Create<int>(this, value => onChanged?.Invoke(value)));
            parameters.Add(p => p.ChildContent, Panels(panels));
        });

    private static RenderFragment Panels(params (int Index, string Label)[] panels) => builder =>
    {
        var sequence = 0;
        foreach (var (index, label) in panels)
        {
            builder.OpenComponent<TabPanel>(sequence++);
            builder.AddAttribute(sequence++, nameof(TabPanel.Index), index);
            builder.AddAttribute(sequence++, nameof(TabPanel.Label), label);
            builder.AddAttribute(sequence++, nameof(TabPanel.ChildContent), (RenderFragment)(content => content.AddContent(0, $"{label} content")));
            builder.CloseComponent();
        }
    };
}
