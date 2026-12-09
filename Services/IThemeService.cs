namespace BlazorComponentLibrary.Services;

using BlazorComponentLibrary.Exceptions;

/// <summary>Represents the available UI theme modes.</summary>
public enum ThemeMode
{
    /// <summary>Light colour scheme.</summary>
    Light,

    /// <summary>Dark colour scheme.</summary>
    Dark,

    /// <summary>Follow the OS / browser preference.</summary>
    System
}

/// <summary>
/// Service that manages the active UI theme and persists the user's preference
/// across page reloads via the browser's local storage.
/// </summary>
public interface IThemeService
{
    /// <summary>Gets the currently active theme mode.</summary>
    ThemeMode CurrentTheme { get; }

    /// <summary>Raised whenever the active theme changes.</summary>
    event Action<ThemeMode>? ThemeChanged;

    /// <summary>
    /// Raised when the theme changes, providing the string representation
    /// that is written to the <c>data-bcl-theme</c> attribute (e.g., "light", "dark", "auto").
    /// </summary>
    event Action<string>? OnThemeChanged;

    /// <summary>
    /// Changes the active theme and persists the selection to local storage.
    /// Sets a <c>data-bcl-theme</c> attribute on <c>document.documentElement</c>
    /// so CSS custom properties can respond to the change without a page reload.
    /// </summary>
    /// <param name="theme">The new theme mode to apply.</param>
    void SetTheme(ThemeMode theme);

    /// <summary>
    /// Changes the active theme, awaits the browser update and local storage write,
    /// then awaits every <see cref="ThemeChangedAsync"/> subscriber in turn.
    /// Completes without work when the requested mode equals <see cref="CurrentTheme"/>.
    /// </summary>
    /// <param name="theme">The new theme mode to apply.</param>
    /// <returns>A task that completes once the browser update and all async subscribers have finished.</returns>
    /// <exception cref="ThemeServiceException">Thrown when the browser update fails with an unexpected error.</exception>
    Task SetThemeAsync(ThemeMode theme);

    /// <summary>Raised by <see cref="SetThemeAsync"/> and <see cref="LoadThemeAsync"/> when the theme changes. Subscribers are awaited sequentially in subscription order; an exception from one stops the remaining subscribers and propagates to the caller.</summary>
    event Func<ThemeMode, Task>? ThemeChangedAsync;

    /// <summary>
    /// Reads the persisted theme preference from local storage and applies it, awaiting the browser update.
    /// Call this once during application startup, e.g. inside
    /// <c>OnAfterRenderAsync(firstRender: true)</c> of the root layout.
    /// </summary>
    /// <returns>A task that completes once the stored preference has been applied.</returns>
    /// <exception cref="ThemeServiceException">Thrown when local storage cannot be read through JS interop.</exception>
    Task LoadThemeAsync();

    /// <summary>
    /// Equivalent to <see cref="LoadThemeAsync"/>. Kept for existing callers.
    /// </summary>
    /// <returns>A task that completes once the stored preference has been applied.</returns>
    /// <exception cref="ThemeServiceException">Thrown when local storage cannot be read through JS interop.</exception>
    Task InitializeAsync();
}
