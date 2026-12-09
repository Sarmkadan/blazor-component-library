using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BlazorComponentLibrary.Exceptions;
using BlazorComponentLibrary.Services;
using Xunit;

namespace BlazorComponentLibrary.Tests;

/// <summary>
/// Tests for <see cref="ToastService"/> deduplication and thread-safety behavior.
/// </summary>
public sealed class ToastServiceDedupTests : IDisposable
{
    private readonly ToastService _service;

    public ToastServiceDedupTests()
    {
        _service = new ToastService();
    }

    public void Dispose()
    {
        _service.Dispose();
    }

    /// <summary>
    /// Verifies that a ToastsChanged handler which calls Dismiss/Show from a different thread
    /// completes without deadlocking when Dedup is enabled.
    /// </summary>
    [Fact]
    public void ToastsChanged_HandlerCallingDismissShowFromAnotherThread_DoesNotDeadlock()
    {
        // Arrange
        _service.Dedup = true;
        var handlerCompleted = false;
        var handlerException = (Exception?)null;
        Guid? toastIdToDismiss = null;
        var handlerRunning = false;

        _service.ToastsChanged += () =>
        {
            // Prevent reentrancy - only run the test logic once
            if (handlerRunning)
            {
                return;
            }
            handlerRunning = true;

            try
            {
                // Capture the toast ID to dismiss from the main thread
                var active = _service.ActiveToasts;
                if (active.Count > 0)
                {
                    toastIdToDismiss = active[0].Id;
                }

                // Simulate a handler that calls back into the service from another thread
                var task = Task.Run(() =>
                {
                    if (toastIdToDismiss.HasValue)
                    {
                        _service.Dismiss(toastIdToDismiss.Value);
                    }
                    _service.Show("From handler");
                });

                // Wait with timeout - if this deadlocks, the test will fail by timeout
                var completed = task.Wait(TimeSpan.FromSeconds(5));
                if (!completed)
                {
                    handlerException = new TimeoutException("Handler timed out - likely deadlock");
                }
            }
            finally
            {
                handlerCompleted = true;
            }
        };

        // Act
        _service.Show("Initial toast");

        // Assert
        Assert.True(handlerCompleted, "Handler did not complete in time");
        Assert.Null(handlerException);
    }

    /// <summary>
    /// Verifies that with MaxVisibleToasts = 1 and Dedup = true,
    /// showing A, B, B results in one pending B with Count 2 after A is dismissed.
    /// </summary>
    [Fact]
    public void Dedup_WithMaxVisibleToasts_PendingToastCountIncremented()
    {
        // Arrange
        _service.MaxVisibleToasts = 1;
        _service.Dedup = true;

        // Act
        _service.Show("A"); // Visible
        _service.Show("B"); // Queued (MaxVisibleToasts = 1)
        _service.Show("B"); // Should dedup with pending B, increment Count to 2

        // Assert - before dismissing A
        Assert.Single(_service.ActiveToasts);
        Assert.Equal("A", _service.ActiveToasts[0].Message);

        // Check pending queue has one B with Count 2
        var pendingField = typeof(ToastService).GetField("_pendingToasts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var pendingQueue = (System.Collections.Generic.Queue<ToastMessage>?)pendingField?.GetValue(_service);
        Assert.NotNull(pendingQueue);
        Assert.Single(pendingQueue);
        var pendingToast = pendingQueue!.Peek();
        Assert.Equal("B", pendingToast.Message);
        Assert.Equal(2, pendingToast.Count);

        // Act - dismiss A, B should be promoted
        _service.Dismiss(_service.ActiveToasts[0].Id);

        // Assert - B should now be visible with Count 2
        Assert.Single(_service.ActiveToasts);
        Assert.Equal("B", _service.ActiveToasts[0].Message);
        Assert.Equal(2, _service.ActiveToasts[0].Count);
    }

    /// <summary>
    /// Verifies that dedup works for visible toasts (existing behavior).
    /// </summary>
    [Fact]
    public void Dedup_VisibleToast_CountIncremented()
    {
        // Arrange
        _service.Dedup = true;

        // Act
        _service.Show("A");
        _service.Show("A");
        _service.Show("A");

        // Assert
        Assert.Single(_service.ActiveToasts);
        Assert.Equal(3, _service.ActiveToasts[0].Count);
    }

    /// <summary>
    /// Verifies that dedup works when MaxVisibleToasts is unlimited (0).
    /// </summary>
    [Fact]
    public void Dedup_UnlimitedVisible_Works()
    {
        // Arrange
        _service.MaxVisibleToasts = 0; // unlimited
        _service.Dedup = true;

        // Act
        _service.Show("A");
        _service.Show("B");
        _service.Show("A"); // Should dedup with first A
        _service.Show("B"); // Should dedup with first B

        // Assert
        Assert.Equal(2, _service.ActiveToasts.Count);
        var toastA = _service.ActiveToasts.First(t => t.Message == "A");
        var toastB = _service.ActiveToasts.First(t => t.Message == "B");
        Assert.Equal(2, toastA.Count);
        Assert.Equal(2, toastB.Count);
    }
}
