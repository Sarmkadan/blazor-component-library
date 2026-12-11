namespace BlazorComponentLibrary.Components.DataTable;

using BlazorComponentLibrary.Exceptions;
using Microsoft.AspNetCore.Components;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;

public enum SortDirection
{
    Ascending,
    Descending
}

/// <summary>
/// Compares two objects in a null-safe manner, placing nulls last.
/// </summary>
public sealed class NullSafeComparer : IComparer<object?>
{
    public static readonly NullSafeComparer Instance = new();

    /// <summary>
    /// Compares two objects, treating nulls as greater than any non-null value.
    /// </summary>
    /// <param name="x">The first object to compare.</param>
    /// <param name="y">The second object to compare.</param>
    /// <returns>A signed integer indicating the relative order of the two objects.</returns>
    public int Compare(object? x, object? y)
    {
        if (x is null && y is null) return 0;
        if (x is null) return 1;
        if (y is null) return -1;
        if (x is IComparable cx) return cx.CompareTo(y);
        return string.Compare(x.ToString(), y.ToString(), StringComparison.Ordinal);
    }
}

/// <summary>
/// Describes the page of rows that a <see cref="DataTableItemsProvider{TItem}"/> must return.
/// </summary>
/// <param name="StartIndex">Zero-based index of the first requested row in the sorted sequence. Always a multiple of <paramref name="Count"/>.</param>
/// <param name="Count">Number of rows requested, equal to the table's <see cref="DataTable{TItem}.PageSize"/> at request time. The provider may return fewer at the end of the data.</param>
/// <param name="SortProperty">Name of the public property of the row type to sort by, or null for the source's natural order.</param>
/// <param name="SortDirection">Direction of the sort. Meaningful only when <paramref name="SortProperty"/> is not null.</param>
public sealed record DataTableItemsRequest(int StartIndex, int Count, string? SortProperty, SortDirection SortDirection);

/// <summary>
/// The page of rows and the total row count returned by a <see cref="DataTableItemsProvider{TItem}"/>.
/// </summary>
/// <typeparam name="TItem">The type of the row items.</typeparam>
/// <param name="Items">The rows of the requested page, already sorted and windowed. Must not be null.</param>
/// <param name="TotalCount">Number of rows across all pages, before windowing. Must be non-negative.</param>
public sealed record DataTableItemsResult<TItem>(IReadOnlyList<TItem> Items, int TotalCount);

/// <summary>
/// Asynchronously supplies one page of rows to a <see cref="DataTable{TItem}"/>, so that paging and
/// sorting can run against a remote source. The table calls it when <see cref="DataTable{TItem}.ItemsProvider"/>
/// or <see cref="DataTable{TItem}.PageSize"/> changes, and from <see cref="DataTable{TItem}.GoToPageAsync"/>
/// and <see cref="DataTable{TItem}.SortByAsync"/>.
/// </summary>
/// <typeparam name="TItem">The type of the row items.</typeparam>
/// <param name="request">Describes the page to return.</param>
/// <returns>The rows of the requested page and the total row count.</returns>
public delegate Task<DataTableItemsResult<TItem>> DataTableItemsProvider<TItem>(DataTableItemsRequest request);

public sealed partial class DataTable<TItem> : LibraryComponentBase, IDataTable<TItem>, IDisposable, IAsyncDisposable
{
    private IEnumerable<TItem> _data = Enumerable.Empty<TItem>();
    private List<TItem> _currentViewData = new();
    private readonly SortState<TItem> _sortState = new();
    private ISet<string> _hiddenColumns = new HashSet<string>();
    private ISet<TItem> _selectedItems = new HashSet<TItem>();
    private TItem? _lastSelectedItem;
    private int _dataVersion = 0;
    private int _sortVersion = 0;
    private int _pageVersion = 0;
    private int _selectionVersion = 0;
    private int _filterVersion = 0;
    private bool _disposed;
    private int _maxRows = 5000;
    private int _virtualizationThreshold = 500;
    private bool _useVirtualization;
    private (int PageSize, bool EnableVirtualization, int VirtualizationThreshold, int MaxRows) _lastViewInputs = (10, false, 500, 5000);
    private DataTableItemsProvider<TItem>? _loadedProvider;
    private int _loadedPageSize;
    private int _pageSize = 10;
    private int _pageIndex;
    private int _localRowCount;
    private string? _sortProperty;
    private SortDirection _sortPropertyDirection = SortDirection.Ascending;
    private int _providerRequestVersion;
    private int? _totalCount;

