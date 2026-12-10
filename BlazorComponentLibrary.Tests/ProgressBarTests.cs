using System.Globalization;
using Bunit;
using Xunit;
using BlazorComponentLibrary.Components.ProgressBar;

namespace BlazorComponentLibrary.Tests;

/// <summary>
/// Tests for the <see cref="ProgressBar"/> component, including culture-independent attribute output.
/// </summary>
public sealed class ProgressBarTests : TestContext
{
    /// <summary>
    /// Verifies that a comma-decimal culture does not leak into the width style or ARIA attributes.
    /// </summary>
    [Fact]
    public void Render_DeDeCulture_UsesDotDecimalInStyleAndAria()
    {
        // Arrange
        using var culture = new CultureScope("de-DE");

        // Act
        var cut = RenderComponent<ProgressBar>(parameters => parameters
            .Add(p => p.Value, 1)
            .Add(p => p.Max, 3));

        // Assert
        var fill = cut.Find("div.bcl-progress-bar__fill");
        Assert.Contains("width: 33.33%", fill.GetAttribute("style"));
        Assert.DoesNotContain(",", fill.GetAttribute("style")!);

        var bar = cut.Find("[role='progressbar']");
        Assert.Equal(1d, double.Parse(bar.GetAttribute("aria-valuenow")!, CultureInfo.InvariantCulture));
        Assert.Equal(3d, double.Parse(bar.GetAttribute("aria-valuemax")!, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Verifies that a fractional value under a comma-decimal culture is written with a dot in <c>aria-valuenow</c>.
    /// </summary>
    [Fact]
    public void Render_DeDeCultureFractionalValue_WritesDotDecimalAriaValueNow()
    {
        // Arrange
        using var culture = new CultureScope("de-DE");

        // Act
        var cut = RenderComponent<ProgressBar>(parameters => parameters
            .Add(p => p.Value, 33.5));

        // Assert
        var bar = cut.Find("[role='progressbar']");
        Assert.Equal("33.5", bar.GetAttribute("aria-valuenow"));
        Assert.Contains("width: 33.5%", cut.Find("div.bcl-progress-bar__fill").GetAttribute("style"));
    }

    /// <summary>
    /// Verifies that a value above <see cref="ProgressBar.Max"/> is clamped to the maximum.
    /// </summary>
    [Fact]
    public void Render_ValueAboveMax_ClampsToMax()
    {
        // Arrange & Act
        var cut = RenderComponent<ProgressBar>(parameters => parameters
            .Add(p => p.Value, 150)
            .Add(p => p.Max, 100));

        // Assert
        var bar = cut.Find("[role='progressbar']");
        Assert.Equal("100", bar.GetAttribute("aria-valuenow"));
        Assert.Contains("width: 100%", cut.Find("div.bcl-progress-bar__fill").GetAttribute("style"));
    }

    /// <summary>
    /// Verifies that a NaN value is treated as zero.
    /// </summary>
    [Fact]
    public void Render_NaNValue_TreatedAsZero()
    {
        // Arrange & Act
        var cut = RenderComponent<ProgressBar>(parameters => parameters
            .Add(p => p.Value, double.NaN));

        // Assert
        var bar = cut.Find("[role='progressbar']");
        Assert.Equal("0", bar.GetAttribute("aria-valuenow"));
        Assert.Contains("width: 0%", cut.Find("div.bcl-progress-bar__fill").GetAttribute("style"));
    }

    /// <summary>
    /// Verifies that a negative value is clamped to zero.
    /// </summary>
    [Fact]
    public void Render_NegativeValue_ClampsToZero()
    {
        // Arrange & Act
        var cut = RenderComponent<ProgressBar>(parameters => parameters
            .Add(p => p.Value, -25));

        // Assert
        var bar = cut.Find("[role='progressbar']");
        Assert.Equal("0", bar.GetAttribute("aria-valuenow"));
        Assert.Contains("width: 0%", cut.Find("div.bcl-progress-bar__fill").GetAttribute("style"));
    }

    /// <summary>
    /// Verifies that a zero <see cref="ProgressBar.Max"/> is reset to the default of 100.
    /// </summary>
    [Fact]
    public void Render_ZeroMax_ResetsToHundred()
    {
        // Arrange & Act
        var cut = RenderComponent<ProgressBar>(parameters => parameters
            .Add(p => p.Value, 50)
            .Add(p => p.Max, 0));

        // Assert
        var bar = cut.Find("[role='progressbar']");
        Assert.Equal("100", bar.GetAttribute("aria-valuemax"));
        Assert.Equal("50", bar.GetAttribute("aria-valuenow"));
        Assert.Contains("width: 50%", cut.Find("div.bcl-progress-bar__fill").GetAttribute("style"));
    }

    /// <summary>
    /// Verifies that a negative <see cref="ProgressBar.Max"/> is reset to the default of 100.
    /// </summary>
    [Fact]
    public void Render_NegativeMax_ResetsToHundred()
    {
        // Arrange & Act
        var cut = RenderComponent<ProgressBar>(parameters => parameters
            .Add(p => p.Value, 50)
            .Add(p => p.Max, -5));

        // Assert
        var bar = cut.Find("[role='progressbar']");
        Assert.Equal("100", bar.GetAttribute("aria-valuemax"));
        Assert.Contains("width: 50%", cut.Find("div.bcl-progress-bar__fill").GetAttribute("style"));
    }

    /// <summary>
    /// Verifies that indeterminate mode does not render <c>aria-valuenow</c>.
    /// </summary>
    [Fact]
    public void Render_Indeterminate_OmitsAriaValueNow()
    {
        // Arrange & Act
        var cut = RenderComponent<ProgressBar>(parameters => parameters
            .Add(p => p.Indeterminate, true));

        // Assert
        var bar = cut.Find("[role='progressbar']");
        Assert.False(bar.HasAttribute("aria-valuenow"));
        Assert.Equal("true", bar.GetAttribute("aria-busy"));
    }

    /// <summary>
    /// Restores <see cref="CultureInfo.CurrentCulture"/> to its previous value when disposed.
    /// </summary>
    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _previous;

        public CultureScope(string cultureName)
        {
            _previous = CultureInfo.CurrentCulture;
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);
        }

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }
}
