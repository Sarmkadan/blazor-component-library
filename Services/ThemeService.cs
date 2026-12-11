namespace BlazorComponentLibrary.Services;

using BlazorComponentLibrary.Exceptions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;

/// <summary>
/// Default implementation of <see cref="IThemeService"/>.
/// Writes a <c>data-bcl-theme</c> attribute (<c>"light"</c>, <c>"dark"</c>, or <c>"auto"</c>)
/// to <c>document.documentElement</c> so CSS custom properties can vary by theme without
/// a full page reload. The selected preference is persisted in <c>localStorage</c> under
/// <see cref="ThemeOptions.StorageKey"/> when <see cref="ThemeOptions.EnablePersistence"/> is <c>true</c>.
/// The CSS variables of the active <c>light</c> or <c>dark</c> theme are set on the root element.
/// </summary>
public sealed class ThemeService : IThemeService
{
    private readonly IJSRuntime _jsRuntime;
    private readonly ILogger<ThemeService> _logger;
    private readonly ThemeOptions _options;
    private readonly bool _hasConfiguredOptions;
    private ThemeMode _currentTheme = ThemeMode.System;
    private IReadOnlyDictionary<string, string> _appliedVariables = NoVariables;
    private readonly object _eventLock = new();

    private static readonly IReadOnlyDictionary<string, string> NoVariables =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <inheritdoc/>
    public ThemeMode CurrentTheme => _currentTheme;

    /// <inheritdoc/>
    public event Action<ThemeMode>? ThemeChanged;

    /// <summary>
    /// Raised when the theme changes, providing the string representation
    /// that is written to the <c>data-bcl-theme</c> attribute (e.g., "light", "dark", "auto").
    /// </summary>
    public event Action<string>? OnThemeChanged;

    /// <inheritdoc/>
    public event Func<ThemeMode, Task>? ThemeChangedAsync;

    /// <summary>Initialises a new instance of <see cref="ThemeService"/>.</summary>
    /// <param name="jsRuntime">The JS interop runtime injected by the DI container.</param>
    /// <param name="logger">Optional logger. When omitted a no-op logger is used.</param>
    /// <param name="options">
    /// Optional theme configuration. When omitted, persistence stays on under the key <c>bcl-theme</c>,
    /// no CSS variables are set, and <see cref="ThemeOptions.DefaultTheme"/> is not applied (the theme
    /// stays <see cref="ThemeMode.System"/> until one is selected).
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="jsRuntime"/> is null.</exception>
    public ThemeService(IJSRuntime jsRuntime, ILogger<ThemeService>? logger = null, IOptions<ThemeOptions>? options = null)
    {
        _jsRuntime = jsRuntime ?? throw new ArgumentNullException(nameof(jsRuntime));
        _logger = logger ?? NullLogger<ThemeService>.Instance;
        _hasConfiguredOptions = options is not null;
        _options = options?.Value ?? new ThemeOptions();
    }

    /// <inheritdoc/>
    public Task InitializeAsync() => LoadThemeAsync();

