namespace BlazorComponentLibrary.Services;

using BlazorComponentLibrary.Exceptions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

/// <summary>
/// Default implementation of <see cref="IToastService"/>.
/// Toasts with a positive <c>DurationMs</c> value are automatically dismissed by a single
/// shared <see cref="System.Threading.Timer"/> that expires all due toasts in one pass, so the
/// calling component does not need to manage any async lifecycle state.
/// </summary>
public sealed class ToastService : IToastService, IDisposable
{
    private const string EmptyToastMessageExceptionMessage = "Toast message must not be empty.";
    private const string NegativeDurationExceptionMessage = "DurationMs cannot be negative.";
    private const string NegativeMaxVisibleToastsExceptionMessage = "MaxVisibleToasts cannot be negative.";

    private readonly ILogger<ToastService> _logger;
    private readonly int _defaultDurationMs;
    private readonly List<ToastMessage> _toasts = new();
    private readonly Queue<ToastMessage> _pendingToasts = new();
    private readonly Dictionary<Guid, Expiry> _expiries = new();
    private readonly Timer _expiryTimer;
    private readonly List<Guid> _expiredIds = new();
    private readonly Dictionary<string, Guid> _dedupCache = new();
    private readonly object _lock = new();
    private readonly object _eventLock = new();
    private int _maxVisibleToasts;
    private long _nextDueTick = long.MaxValue;
    private bool _disposed;

    // Deadlines use Environment.TickCount64 (milliseconds, monotonic).
    private readonly record struct Expiry(long DueTick, bool Paused, double RemainingMs);

