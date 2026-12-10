namespace BlazorComponentLibrary.Components.Tabs;

using Microsoft.AspNetCore.Components;

/// <summary>
/// A single tab panel that displays content when active.
/// </summary>
public sealed partial class TabPanel : LibraryComponentBase, IDisposable, IAsyncDisposable
{
    private readonly string _id = "bcl-tab-" + Guid.NewGuid().ToString("N");
    private bool _disposed;

    /// <summary>
    /// Identifier of the panel's root element, referenced by the tab button's <c>aria-controls</c>.
    /// </summary>
    internal string PanelId => _id + "-panel";

    /// <summary>
    /// Identifier of the header tab button, referenced by the panel's <c>aria-labelledby</c>.
    /// </summary>
    internal string TabId => _id + "-tab";

    /// <summary>
    /// Reference to the header tab button rendered by the parent <see cref="Tabs"/>, used to move focus.
    /// </summary>
    internal ElementReference ButtonReference;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Parent?.UnregisterTabPanel(this);
        _disposed = true;
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
