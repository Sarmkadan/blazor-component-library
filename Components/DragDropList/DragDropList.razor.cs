namespace BlazorComponentLibrary.Components.DragDropList;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

/// <summary>
/// A reorderable list component that uses the HTML5 Drag and Drop API.
/// Users grab any row by its handle and drop it at the desired position.
/// The keyboard can reorder rows too: Tab to a row, press Space or Enter to grab it, move it with
/// ArrowUp and ArrowDown, then press Space or Enter to drop it or Escape to cancel.
/// The <see cref="ItemsChanged"/> callback fires with the fully reordered list so the
/// parent component can persist the new order without computing a diff.
/// </summary>
/// <typeparam name="TItem">The type of each list item.</typeparam>
public sealed partial class DragDropList<TItem> : LibraryComponentBase, IDragDropList<TItem>
{
    internal int _draggingIndex = -1;
    internal int _dragOverIndex = -1;
    internal string? _dragOverListGroup;

    private int _keyboardGrabIndex = -1;
    private int _keyboardGrabStartIndex = -1;
    private List<TItem>? _keyboardGrabOrigin;
    private int _focusableIndex;
    private int? _pendingFocusIndex;
    private string _liveMessage = string.Empty;
    private ElementReference[] _itemElements = [];

    /// <summary>
    /// Gets or sets the group name that this list belongs to.
    /// Items can only be dropped into lists sharing the same Group name.
    /// </summary>
    [Parameter]
    public string? Group { get; set; }

    /// <inheritdoc/>
    [Parameter]
    public IList<TItem> Items { get; set; } = new List<TItem>();

    /// <inheritdoc/>
    [Parameter]
    public RenderFragment<TItem> ItemTemplate { get; set; } = default!;

    /// <inheritdoc/>
    [Parameter]
    public EventCallback<IList<TItem>> ItemsChanged { get; set; }

    /// <inheritdoc/>
    [Parameter]
    public bool Enabled { get; set; } = true;

    private string? RootClass => BuildCssClass("bcl-dnd-list");

    internal IEnumerable<(TItem item, int index)> IndexedItems =>
        Items.Select((item, i) => (item, i));

    internal void HandleDragStart(int index)
    {
        if (!Enabled) return;
        _draggingIndex = index;
    }

    internal void HandleDragOver(int index, string? dragOverListGroup)
    {
        if (!Enabled || _draggingIndex < 0) return;
        _dragOverIndex = index;
        _dragOverListGroup = dragOverListGroup;
    }

    internal async Task HandleDrop()
    {
        if (!Enabled || _draggingIndex < 0 || _dragOverIndex < 0 ||
            _draggingIndex == _dragOverIndex)
        {
            ResetDragState();
            return;
        }

        // Check if the drop is allowed (same group or no group specified)
        if (Group != null && _dragOverListGroup != null && !string.Equals(Group, _dragOverListGroup, StringComparison.Ordinal))
        {
            ResetDragState();
            return;
        }

        var reordered = Reorder(Items, _draggingIndex, _dragOverIndex);
        ResetDragState();

        Items = reordered;
        StateHasChanged();

        if (ItemsChanged.HasDelegate)
            await ItemsChanged.InvokeAsync(reordered);
    }

    internal void HandleDragEnd() => ResetDragState();

    /// <inheritdoc/>
    protected override void OnParametersSet()
    {
        if (_itemElements.Length != Items.Count)
            Array.Resize(ref _itemElements, Items.Count);
        if (_focusableIndex >= Items.Count)
            _focusableIndex = Math.Max(0, Items.Count - 1);
    }

    /// <inheritdoc/>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_pendingFocusIndex is not { } index)
            return;