    /// <summary>Initialises a new instance of <see cref="ToastService"/>.</summary>
    /// <param name="logger">
    /// Optional logger. When omitted (e.g. in unit tests) a no-op logger is used.
    /// </param>
    /// <param name="options">
    /// Optional toast options. The <see cref="ToastOptions.DefaultDuration"/> is used for
    /// <see cref="Show"/> calls that do not specify a duration. When omitted, <see cref="ToastOptions"/> defaults apply.
    /// </param>
    public ToastService(ILogger<ToastService>? logger = null, IOptions<ToastOptions>? options = null)
    {
        _logger = logger ?? NullLogger<ToastService>.Instance;
        _defaultDurationMs = (int)(options?.Value ?? new ToastOptions()).DefaultDuration.TotalMilliseconds;
        _expiryTimer = new Timer(OnExpiryTimerElapsed, null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ToastMessage> ActiveToasts
    {
        get { lock (_lock) return _toasts.AsReadOnly(); }
    }

    /// <inheritdoc/>
    public event Action? ToastsChanged;

    /// <summary>
    /// Gets or sets whether to deduplicate toasts with the same message.
    /// When enabled, consecutive identical messages are combined into a single toast
    /// with a counter badge showing the count.
    /// </summary>
    public bool Dedup { get; set; } = false;

    /// <summary>
    /// Gets or sets the maximum number of visible toasts. A value of zero means unlimited.
    /// </summary>
    /// <exception cref="ToastServiceException">Thrown when the value is negative.</exception>
    public int MaxVisibleToasts
    {
        get { lock (_lock) return _maxVisibleToasts; }
        set
        {
            if (value < 0)
                throw new ToastServiceException(NegativeMaxVisibleToastsExceptionMessage);

            lock (_lock) _maxVisibleToasts = value;
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ToastServiceException">Thrown when the message is null or whitespace,
    /// or when <paramref name="durationMs"/> is negative.</exception>
    public void Show(string message, ToastType type = ToastType.Info, int? durationMs = null, string? icon = null)
    {
        var effectiveDurationMs = durationMs ?? _defaultDurationMs;

        _logger.LogDebug("Showing toast with message: '{Message}', type: {ToastType}, duration: {DurationMs}ms", message, type, effectiveDurationMs);

        if (string.IsNullOrWhiteSpace(message))
        {
            _logger.LogWarning("Toast message is null or whitespace");
            throw new ToastServiceException(EmptyToastMessageExceptionMessage);
        }

        if (effectiveDurationMs < 0)
        {
            _logger.LogWarning("Toast duration cannot be negative: {DurationMs}", effectiveDurationMs);
            throw new ToastServiceException(NegativeDurationExceptionMessage);
        }

        Guid toastId = Guid.Empty;
        bool queued = false;
        bool shouldRaiseEvent = false;

        lock (_lock)
        {
            if (Dedup)
            {
                var dedupKey = GetDedupKey(message);
                if (TryUpdateExistingToastLocked(dedupKey, effectiveDurationMs, out toastId, out queued))
                {
                    shouldRaiseEvent = !queued;
                    if (queued)
                    {
                        _logger.LogInformation("Deduplicated queued toast updated with ID: {ToastId}", toastId);
                    }
                    else
                    {
                        _logger.LogInformation("Deduplicated toast updated with ID: {ToastId}", toastId);
                    }
                }
            }

            if (!shouldRaiseEvent && toastId == Guid.Empty)
            {
                // Create new toast
                toastId = Guid.NewGuid();
                var toast = new ToastMessage(toastId, message, type, effectiveDurationMs, icon);
                queued = _maxVisibleToasts > 0 && _toasts.Count >= _maxVisibleToasts;
                if (queued)
                {
                    _pendingToasts.Enqueue(toast);
                }
                else
                {
                    _toasts.Add(toast);
                }

                // Update cache with actual ID
                if (Dedup && !queued)
                {
                    _dedupCache[GetDedupKey(message)] = toastId;
                }

                if (!queued && effectiveDurationMs > 0)
                    ScheduleExpiryLocked(toastId, Environment.TickCount64 + effectiveDurationMs);

                shouldRaiseEvent = !queued;
            }
        }

        if (queued)
        {
            _logger.LogInformation("Toast queued successfully with ID: {ToastId}", toastId);
            return;
        }

        _logger.LogInformation("Toast added successfully with ID: {ToastId}", toastId);
        if (shouldRaiseEvent)
            InvokeToastsChanged();
    }

    /// <inheritdoc/>
    public void Dismiss(Guid id)
    {
        _logger.LogDebug("Dismissing toast with ID: {ToastId}", id);

        bool removed;
        lock (_lock)
        {
            removed = RemoveToastLocked(id);
            if (removed)
                PromotePendingLocked(1);
        }

        if (!removed)
            return;

        _logger.LogInformation("Toast dismissed successfully with ID: {ToastId}", id);
        InvokeToastsChanged();
    }

    /// <inheritdoc/>
    public void DismissAll()
    {
        _logger.LogDebug("Dismissing all toasts");

        lock (_lock)
        {
            _toasts.Clear();
            _pendingToasts.Clear();
            _expiries.Clear();
            RecomputeNextExpiryLocked();
            if (Dedup)
            {
                _dedupCache.Clear();
            }
        }

        _logger.LogInformation("All toasts dismissed successfully");
        InvokeToastsChanged();
    }

    /// <summary>Removes a toast and its expiry. Must be called under <see cref="_lock"/>.</summary>
    private bool RemoveToastLocked(Guid id)
    {
        _expiries.Remove(id);
        var toastToRemove = _toasts.FirstOrDefault(t => t.Id == id);
        if (_toasts.RemoveAll(t => t.Id == id) == 0)
            return false;

        if (Dedup && toastToRemove != null)
        {
            var dedupKey = GetDedupKey(toastToRemove.Message);
            if (_dedupCache.TryGetValue(dedupKey, out var cachedId)
                && cachedId == id
                && !_toasts.Any(t => GetDedupKey(t.Message) == dedupKey))
            {
                _dedupCache.Remove(dedupKey);
            }
        }

        return true;
    }

    /// <summary>Moves up to <paramref name="slots"/> queued toasts into the visible list. Must be called under <see cref="_lock"/>.</summary>
    private void PromotePendingLocked(int slots)
    {
        for (var i = 0; i < slots && _pendingToasts.Count > 0; i++)
        {
            var promotedToast = _pendingToasts.Dequeue();
            _toasts.Add(promotedToast);
            if (Dedup)
                _dedupCache[GetDedupKey(promotedToast.Message)] = promotedToast.Id;
            if (promotedToast.DurationMs > 0)
                ScheduleExpiryLocked(promotedToast.Id, Environment.TickCount64 + promotedToast.DurationMs);
        }
    }

    /// <summary>Sets a toast's deadline (unpaused) and arms the shared timer if it is now the earliest. Must be called under <see cref="_lock"/>.</summary>
    private void ScheduleExpiryLocked(Guid id, long dueTick)
    {
        _expiries[id] = new Expiry(dueTick, Paused: false, RemainingMs: dueTick - Environment.TickCount64);
        if (dueTick < _nextDueTick)
        {
            _nextDueTick = dueTick;
            if (!_disposed)
                _expiryTimer.Change(Math.Max(0, dueTick - Environment.TickCount64), Timeout.Infinite);
        }
    }

    /// <summary>Recomputes the earliest unpaused deadline and re-arms the shared timer. Must be called under <see cref="_lock"/>.</summary>
    private void RecomputeNextExpiryLocked()
    {
        var next = long.MaxValue;
        foreach (var expiry in _expiries.Values)
        {
            if (!expiry.Paused && expiry.DueTick < next)
                next = expiry.DueTick;
        }

        _nextDueTick = next;
        if (_disposed)
            return;

        if (next == long.MaxValue)
            _expiryTimer.Change(Timeout.Infinite, Timeout.Infinite);
        else
            _expiryTimer.Change(Math.Max(0, next - Environment.TickCount64), Timeout.Infinite);
    }

    /// <summary>
    /// Single timer callback: dismisses every unpaused toast whose deadline has passed in one pass,
    /// promotes queued toasts into the freed slots, re-arms the timer, and raises
    /// <see cref="ToastsChanged"/> once if anything was removed.
    /// </summary>
    private void OnExpiryTimerElapsed(object? state)
    {
        var expired = 0;
        lock (_lock)
        {
            if (_disposed)
                return;

            var now = Environment.TickCount64;
            _expiredIds.Clear();
            foreach (var (id, expiry) in _expiries)
            {
                if (!expiry.Paused && expiry.DueTick <= now)
                    _expiredIds.Add(id);
            }

            foreach (var id in _expiredIds)
            {
                if (RemoveToastLocked(id))
                {
                    expired++;
                    _logger.LogInformation("Toast auto-dismissed with ID: {ToastId}", id);
                }
            }

            PromotePendingLocked(expired);
            RecomputeNextExpiryLocked();
        }

        if (expired > 0)
            InvokeToastsChanged();
    }

    /// <summary>
    /// Tries to update an existing toast (visible or pending) with the same dedup key.
    /// Returns true if updated, and sets toastId/queued to the updated toast's info.
    /// Must be called under <see cref="_lock"/>.
    /// </summary>
    private bool TryUpdateExistingToastLocked(string dedupKey, int durationMs, out Guid toastId, out bool queued)
    {
        toastId = Guid.Empty;
        queued = false;

        // Check visible toasts first
        if (_dedupCache.TryGetValue(dedupKey, out var cachedId))
        {
            var existingToast = _toasts.FirstOrDefault(t => t.Id == cachedId);
            if (existingToast != null)
            {
                var updatedToast = existingToast with { Count = existingToast.Count + 1 };
                _toasts.Remove(existingToast);
                _toasts.Add(updatedToast);

                if (durationMs > 0)
                    ScheduleExpiryLocked(updatedToast.Id, Environment.TickCount64 + durationMs);

                toastId = updatedToast.Id;
                return true;
            }
        }

        // Check pending toasts for dedup match
        var pendingToast = _pendingToasts.FirstOrDefault(t => GetDedupKey(t.Message) == dedupKey);
        if (pendingToast != null)
        {
            // Update the pending toast's count
            var updatedPending = pendingToast with { Count = pendingToast.Count + 1 };
            // Queue is FIFO, so we need to rebuild it
            var newQueue = new Queue<ToastMessage>();
            foreach (var t in _pendingToasts)
            {
                if (t.Id == pendingToast.Id)
                    newQueue.Enqueue(updatedPending);
                else
                    newQueue.Enqueue(t);
            }
            _pendingToasts.Clear();
            foreach (var t in newQueue)
                _pendingToasts.Enqueue(t);

            toastId = pendingToast.Id;
            queued = true;
            return true;
        }

        return false;
    }

    private static string GetDedupKey(string message) => message.Trim();

    /// <summary>
    /// Pauses the auto-dismiss timer for a specific toast.
    /// </summary>
    /// <param name="id">The ID of the toast to pause.</param>
    public void PauseTimer(Guid id)
    {
        lock (_lock)
        {
            if (_expiries.TryGetValue(id, out var expiry))
            {
                _expiries[id] = expiry with { Paused = true, RemainingMs = Math.Max(0, expiry.DueTick - Environment.TickCount64) };
                RecomputeNextExpiryLocked();
                _logger.LogDebug("Paused toast timer for ID: {ToastId}", id);
            }
        }
    }

    /// <summary>
    /// Resumes the auto-dismiss timer for a specific toast.
    /// </summary>
    /// <param name="id">The ID of the toast to resume.</param>
    /// <param name="remainingMs">The remaining time in milliseconds.</param>
    public void ResumeTimer(Guid id, double remainingMs)
    {
        lock (_lock)
        {
            if (_expiries.TryGetValue(id, out var expiry))
            {
                var newRemainingMs = Math.Min(expiry.RemainingMs, remainingMs);
                ScheduleExpiryLocked(id, Environment.TickCount64 + (long)Math.Ceiling(newRemainingMs));
                _logger.LogDebug("Resumed toast timer for ID: {ToastId} with {RemainingMs}ms remaining", id, newRemainingMs);
            }
        }
    }

    private void InvokeToastsChanged()
    {
        Action? handler;
        lock (_eventLock)
        {
            handler = ToastsChanged;
        }
        handler?.Invoke();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _expiries.Clear();
        }

        _expiryTimer.Dispose();
    }
}
