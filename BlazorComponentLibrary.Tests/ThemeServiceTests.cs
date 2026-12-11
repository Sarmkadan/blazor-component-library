namespace BlazorComponentLibrary.Tests;

using Xunit;
using BlazorComponentLibrary.Services;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

/// <summary>
/// Tests for the ThemeService class.
/// </summary>
public sealed class ThemeServiceTests
{
    /// <summary>
    /// Creates a new instance of the ThemeService class with a mock IJSRuntime.
    /// </summary>
    /// <returns>A new instance of the ThemeService class.</returns>
    private static ThemeService CreateService()
    {
        var jsMock = new Mock<IJSRuntime>();
        // Return null for any InvokeAsync<string?> call (used by InitializeAsync)
        jsMock
            .Setup(js => js.InvokeAsync<string?>(It.IsAny<string>(), It.IsAny<object?[]?>()))
            .Returns(new ValueTask<string?>(default(string)));

        return new ThemeService(jsMock.Object);
    }

    /// <summary>
    /// Verifies that the default theme is System.
    /// </summary>
    [Fact]
    public void DefaultTheme_IsSystem()
    {
        var service = CreateService();
        Assert.Equal(ThemeMode.System, service.CurrentTheme);
    }

    /// <summary>
    /// Verifies that setting the theme to Dark updates the current theme.
    /// </summary>
    [Fact]
    public void SetTheme_Dark_UpdatesCurrentTheme()
    {
        var service = CreateService();
        service.SetTheme(ThemeMode.Dark);
        Assert.Equal(ThemeMode.Dark, service.CurrentTheme);
    }

    /// <summary>
    /// Verifies that setting the theme to Light updates the current theme.
    /// </summary>
    [Fact]
    public void SetTheme_Light_UpdatesCurrentTheme()
    {
        var service = CreateService();
        service.SetTheme(ThemeMode.Light);
        Assert.Equal(ThemeMode.Light, service.CurrentTheme);
    }

    /// <summary>
    /// Verifies that setting the theme raises the ThemeChanged event with the correct mode.
    /// </summary>
    [Fact]
    public void SetTheme_RaisesThemeChangedEvent_WithCorrectMode()
    {
        var service = CreateService();
        ThemeMode? raised = null;
        service.ThemeChanged += mode => raised = mode;

        service.SetTheme(ThemeMode.Dark);

        Assert.Equal(ThemeMode.Dark, raised);
    }

    /// <summary>
    /// Verifies that setting the theme multiple times always reflects the last value.
    /// </summary>
    [Fact]
    public void SetTheme_CalledMultipleTimes_AlwaysReflectsLastValue()
    {
        var service = CreateService();
        service.SetTheme(ThemeMode.Dark);
        service.SetTheme(ThemeMode.Light);
        service.SetTheme(ThemeMode.System);

        Assert.Equal(ThemeMode.System, service.CurrentTheme);
    }

    /// <summary>
    /// Verifies that SetThemeAsync updates the current theme.
    /// </summary>
    [Fact]
    public async Task SetThemeAsync_Dark_UpdatesCurrentTheme()
    {
        // Arrange
        var service = CreateService();

        // Act
        await service.SetThemeAsync(ThemeMode.Dark);

        // Assert
        Assert.Equal(ThemeMode.Dark, service.CurrentTheme);
    }

    /// <summary>
    /// Verifies that SetThemeAsync does not complete until an async ThemeChangedAsync subscriber has finished.
    /// </summary>
    [Fact]
    public async Task SetThemeAsync_AwaitsAsyncSubscribers()
    {
        // Arrange
        var service = CreateService();
        var gate = new TaskCompletionSource();
        service.ThemeChangedAsync += _ => gate.Task;

        // Act
        var pending = service.SetThemeAsync(ThemeMode.Light);

        // Assert
        Assert.False(pending.IsCompleted);
        gate.SetResult();
        await pending;
        Assert.Equal(ThemeMode.Light, service.CurrentTheme);
    }

    /// <summary>
    /// Verifies that LoadThemeAsync applies a valid persisted theme from local storage.
    /// </summary>
    [Fact]
    public async Task LoadThemeAsync_StoredDark_AppliesDark()
    {
        // Arrange
        var jsMock = new Mock<IJSRuntime>();
        jsMock
            .Setup(js => js.InvokeAsync<string?>(It.IsAny<string>(), It.IsAny<object?[]?>()))
            .Returns(new ValueTask<string?>("Dark"));
        var service = new ThemeService(jsMock.Object);

        // Act
        await service.LoadThemeAsync();

        // Assert
        Assert.Equal(ThemeMode.Dark, service.CurrentTheme);
    }