        _pendingFocusIndex = null;
        if (index < _itemElements.Length)
            await _itemElements[index].FocusAsync();
    }

    /// <summary>
    /// Handles a key press on the row at <paramref name="index"/> and implements keyboard reordering.
    /// With no row grabbed, Space, Spacebar or Enter grabs that row, and ArrowUp or ArrowDown moves focus to the
    /// neighbouring row without changing the order. While a row is grabbed, ArrowUp and ArrowDown move it by one
    /// position (no wrapping: a move past either end is ignored), Space or Enter drops it where it is, and Escape
    /// restores the order captured when it was grabbed. Keys are ignored when <see cref="Enabled"/> is false.
    /// </summary>
    /// <remarks>
    /// <see cref="ItemsChanged"/> fires once per single-step move, not once per drop, so the parent always holds
    /// the order the user sees. Escape raises it once more with the restored order, but only if at least one step
    /// was taken. Dropping raises nothing extra because the last step already did.
    /// Space and Enter also prevent the default action while a row is grabbed, so pressing them does not scroll the page.
    /// </remarks>
    /// <param name="index">The zero-based position of the row that received the key press.</param>
    /// <param name="e">The keyboard event describing the key pressed.</param>
    internal async Task HandleKeyDownAsync(int index, KeyboardEventArgs e)
    {
        if (!Enabled)
        {
            ClearKeyboardGrab();
            return;
        }

        if (_keyboardGrabIndex < 0)
        {
            switch (e.Key)
            {
                case " " or "Spacebar" or "Enter":
                    BeginKeyboardGrab(index);
                    break;
                case "ArrowUp":
                    FocusItem(index - 1);
                    break;
                case "ArrowDown":
                    FocusItem(index + 1);
                    break;
            }
            return;
        }

        if (_keyboardGrabIndex >= Items.Count)
        {
            ClearKeyboardGrab();
            return;
        }

        switch (e.Key)
        {
            case " " or "Spacebar" or "Enter":
                _liveMessage = $"Item dropped at position {_keyboardGrabIndex + 1} of {Items.Count}.";
                ClearKeyboardGrab();
                break;
            case "Escape" or "Esc":
                await CancelKeyboardGrabAsync();
                break;
            case "ArrowUp":
                await MoveGrabbedItemAsync(_keyboardGrabIndex - 1);
                break;
            case "ArrowDown":
                await MoveGrabbedItemAsync(_keyboardGrabIndex + 1);
                break;
        }
    }

    private void HandleItemFocus(int index) => _focusableIndex = index;

    private void BeginKeyboardGrab(int index)
    {
        _keyboardGrabIndex = index;
        _keyboardGrabStartIndex = index;
        _keyboardGrabOrigin = new List<TItem>(Items);
        _focusableIndex = index;
        _liveMessage = $"Item grabbed at position {index + 1} of {Items.Count}. " +
            "Use the arrow keys to move it, Space or Enter to drop it, or Escape to cancel.";
    }

    private async Task MoveGrabbedItemAsync(int target)
    {
        if (target < 0 || target >= Items.Count)
            return;

        Items = Reorder(Items, _keyboardGrabIndex, target);
        _keyboardGrabIndex = target;
        _focusableIndex = target;
        _pendingFocusIndex = target;
        _liveMessage = $"Item moved to position {target + 1} of {Items.Count}.";

        if (ItemsChanged.HasDelegate)
            await ItemsChanged.InvokeAsync(Items);
    }

    private async Task CancelKeyboardGrabAsync()
    {
        if (_keyboardGrabOrigin is not { } origin)
        {
            ClearKeyboardGrab();
            return;
        }

        var changed = !origin.SequenceEqual(Items);
        var restoredIndex = _keyboardGrabStartIndex;
        ClearKeyboardGrab();

        Items = origin;
        _focusableIndex = restoredIndex;
        _pendingFocusIndex = restoredIndex;
        _liveMessage = $"Move cancelled. Item returned to position {restoredIndex + 1} of {Items.Count}.";

        if (changed && ItemsChanged.HasDelegate)
            await ItemsChanged.InvokeAsync(Items);
    }

    private void FocusItem(int target)
    {
        if (target < 0 || target >= Items.Count)
            return;

        _focusableIndex = target;
        _pendingFocusIndex = target;
    }

    private void ClearKeyboardGrab()
    {
        _keyboardGrabIndex = -1;
        _keyboardGrabStartIndex = -1;
        _keyboardGrabOrigin = null;
    }

    private void ResetDragState()
    {
        _draggingIndex = -1;
        _dragOverIndex = -1;
        _dragOverListGroup = null;
    }

    /// <summary>
    /// Returns a new list with the item originally at <paramref name="fromIndex"/>
    /// moved to <paramref name="toIndex"/>. The source list is not mutated.
    /// </summary>
    /// <param name="source">The source list.</param>
    /// <param name="fromIndex">Zero-based index of the item to move.</param>
    /// <param name="toIndex">Zero-based target index after the move.</param>
    /// <returns>A new <see cref="List{T}"/> reflecting the reordered items.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="fromIndex"/> or <paramref name="toIndex"/> is outside the bounds of <paramref name="source"/>.
    /// </exception>
    public static List<TItem> Reorder(IList<TItem> source, int fromIndex, int toIndex)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (fromIndex < 0 || fromIndex >= source.Count)
            throw new ArgumentOutOfRangeException(nameof(fromIndex));
        if (toIndex < 0 || toIndex >= source.Count)
            throw new ArgumentOutOfRangeException(nameof(toIndex));

        var list = new List<TItem>(source);
        var item = list[fromIndex];
        list.RemoveAt(fromIndex);
        list.Insert(toIndex, item);
        return list;
    }
}