    // Cache for compiled property accessors to avoid reflection per cell render
    private static readonly ConcurrentDictionary<(Type ItemType, string PropertyName), Func<object, object?>> _propertyAccessorCache = new();
    private static readonly ConcurrentDictionary<(Type ItemType, string PropertyName), Action<object, object?>> _propertySetterCache = new();

    /// <summary>
    /// Gets the value of a property from an item using a cached compiled delegate.
    /// </summary>
    /// <param name="item">The item to get the property from.</param>
    /// <param name="propertyName">The name of the property to access.</param>
    /// <returns>The property value, or null if the property doesn't exist.</returns>
    private static object? GetPropertyValue(TItem item, string propertyName)
    {
        if (item == null)
        {
            return null;
        }

        var cacheKey = (typeof(TItem), propertyName);
        if (!_propertyAccessorCache.TryGetValue(cacheKey, out var accessor))
        {
            accessor = CreatePropertyAccessor(typeof(TItem), propertyName);
            _propertyAccessorCache.TryAdd(cacheKey, accessor);
        }

        return accessor(item);
    }

    /// <summary>
    /// Creates a compiled delegate to access a property value.
    /// </summary>
    /// <param name="itemType">The type of the item.</param>
    /// <param name="propertyName">The name of the property to access.</param>
    /// <returns>A compiled delegate to retrieve the property value.</returns>
    private static Func<object, object?> CreatePropertyAccessor(Type itemType, string propertyName)
    {
        var propertyInfo = itemType.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (propertyInfo == null)
        {
            return _ => null;
        }

        var param = Expression.Parameter(typeof(object), "item");
        var castParam = Expression.Convert(param, itemType);
        var access = Expression.Property(castParam, propertyInfo);
        var convert = Expression.Convert(access, typeof(object));
        var lambda = Expression.Lambda<Func<object, object?>>(convert, param);

        return lambda.Compile();
    }

    /// <summary>
    /// Sets the value of a property on an item using a cached compiled delegate.
    /// </summary>
    /// <param name="item">The item to set the property on.</param>
    /// <param name="propertyName">The name of the property to set.</param>
    /// <param name="value">The value to set.</param>
    private static void SetPropertyValue(TItem item, string propertyName, object? value)
    {
        if (item == null)
        {
            return;
        }

        var cacheKey = (typeof(TItem), propertyName);
        if (!_propertySetterCache.TryGetValue(cacheKey, out var setter))
        {
            setter = CreatePropertySetter(typeof(TItem), propertyName);
            _propertySetterCache.TryAdd(cacheKey, setter);
        }

        setter(item, value);
    }

    /// <summary>
    /// Creates a compiled delegate to set a property value.
    /// </summary>
    /// <param name="itemType">The type of the item.</param>
    /// <param name="propertyName">The name of the property to set.</param>
    /// <returns>A compiled delegate to set the property value.</returns>
    private static Action<object, object?> CreatePropertySetter(Type itemType, string propertyName)
    {
        var propertyInfo = itemType.GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase);
        if (propertyInfo == null || !propertyInfo.CanWrite)
        {
            return (_, _) => { };
        }

        var paramItem = Expression.Parameter(typeof(object), "item");
        var paramValue = Expression.Parameter(typeof(object), "value");
        var castItem = Expression.Convert(paramItem, itemType);
        var castValue = Expression.Convert(paramValue, propertyInfo.PropertyType);
        var assign = Expression.Assign(Expression.Property(castItem, propertyInfo), castValue);
        var lambda = Expression.Lambda<Action<object, object?>>(assign, paramItem, paramValue);