    /// <summary>
    /// Verifies that creating a new instance of the ThemeService class with a null IJSRuntime throws an ArgumentNullException.
    /// </summary>
    [Fact]
    public void Constructor_NullJsRuntime_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ThemeService(null!));
    }

    /// <summary>
    /// Verifies that no JS interop call made by the service uses the <c>eval</c> identifier.
    /// </summary>
    [Fact]
    public async Task JsInterop_AnyPath_NeverUsesEval()
    {
        // Arrange
        var jsMock = CreateJsMock(stored: "Dark");
        var service = CreateService(jsMock, new ThemeOptions());

        // Act
        await service.LoadThemeAsync();
        await service.SetThemeAsync(ThemeMode.Light);
        service.SetTheme(ThemeMode.System);

        // Assert
        Assert.DoesNotContain(JsCalls(jsMock), call => call.Identifier == "eval");
    }

    /// <summary>
    /// Verifies that a configured StorageKey is passed to localStorage as an argument on both read and write.
    /// </summary>
    [Fact]
    public async Task StorageKey_Custom_IsPassedAsArgumentOnReadAndWrite()
    {
        // Arrange
        var jsMock = CreateJsMock();
        var service = CreateService(jsMock, new ThemeOptions { StorageKey = "app-theme" });

        // Act
        await service.LoadThemeAsync();
        await service.SetThemeAsync(ThemeMode.Dark);

        // Assert
        Assert.True(HasCall(jsMock, "localStorage.getItem", "app-theme"));
        Assert.True(HasCall(jsMock, "localStorage.setItem", "app-theme", "Dark"));
    }

    /// <summary>
    /// Verifies that EnablePersistence set to false produces no localStorage calls on load or set.
    /// </summary>
    [Fact]
    public async Task EnablePersistenceFalse_MakesNoLocalStorageCalls()
    {
        // Arrange
        var jsMock = CreateJsMock(stored: "Dark");
        var service = CreateService(jsMock, new ThemeOptions { EnablePersistence = false });

        // Act
        await service.LoadThemeAsync();
        await service.SetThemeAsync(ThemeMode.Light);

        // Assert
        Assert.DoesNotContain(JsCalls(jsMock), call => call.Identifier.StartsWith("localStorage.", StringComparison.Ordinal));
    }

    /// <summary>
    /// Verifies that the selected theme's CSS variables are set on the root element and the previous theme's
    /// variables that the new theme does not define are removed.
    /// </summary>
    [Fact]
    public async Task SetThemeAsync_AppliesSelectedThemeVariables_AndRemovesPreviousThemeVariables()
    {
        // Arrange
        var options = new ThemeOptions
        {
            Themes = new Dictionary<string, ThemeDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                ["light"] = new ThemeDefinition
                {
                    CssVariables = { ["--bcl-primary"] = "#ffffff", ["--bcl-light-only"] = "#eeeeee" },
                },
                ["dark"] = new ThemeDefinition
                {
                    CssVariables = { ["--bcl-primary"] = "#000000" },
                },
            },
        };
        var jsMock = CreateJsMock();
        var service = CreateService(jsMock, options);

        // Act
        await service.SetThemeAsync(ThemeMode.Light);
        await service.SetThemeAsync(ThemeMode.Dark);

        // Assert
        Assert.True(HasCall(jsMock, "document.documentElement.style.setProperty", "--bcl-primary", "#ffffff"));
        Assert.True(HasCall(jsMock, "document.documentElement.style.removeProperty", "--bcl-light-only"));
        Assert.True(HasCall(jsMock, "document.documentElement.style.setProperty", "--bcl-primary", "#000000"));
        Assert.False(HasCall(jsMock, "document.documentElement.style.removeProperty", "--bcl-primary"));
    }

    /// <summary>
    /// Verifies that DefaultTheme 'dark' with nothing persisted in storage applies ThemeMode.Dark.
    /// </summary>
    [Fact]
    public async Task LoadThemeAsync_EmptyStorageAndDefaultThemeDark_AppliesDark()
    {
        // Arrange
        var jsMock = CreateJsMock(stored: null);
        var service = CreateService(jsMock, new ThemeOptions { DefaultTheme = "dark" });

        // Act
        await service.LoadThemeAsync();

        // Assert
        Assert.Equal(ThemeMode.Dark, service.CurrentTheme);
    }

    /// <summary>
    /// Creates a mocked IJSRuntime whose localStorage read returns <paramref name="stored"/>.
    /// </summary>
    /// <param name="stored">The value returned for the localStorage read, or <c>null</c> for an empty store.</param>
    /// <returns>The mock, so tests can inspect recorded interop calls.</returns>
    private static Mock<IJSRuntime> CreateJsMock(string? stored = null)
    {
        var jsMock = new Mock<IJSRuntime>();
        jsMock
            .Setup(js => js.InvokeAsync<string?>(It.IsAny<string>(), It.IsAny<object?[]?>()))
            .Returns(new ValueTask<string?>(stored));
        return jsMock;
    }

    /// <summary>
    /// Creates a ThemeService with the given mock and options.
    /// </summary>
    /// <param name="jsMock">The mocked JS runtime.</param>
    /// <param name="options">The theme options to supply through IOptions.</param>
    /// <returns>A new ThemeService instance.</returns>
    private static ThemeService CreateService(Mock<IJSRuntime> jsMock, ThemeOptions options) =>
        new(jsMock.Object, logger: null, Options.Create(options));

    /// <summary>
    /// Returns every identifier and argument array passed to <c>IJSRuntime.InvokeAsync</c>, including void calls.
    /// </summary>
    /// <param name="jsMock">The mocked JS runtime.</param>
    /// <returns>The recorded calls in invocation order.</returns>
    private static List<(string Identifier, object?[] Args)> JsCalls(Mock<IJSRuntime> jsMock) =>
        jsMock.Invocations
            .Where(invocation => invocation.Method.Name == nameof(IJSRuntime.InvokeAsync))
            .Select(invocation => ((string)invocation.Arguments[0], (object?[])invocation.Arguments[1]))
            .ToList();

    /// <summary>
    /// Returns true when an interop call with exactly this identifier and argument list was recorded.
    /// </summary>
    /// <param name="jsMock">The mocked JS runtime.</param>
    /// <param name="identifier">The JS identifier to match.</param>
    /// <param name="args">The expected arguments, in order.</param>
    /// <returns>True when a matching call exists.</returns>
    private static bool HasCall(Mock<IJSRuntime> jsMock, string identifier, params object?[] args) =>
        JsCalls(jsMock).Any(call => call.Identifier == identifier && call.Args.SequenceEqual(args));
}
