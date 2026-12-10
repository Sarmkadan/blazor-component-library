namespace BlazorComponentLibrary.Components.ThemeSwitcher;

using System;
using System.Threading.Tasks;
using BlazorComponentLibrary.Exceptions;
using BlazorComponentLibrary.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

/// <summary>
/// A three‑way toggle that lets users switch between Light, Dark, and System themes.
/// The selected preference is persisted via <see cref="IThemeService"/> so the choice
/// survives page reloads. Subscribe to <see cref="IThemeService.ThemeChanged"/> to
/// react to theme changes elsewhere in the application.
/// </summary>
public sealed partial class ThemeSwitcher : LibraryComponentBase, IThemeSwitcher, IDisposable, IAsyncDisposable
{
    [Inject]
    private IThemeService ThemeService { get; set; } = default!;

    /// <inheritdoc/>
    [Parameter]
    public bool ShowLabel { get; set; } = true;


    internal string? RootClass => BuildCssClass("bcl-theme-switcher");

    /// <summary>
    /// Subscribes to the <see cref="IThemeService.ThemeChanged"/> event.
    /// </summary>
    protected override void OnInitialized()
    {
        ArgumentNullException.ThrowIfNull(ThemeService);
        ThemeService.ThemeChanged += OnThemeChanged;
    }

    /// <summary>
    /// Restores the persisted theme once the component has rendered on the client.
    /// When nothing is stored, the current mode is left at <see cref="ThemeMode.System"/>.
    /// JS interop failures are swallowed so the component stays usable when JS is unavailable.
    /// </summary>
    /// <param name="firstRender">True if this is the first render.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await LoadPersistedThemeAsync();
        }

        await base.OnAfterRenderAsync(firstRender);
    }

    private async Task LoadPersistedThemeAsync()
    {
        try
        {
            await ThemeService.LoadThemeAsync();
        }
        catch (ThemeServiceException)
        {
            // Local storage is unreadable (e.g. JS disconnected or blocked). Keep the current theme.
        }
        catch (JSException)
        {
            // JS interop is unavailable. Keep the current theme.
        }
    }

    private void OnThemeChanged(ThemeMode _) => InvokeAsync(StateHasChanged);

    /// <summary>
    /// Applies the specified <paramref name="mode"/> through <see cref="IThemeService.SetThemeAsync"/>,
    /// which also persists the choice.
    /// </summary>
    /// <param name="mode">The theme mode to apply.</param>
    /// <returns>A task that completes once the theme has been applied and persisted.</returns>
    private Task Select(ThemeMode mode) => ThemeService.SetThemeAsync(mode);

    internal bool IsActive(ThemeMode mode) => ThemeService.CurrentTheme == mode;

    /// <inheritdoc/>
    public void Dispose()
    {
        ArgumentNullException.ThrowIfNull(ThemeService);
        ThemeService.ThemeChanged -= OnThemeChanged;
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