        return lambda.Compile();
    }

    /// <summary>
    /// Gets or sets the custom header content for the table.
    /// </summary>
    [Parameter]
    public RenderFragment TableHeader { get; set; } = null!;

    /// <summary>
    /// Gets or sets the template used to render each row.
    /// </summary>
    [Parameter]
    public RenderFragment<TItem> RowTemplate { get; set; } = null!;

    /// <summary>
    /// Gets or sets the callback invoked when a row is clicked.
    /// </summary>
    [Parameter]
    public EventCallback<TItem> OnRowClick { get; set; }

    /// <summary>
    /// Gets or sets the template displayed when the table has no data.
    /// </summary>
    [Parameter]
    public RenderFragment? EmptyTemplate { get; set; } = EmptyContent;

    /// <summary>
    /// Gets or sets a value indicating whether column sorting is enabled.
    /// </summary>
    [Parameter]
    public bool IsSortable { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether row filtering is enabled.
    /// </summary>
    [Parameter]
    public bool IsFilterable { get; set; } = false;

    /// <summary>
    /// Gets or sets the number of items displayed per page when virtualization is disabled.
    /// Changing it clamps <see cref="PageIndex"/> to the last page when the page count drops.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is zero or negative.</exception>
    [Parameter]
    public int PageSize
    {
        get => _pageSize;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _pageSize = value;
        }
    }

    /// <summary>
    /// When true, uses Blazor's Virtualize component to render only visible rows,
    /// enabling efficient display of large datasets (thousands of rows) without
    /// layout thrashing. Pagination is disabled when virtualization is active.
    /// </summary>
    [Parameter]
    public bool EnableVirtualization { get; set; } = false;

    /// <summary>
    /// Gets or sets the maximum number of rows the table accepts. <see cref="SetData"/> and
    /// <see cref="Refresh"/> throw a <see cref="DataTableException"/> when the source holds more,
    /// instead of silently truncating it or rendering an unbounded DOM. Defaults to 5000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is zero or negative.</exception>
    [Parameter]
    public int MaxRows
    {
        get => _maxRows;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _maxRows = value;
        }
    }

    /// <summary>
    /// Gets or sets the number of rows above which the table renders through Blazor's Virtualize
    /// component even when <see cref="EnableVirtualization"/> is false. It applies when a single
    /// non-virtualized page would render more rows than this value, so a large <see cref="PageSize"/>
    /// cannot put thousands of rows into the DOM at once. Defaults to 500.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is negative.</exception>
    [Parameter]
    public int VirtualizationThreshold
    {
        get => _virtualizationThreshold;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _virtualizationThreshold = value;
        }
    }

    /// <summary>
    /// Gets or sets the names of columns that should be hidden.
    /// </summary>
    [Parameter]
    public ISet<string> HiddenColumns
    {
        get => _hiddenColumns;
        set => _hiddenColumns = value ?? new HashSet<string>();
    }

    /// <summary>
    /// Gets or sets a value indicating whether row selection is enabled. When enabled, clicking a
    /// row toggles its selection (or, when the Shift key is held, selects the contiguous range
    /// between the last clicked row and the current one) before <see cref="OnRowClick"/> is invoked.
    /// </summary>
    [Parameter]
    public bool EnableSelection { get; set; } = false;

    /// <summary>
    /// Gets or sets the currently selected items. Assigning a new set replaces the current
    /// selection outright.
    /// </summary>
    [Parameter]
    public ISet<TItem> SelectedItems
    {
        get => _selectedItems;
        set => _selectedItems = value ?? new HashSet<TItem>();
    }

    /// <summary>
    /// Gets or sets the callback invoked once per selection change - including once for an
    /// entire Shift-click range - with the resulting set of selected items.
    /// </summary>
    [Parameter]
    public EventCallback<ISet<TItem>> SelectedItemsChanged { get; set; }

    /// <summary>
    /// Gets or sets an asynchronous data source that replaces <see cref="SetData"/> as the source of rows.
    /// Each page is requested with a <see cref="DataTableItemsRequest"/>; changing this delegate or
    /// <see cref="PageSize"/> reloads the first page. While set, <see cref="SetData"/>, <see cref="Refresh"/>,
    /// <see cref="SortBy"/>, <see cref="AddSortKey"/> and <see cref="ClearSort"/> do not change the view;
    /// use <see cref="GoToPageAsync"/> and <see cref="SortByAsync"/> instead. <see cref="MaxRows"/> and
    /// <see cref="EnableVirtualization"/> do not apply to provider results. Leave null to use <see cref="SetData"/>.
    /// </summary>
    [Parameter]
    public DataTableItemsProvider<TItem>? ItemsProvider { get; set; }

    /// <summary>
    /// Gets the zero-based index of the page currently shown. Always 0 while virtualization renders the whole sorted set.
    /// </summary>
    public int PageIndex => _pageIndex;

    /// <summary>
    /// Gets the number of pages at <see cref="PageSize"/> rows per page. It is 0 when there are no rows, or when a
    /// provider is set and has not responded yet, and 1 while virtualization renders the whole sorted set.
    /// </summary>
    public int PageCount
    {
        get
        {
            var rows = TotalCount ?? 0;
            if (rows == 0)
            {
                return 0;
            }

            if (_useVirtualization)
            {
                return 1;
            }

            return rows / PageSize + (rows % PageSize == 0 ? 0 : 1);
        }
    }

    /// <summary>
    /// Gets the total number of rows across all pages. Without <see cref="ItemsProvider"/> it is the row count of the
    /// data passed to <see cref="SetData"/> (0 before any data). With a provider it is the count from the most recent
    /// response, or null before the first response.
    /// </summary>
    public int? TotalCount => ItemsProvider is null ? _localRowCount : _totalCount;

    /// <summary>
    /// Raised with the new zero-based page index whenever the page changes, including when <see cref="SetData"/>,
    /// <see cref="PageSize"/>, a sort or a provider reload moves the table to a different page. Not raised when the index stays the same.
    /// </summary>
    [Parameter]
    public EventCallback<int> PageIndexChanged { get; set; }

    /// <summary>
    /// Sets the data source for the data table.
    /// </summary>
    /// <param name="data">The enumerable collection of data items.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="data"/> is null.</exception>
    /// <exception cref="DataTableException">Thrown when <paramref name="data"/> holds more than <see cref="MaxRows"/> items. The previous data is kept.</exception>
    public void SetData(IEnumerable<TItem> data)
    {
        ArgumentNullException.ThrowIfNull(data);
        DataTableValidation.EnsureWithinMaxRows(data, MaxRows);
        var previousPageIndex = _pageIndex;
        _data = data;
        _dataVersion++;
        _sortState.SetData(data);
        ApplyView();
        NotifyStateChanged();
        _ = NotifyPageIndexChangedAsync(previousPageIndex);
    }

    /// <summary>
    /// Refreshes the data table, re-rendering its content. Re-checks the bound source against
    /// <see cref="MaxRows"/>, since a live collection may have grown since <see cref="SetData"/>.
    /// </summary>
    /// <exception cref="DataTableException">Thrown when the bound source holds more than <see cref="MaxRows"/> items.</exception>
    public void Refresh()
    {
        DataTableValidation.EnsureWithinMaxRows(_data, MaxRows);
        var previousPageIndex = _pageIndex;
        ApplyView();
        NotifyStateChanged();
        _ = NotifyPageIndexChangedAsync(previousPageIndex);
    }

    /// <summary>
    /// Sorts the data table by the specified key selector. Null values are placed last,
    /// preventing NullReferenceException when columns contain null entries.
    /// </summary>
    /// <param name="keySelector">A function that extracts the sort key from a row item.</param>
    /// <param name="direction">The sort direction.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="keySelector"/> is null.</exception>
    public void SortBy(Func<TItem, object?> keySelector, SortDirection direction = SortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        var previousPageIndex = _pageIndex;
        _sortState.SortBy(keySelector, direction);
        _sortVersion++;
        ResetLocalPageForSort();
        ApplyView();
        NotifyStateChanged();
        _ = NotifyPageIndexChangedAsync(previousPageIndex);
    }

    /// <summary>
    /// Adds a secondary sort key to the existing sort keys.
    /// </summary>
    /// <param name="keySelector">A function that extracts the sort key from a row item.</param>
    /// <param name="direction">The sort direction.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="keySelector"/> is null.</exception>
    public void AddSortKey(Func<TItem, object?> keySelector, SortDirection direction = SortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        _sortState.AddSortKey(keySelector, direction);
        _sortVersion++;
        ApplyView();
        NotifyStateChanged();
    }

    /// <summary>
    /// Clears all sort keys and returns to the original data order.
    /// </summary>
    public void ClearSort()
    {
        var previousPageIndex = _pageIndex;
        _sortState.ClearSort();
        _sortVersion++;
        ResetLocalPageForSort();
        ApplyView();
        NotifyStateChanged();
        _ = NotifyPageIndexChangedAsync(previousPageIndex);
    }

    /// <summary>
    /// Moves to the page at <paramref name="pageIndex"/>. Without <see cref="ItemsProvider"/> the page is cut from the rows
    /// given to <see cref="SetData"/>, and an index past the last page is clamped to it. With a provider the page is requested
    /// from it. Has no effect while virtualization renders the whole sorted set. Raises <see cref="PageIndexChanged"/> when the page changes.
    /// </summary>
    /// <param name="pageIndex">The zero-based index of the page to show.</param>
    /// <returns>A task that completes when the page has been shown (local data) or loaded and rendered (provider).</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pageIndex"/> is negative.</exception>
    public Task GoToPageAsync(int pageIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);

        return ItemsProvider is { } provider
            ? LoadRemotePageAsync(provider, pageIndex)
            : GoToLocalPageAsync(pageIndex);
    }

    /// <summary>
    /// Sorts the rows served by <see cref="ItemsProvider"/> by a property of the row type, and loads the first page.
    /// The provider performs the sort; the table only passes the property name and direction in the request.
    /// </summary>
    /// <param name="propertyName">The name of the public property of the row type to sort by.</param>
    /// <param name="direction">The sort direction.</param>
    /// <returns>A task that completes when the first page has been loaded and rendered.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="propertyName"/> is null or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="ItemsProvider"/> is null.</exception>
    public Task SortByAsync(string propertyName, SortDirection direction = SortDirection.Ascending)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        var provider = RequireItemsProvider();

        _sortProperty = propertyName;
        _sortPropertyDirection = direction;
        return LoadRemotePageAsync(provider, 0);
    }

    /// <summary>
    /// Toggles the visibility of a column by name.
    /// If the column is currently hidden, it will be shown. If it is currently shown, it will be hidden.
    /// </summary>
    /// <param name="columnName">The name of the column to toggle.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="columnName"/> is null or whitespace.</exception>
    public void ToggleColumn(string columnName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnName);

        if (_hiddenColumns.Contains(columnName))
        {
            _hiddenColumns.Remove(columnName);
        }
        else
        {
            _hiddenColumns.Add(columnName);
        }

        _pageVersion++;
        ApplyView();
        NotifyStateChanged();
    }

    /// <summary>
    /// Notifies the component that its state has changed.
    /// </summary>
    private void NotifyStateChanged()
    {
        try
        {
            StateHasChanged();
        }
        catch (InvalidOperationException)
        {
            // Ignore if component not yet initialized (e.g. during benchmark setup)
        }
    }

    protected override void OnParametersSet()
    {
        base.OnParametersSet();

        // Only re-project the view when an input that shapes it actually changes
        var viewInputs = (PageSize, EnableVirtualization, VirtualizationThreshold, MaxRows);
        var previousPageIndex = _pageIndex;

        // Switching from a provider back to SetData: the local view must be projected again.
        var providerRemoved = ItemsProvider is null && _loadedProvider is not null;
        if (providerRemoved)
        {
            _loadedProvider = null;
            _totalCount = null;
            _pageIndex = 0;
        }

        if (viewInputs != _lastViewInputs || providerRemoved)
        {
            if (MaxRows != _lastViewInputs.MaxRows)
            {
                DataTableValidation.EnsureWithinMaxRows(_data, MaxRows);
            }

            _lastViewInputs = viewInputs;
            _pageVersion++;
            ApplyView();
        }

        _ = NotifyPageIndexChangedAsync(previousPageIndex);
    }

    /// <inheritdoc/>
    protected override async Task OnParametersSetAsync()
    {
        await base.OnParametersSetAsync();

        if (ItemsProvider is not { } provider)
        {
            return;
        }

        if (Equals(provider, _loadedProvider) && PageSize == _loadedPageSize)
        {
            return;
        }

        _loadedProvider = provider;
        _loadedPageSize = PageSize;
        await LoadRemotePageAsync(provider, 0);
    }

    /// <summary>
    /// Determines whether the component should re-render based on internal state version stamps.
    /// Prevents unnecessary renders by caching the projected view and only invalidating when
    /// data, sort, filter, or selection state changes.
    /// </summary>
    /// <returns><see langword="true"/> if the component should render; otherwise, <see langword="false"/>.</returns>
    protected override bool ShouldRender()
    {
        // Track the version stamps at the time of last successful render
        if (_lastRenderDataVersion == _dataVersion &&
            _lastRenderSortVersion == _sortVersion &&
            _lastRenderPageVersion == _pageVersion &&
            _lastRenderSelectionVersion == _selectionVersion &&
            _lastRenderFilterVersion == _filterVersion)
        {
            return false;
        }

        // Update the last rendered version stamps
        _lastRenderDataVersion = _dataVersion;
        _lastRenderSortVersion = _sortVersion;
        _lastRenderPageVersion = _pageVersion;
        _lastRenderSelectionVersion = _selectionVersion;
        _lastRenderFilterVersion = _filterVersion;

        return true;
    }

    private int _lastRenderDataVersion = -1;
    private int _lastRenderSortVersion = -1;
    private int _lastRenderPageVersion = -1;
    private int _lastRenderSelectionVersion = -1;
    private int _lastRenderFilterVersion = -1;
    private IDisposable? _virtualizeRegistration;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _virtualizeRegistration?.Dispose();
        _disposed = true;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (_virtualizeRegistration != null)
        {
            _virtualizeRegistration.Dispose();
            _virtualizeRegistration = null;
        }

        _disposed = true;
        await ValueTask.CompletedTask;
    }

    /// <summary>
    /// Applies sorting, filtering, and pagination to the underlying data source,
    /// caching the result in <see cref="_currentViewData"/> to avoid recomputation on every render.
    /// </summary>
    private void ApplyView()
    {
        // A provider-backed view is loaded asynchronously by LoadPageAsync.
        if (ItemsProvider is not null)
        {
            return;
        }

        // Materialize once: the view is enumerated on every render and by selection logic.
        var sortedData = _sortState.ApplySort().ToList();
        _localRowCount = sortedData.Count;

        // Virtualization is used when requested, or when a single non-virtualized page would
        // render more rows than VirtualizationThreshold allows. In that case the full sorted set is
        // exposed and the Virtualize component windows it. Pagination only applies otherwise.
        _useVirtualization = EnableVirtualization
            || (PageSize > VirtualizationThreshold && sortedData.Count > VirtualizationThreshold);

        // Clamp to the last page so that shrinking the data or growing PageSize never leaves an empty page.
        _pageIndex = _useVirtualization ? 0 : Math.Min(_pageIndex, Math.Max(0, PageCount - 1));
        _currentViewData = _useVirtualization ? sortedData : sortedData.Skip(_pageIndex * PageSize).Take(PageSize).ToList();
    }

    /// <summary>
    /// Returns the local view to the first page after a sort change. Provider-backed pages are left to <see cref="SortByAsync"/>.
    /// </summary>
    private void ResetLocalPageForSort()
    {
        if (ItemsProvider is null)
        {
            _pageIndex = 0;
        }
    }

    /// <summary>
    /// Shows the page at <paramref name="pageIndex"/> of the local view. Does nothing while virtualization renders the whole sorted set.
    /// </summary>
    /// <param name="pageIndex">The zero-based index of the page to show; clamped to the last page.</param>
    /// <returns>A task that completes when <see cref="PageIndexChanged"/> has been handled, or immediately when no handler is attached.</returns>
    private Task GoToLocalPageAsync(int pageIndex)
    {
        if (_useVirtualization)
        {
            return Task.CompletedTask;
        }

        var previousPageIndex = _pageIndex;
        _pageIndex = pageIndex;
        ApplyView();
        _pageVersion++;
        NotifyStateChanged();
        return NotifyPageIndexChangedAsync(previousPageIndex);
    }

    /// <summary>
    /// Makes <paramref name="pageIndex"/> the current page, raises <see cref="PageIndexChanged"/> if it changed, and loads it from <paramref name="provider"/>.
    /// </summary>
    /// <param name="provider">The provider to request the page from.</param>
    /// <param name="pageIndex">The zero-based index of the page to load.</param>
    /// <returns>A task that completes when the page has been loaded and rendered.</returns>
    private async Task LoadRemotePageAsync(DataTableItemsProvider<TItem> provider, int pageIndex)
    {
        var previousPageIndex = _pageIndex;
        _pageIndex = pageIndex;
        await NotifyPageIndexChangedAsync(previousPageIndex);
        await LoadPageAsync(provider);
    }

    /// <summary>
    /// Raises <see cref="PageIndexChanged"/> with the current page index when it differs from <paramref name="previousPageIndex"/>.
    /// </summary>
    /// <param name="previousPageIndex">The page index before the change.</param>
    /// <returns>The task returned by the callback, or a completed task when the page did not change or no handler is attached.</returns>
    private Task NotifyPageIndexChangedAsync(int previousPageIndex) =>
        _pageIndex != previousPageIndex && PageIndexChanged.HasDelegate
            ? PageIndexChanged.InvokeAsync(_pageIndex)
            : Task.CompletedTask;

    /// <summary>
    /// Returns <see cref="ItemsProvider"/>, failing when the table is not provider-backed.
    /// </summary>
    /// <returns>The current items provider.</returns>
    /// <exception cref="InvalidOperationException">Thrown when <see cref="ItemsProvider"/> is null.</exception>
    private DataTableItemsProvider<TItem> RequireItemsProvider() =>
        ItemsProvider ?? throw new InvalidOperationException(
            $"{nameof(SortByAsync)} requires {nameof(ItemsProvider)} to be set.");

    /// <summary>
    /// Requests the current page from <paramref name="provider"/> and renders it. A response that is
    /// superseded by a newer request, or that arrives after disposal, is discarded.
    /// </summary>
    /// <param name="provider">The provider to request the page from.</param>
    /// <returns>A task that completes when the response has been applied or discarded.</returns>
    private async Task LoadPageAsync(DataTableItemsProvider<TItem> provider)
    {
        var requestVersion = ++_providerRequestVersion;
        var request = new DataTableItemsRequest(_pageIndex * PageSize, PageSize, _sortProperty, _sortPropertyDirection);
        var result = await provider(request);

        if (_disposed || requestVersion != _providerRequestVersion)
        {
            return;
        }

        _currentViewData = result.Items.ToList();
        _totalCount = result.TotalCount;
        _useVirtualization = false;
        _pageVersion++;
        NotifyStateChanged();
    }

    /// <summary>
    /// Handles row click events, managing selection state and invoking the <see cref="OnRowClick"/> callback.
    /// </summary>
    /// <param name="click">The clicked row's item and whether the Shift key was held during the click.</param>
    private async Task OnRowClickHandler((TItem Item, bool ShiftKey) click)
    {
        if (EnableSelection)
        {
            await ToggleSelectionAsync(click.Item, click.ShiftKey);
        }

        if (OnRowClick.HasDelegate)
        {
            await OnRowClick.InvokeAsync(click.Item);
        }
    }

    /// <summary>
    /// Determines whether the given item is currently selected.
    /// </summary>
    /// <param name="item">The item to check.</param>
    /// <returns><see langword="true"/> if <paramref name="item"/> is in <see cref="SelectedItems"/>; otherwise <see langword="false"/>.</returns>
    private bool IsItemSelected(TItem item) => _selectedItems.Contains(item);

    /// <summary>
    /// Toggles the selection state of <paramref name="item"/> and makes it the selection anchor
    /// for a later range selection. Notifies <see cref="SelectedItemsChanged"/> once.
    /// </summary>
    /// <param name="item">The item to toggle.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is null.</exception>
    public Task ToggleSelectionAsync(TItem item) => ToggleSelectionAsync(item, extendRange: false);

    /// <summary>
    /// Toggles <paramref name="item"/>, or when <paramref name="extendRange"/> is <see langword="true"/>
    /// and an anchor exists, adds every item in the current view between the anchor and
    /// <paramref name="item"/> (inclusive, in either direction). The item becomes the new anchor.
    /// If the anchor is not in the current view (for example after paging or sorting), the range path
    /// falls back to toggling <paramref name="item"/>. Notifies <see cref="SelectedItemsChanged"/> once.
    /// </summary>
    /// <param name="item">The item that was clicked.</param>
    /// <param name="extendRange"><see langword="true"/> to select the range from the anchor; otherwise <see langword="false"/> to toggle only <paramref name="item"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is null.</exception>
    internal async Task ToggleSelectionAsync(TItem item, bool extendRange)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (extendRange && _lastSelectedItem is not null)
        {
            SelectRange(_lastSelectedItem, item);
        }
        else if (!_selectedItems.Remove(item))
        {
            _selectedItems.Add(item);
        }

        _lastSelectedItem = item;
        _selectionVersion++;

        if (SelectedItemsChanged.HasDelegate)
        {
            await SelectedItemsChanged.InvokeAsync(_selectedItems);
        }

        NotifyStateChanged();
    }

    /// <summary>
    /// Clears the current selection.
    /// </summary>
    public async Task ClearSelectionAsync()
    {
        if (_selectedItems.Count == 0)
        {
            return;
        }

        _selectedItems.Clear();
        _lastSelectedItem = default;
        _selectionVersion++;

        if (SelectedItemsChanged.HasDelegate)
        {
            await SelectedItemsChanged.InvokeAsync(_selectedItems);
        }

        NotifyStateChanged();
    }

    /// <summary>
    /// Selects every item currently in view (respecting the active page/sort/filter), notifying
    /// <see cref="SelectedItemsChanged"/> once for the entire batch.
    /// </summary>
    public async Task SelectAllInViewAsync()
    {
        foreach (var item in _currentViewData)
        {
            _selectedItems.Add(item);
        }

        _selectionVersion++;

        if (SelectedItemsChanged.HasDelegate)
        {
            await SelectedItemsChanged.InvokeAsync(_selectedItems);
        }

        NotifyStateChanged();
    }

    /// <summary>
    /// Adds every item in the current view between <paramref name="from"/> and <paramref name="to"/>
    /// (inclusive, in either direction) to the selection. Falls back to toggling just
    /// <paramref name="to"/> when either endpoint is not present in the current view.
    /// </summary>
    /// <param name="from">The range's anchor item.</param>
    /// <param name="to">The range's terminal item.</param>
    private void SelectRange(TItem from, TItem to)
    {
        var view = _currentViewData;
        var startIndex = view.IndexOf(from);
        var endIndex = view.IndexOf(to);

        if (startIndex < 0 || endIndex < 0)
        {
            if (!_selectedItems.Remove(to))
            {
                _selectedItems.Add(to);
            }

            return;
        }

        var (lower, upper) = startIndex <= endIndex ? (startIndex, endIndex) : (endIndex, startIndex);
        for (var i = lower; i <= upper; i++)
        {
            _selectedItems.Add(view[i]);
        }
    }

    /// <summary>
    /// Default content to render when the data table has no items to display.
    /// Shows a "No data" message spanning all columns.
    /// </summary>
    private static RenderFragment EmptyContent => builder =>
    {
        builder.OpenElement(0, "tr");
        builder.AddAttribute(1, "colspan", "100%");
        builder.AddContent(2, "No data");
        builder.CloseElement();
    };
}