    /// <inheritdoc/>
    /// <exception cref="ThemeServiceException">Thrown when there is an error accessing local storage or applying theme.</exception>
    public async Task LoadThemeAsync()
    {
        _logger.LogDebug("Initializing theme service");

        ThemeMode? persisted = null;
        if (_options.EnablePersistence)
        {
            string? stored;
            try
            {
                _logger.LogDebug("Starting JS interop call to load the persisted theme");
                stored = await _jsRuntime.InvokeAsync<string?>(
                    "localStorage.getItem", _options.StorageKey)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not ThemeServiceException)
            {
                _logger.LogError(ex, "Failed to initialize theme service through JS interop");
                throw new ThemeServiceException("Failed to initialize theme service", ex);
            }

            // Enum.IsDefined guards against stray numeric strings (e.g. "42") which
            // Enum.TryParse would otherwise happily convert to an undefined enum value.
            if (Enum.TryParse<ThemeMode>(stored, ignoreCase: true, out var parsed) &&
                Enum.IsDefined(typeof(ThemeMode), parsed))
            {
                persisted = parsed;
            }
        }

        // Without a usable stored value (or with persistence disabled), fall back to DefaultTheme
        // when options were configured; otherwise stay on System.
        var fallback = _hasConfiguredOptions ? ResolveDefaultTheme() : ThemeMode.System;
        await ApplyThemeAsync(persisted ?? fallback, persist: false).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void SetTheme(ThemeMode theme)
    {
        _logger.LogDebug("Theme change requested for {ThemeMode}", theme);

        if (!TryBeginChange(theme, out var attributeValue))
        {
            return;
        }

        // The interop calls are intentionally fire-and-forget: SetTheme is synchronous
        // by contract, and the in-memory theme remains authoritative even if the browser
        // update fails. Faults are observed inside PushToBrowserAsync so they never
        // surface as unobserved task exceptions. Use SetThemeAsync to await the update.
        _ = PushToBrowserAsync(theme, attributeValue, persist: true);

        InvokeThemeChanged(theme);
        InvokeOnThemeChanged(attributeValue);
    }

    /// <inheritdoc/>
    public async Task SetThemeAsync(ThemeMode theme)
    {
        _logger.LogDebug("Async theme change requested for {ThemeMode}", theme);
        await ApplyThemeAsync(theme, persist: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates the in-memory theme and computes the attribute value for it.
    /// Returns <c>false</c> (with no side effects) when the theme is unchanged.
    /// </summary>
    private bool TryBeginChange(ThemeMode theme, out string attributeValue)
    {
        attributeValue = theme switch
        {
            ThemeMode.Dark => "dark",
            ThemeMode.Light => "light",
            _ => "auto",
        };

        // Do not raise events or perform any work if the theme is unchanged.
        if (theme == _currentTheme)
        {
            return false;
        }

        _currentTheme = theme;
        _logger.LogInformation("Theme applied with {ThemeMode}", theme);
        return true;
    }

    private async Task ApplyThemeAsync(ThemeMode theme, bool persist)
    {
        if (!TryBeginChange(theme, out var attributeValue))
        {
            return;
        }

        await PushToBrowserAsync(theme, attributeValue, persist).ConfigureAwait(false);

        InvokeThemeChanged(theme);
        InvokeOnThemeChanged(attributeValue);
        await RaiseThemeChangedAsync(theme).ConfigureAwait(false);
    }

    private async Task RaiseThemeChangedAsync(ThemeMode theme)
    {
        // GetInvocationList returns a snapshot, so subscribers added or removed
        // while awaiting do not affect this notification.
        var handlers = ThemeChangedAsync;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Func<ThemeMode, Task>>())
        {
            await handler(theme).ConfigureAwait(false);
        }
    }

    private async Task PushToBrowserAsync(ThemeMode theme, string attributeValue, bool persist)
    {
        // Swap the tracked variables before the first await. Fire-and-forget pushes from SetTheme
        // are queued in order, so each push removes exactly the variables its predecessor set.
        var previousVariables = _appliedVariables;
        var variables = ResolveCssVariables(theme);
        _appliedVariables = variables;

        try
        {
            _logger.LogDebug("Starting JS interop call to apply {ThemeMode}", theme);
            await _jsRuntime.InvokeVoidAsync(
                "document.documentElement.setAttribute", "data-bcl-theme", attributeValue)
                .ConfigureAwait(false);

            foreach (var name in previousVariables.Keys)
            {
                if (!variables.ContainsKey(name))
                {
                    await _jsRuntime.InvokeVoidAsync(
                        "document.documentElement.style.removeProperty", name)
                        .ConfigureAwait(false);
                }
            }

            foreach (var (name, value) in variables)
            {
                await _jsRuntime.InvokeVoidAsync(
                    "document.documentElement.style.setProperty", name, value)
                    .ConfigureAwait(false);
            }

            if (persist && _options.EnablePersistence)
            {
                _logger.LogDebug("Starting JS interop call to persist {ThemeMode}", theme);
                await _jsRuntime.InvokeVoidAsync(
                    "localStorage.setItem", _options.StorageKey, theme.ToString())
                    .ConfigureAwait(false);

                _logger.LogInformation("Theme persisted with {ThemeMode}", theme);
            }
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "JS interop was unavailable while applying {ThemeMode}", theme);
            // JS interop is unavailable during server-side pre-rendering; the theme
            // is re-applied once InitializeAsync runs after the first render.
        }
        catch (JSDisconnectedException ex)
        {
            _logger.LogWarning(ex, "JS runtime disconnected while applying {ThemeMode}", theme);
            // The browser circuit disconnected after the in-memory theme changed.
        }
        catch (JSException ex)
        {
            _logger.LogError(ex, "JS interop failed while applying {ThemeMode}", theme);
            // Browser-side failure (e.g. localStorage blocked). The in-memory theme
            // has already been updated and the ThemeChanged event has been raised.
        }
    }

    /// <summary>
    /// Returns the configured CSS variables for <paramref name="theme"/> when it resolves to a
    /// registered <c>light</c> or <c>dark</c> theme; <see cref="ThemeMode.System"/> has none.
    /// </summary>
    private IReadOnlyDictionary<string, string> ResolveCssVariables(ThemeMode theme)
    {
        var themeName = theme switch
        {
            ThemeMode.Light => "light",
            ThemeMode.Dark => "dark",
            _ => null,
        };

        if (themeName is not null &&
            _options.Themes is { } themes &&
            themes.TryGetValue(themeName, out var definition) &&
            definition?.CssVariables is { } variables)
        {
            return variables;
        }

        return NoVariables;
    }

    /// <summary>
    /// Maps <see cref="ThemeOptions.DefaultTheme"/> to a <see cref="ThemeMode"/>.
    /// Returns <see cref="ThemeMode.System"/> when the name does not map to a defined mode.
    /// </summary>
    private ThemeMode ResolveDefaultTheme() =>
        Enum.TryParse<ThemeMode>(_options.DefaultTheme, ignoreCase: true, out var mode) &&
        Enum.IsDefined(typeof(ThemeMode), mode)
            ? mode
            : ThemeMode.System;

    private void InvokeThemeChanged(ThemeMode theme)
    {
        lock (_eventLock)
        {
            ThemeChanged?.Invoke(theme);
        }
    }

    private void InvokeOnThemeChanged(string attributeValue)
    {
        lock (_eventLock)
        {
            OnThemeChanged?.Invoke(attributeValue);
        }
    }
}
