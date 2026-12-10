namespace BlazorComponentLibrary.Components.Form;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

/// <summary>
/// A form component that binds a model instance and validates it with
/// <see cref="System.ComponentModel.DataAnnotations"/> attributes on submit.
/// </summary>
/// <typeparam name="TModel">The model type bound to the form.</typeparam>
public sealed partial class Form<TModel> : LibraryComponentBase, IForm<TModel>, IDisposable, IAsyncDisposable where TModel : new()
{
    private TModel _model = new();
    private IReadOnlyList<ValidationResult> _validationErrors = Array.Empty<ValidationResult>();
    private bool _isDirty;
    private EditContext? _editContext;
    private ValidationMessageStore? _validationStore;

    /// <summary>Gets or sets the content rendered inside the form element.</summary>
    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    /// <summary>Event callback invoked with the model when the form is submitted and valid.</summary>
    [Parameter]
    public EventCallback<TModel> OnSubmit { get; set; }

    /// <summary>
    /// Gets the current data model bound to the form.
    /// </summary>
    public TModel Model => _model;

    /// <summary>
    /// Gets a value indicating whether the most recent call to <see cref="Validate"/>
    /// found no errors. Returns <c>true</c> if validation has not run yet.
    /// </summary>
    public bool IsValid => _validationErrors.Count == 0;

    /// <summary>
    /// Gets the validation errors produced by the most recent call to <see cref="Validate"/>.
    /// Empty if validation has not run yet or the model is valid.
    /// </summary>
    public IReadOnlyList<ValidationResult> ValidationErrors => _validationErrors;

    /// <summary>
    /// Gets a value indicating whether any field in the form has been modified.
    /// </summary>
    public bool IsDirty => _isDirty;

    /// <summary>
    /// Event callback invoked when any field in the form is modified.
    /// </summary>
    [Parameter]
    public EventCallback FieldsChanged { get; set; }

    /// <summary>
    /// Sets the data model for the form.
    /// </summary>
    /// <param name="model">The model instance to bind to the form.</param>
    public void SetModel(TModel model)
    {
        _model = model ?? new TModel();
        _validationErrors = Array.Empty<ValidationResult>();
        _isDirty = false;
        CreateEditContext();
        NotifyStateChanged(); // Notify Blazor that the component state has changed
    }

    /// <summary>
    /// Disposes the component and unsubscribes from events to prevent memory leaks.
    /// </summary>
    public void Dispose()
    {
        if (_editContext != null)
        {
            _editContext.OnFieldChanged -= HandleFieldChanged;
        }
    }

    /// <summary>
    /// Disposes the component asynchronously and unsubscribes from events.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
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
            // Ignore if the component is not attached to a renderer (e.g. unit tests).
        }
    }

    /// <summary>
    /// Creates a new EditContext for the current model, replacing and unsubscribing from the previous one,
    /// together with the validation store that mirrors <see cref="Validate"/> results into it.
    /// </summary>
    private void CreateEditContext()
    {
        if (_editContext != null)
        {
            _editContext.OnFieldChanged -= HandleFieldChanged;
        }

        _editContext = new EditContext(_model!);
        _editContext.OnFieldChanged += HandleFieldChanged;
        _validationStore = new ValidationMessageStore(_editContext);
    }

    /// <summary>
    /// Handles field changes and marks the form as dirty.
    /// </summary>
    private async void HandleFieldChanged(object? sender, FieldChangedEventArgs e)
    {
        _isDirty = true;
        NotifyStateChanged();
        await InvokeAsync(() => FieldsChanged.InvokeAsync());
    }

    /// <summary>
    /// Overrides the base method to initialize the EditContext for field change tracking.
    /// </summary>
    protected override void OnParametersSet()
    {
        base.OnParametersSet();

        if (_editContext == null || !object.Equals(_model, _editContext.Model))
        {
            CreateEditContext();
        }
    }

    /// <summary>
    /// Validates the current model against its
    /// <see cref="System.ComponentModel.DataAnnotations"/> attributes,
    /// including <see cref="IValidatableObject"/> implementations.
    /// The results are exposed via <see cref="ValidationErrors"/> and <see cref="IsValid"/>, and are also
    /// pushed into the EditContext so <c>ValidationMessage</c> and <c>ValidationSummary</c> children display them.
    /// </summary>
    /// <returns>True if the model is valid, false otherwise.</returns>
    public Task<bool> Validate()
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(_model!);
        var isValid = Validator.TryValidateObject(_model!, context, results, validateAllProperties: true);

        _validationErrors = results;
        if (_editContext != null && _validationStore != null)
        {
            _validationStore.Clear();
            foreach (var result in results)
            {
                foreach (var memberName in result.MemberNames.DefaultIfEmpty(string.Empty))
                {
                    _validationStore.Add(new FieldIdentifier(_model!, memberName), result.ErrorMessage ?? string.Empty);
                }
            }

            _editContext.NotifyValidationStateChanged();
        }

        NotifyStateChanged();
        return Task.FromResult(isValid);
    }

    /// <summary>
    /// Handles form submission: validates the model and invokes
    /// <see cref="OnSubmit"/> only when validation succeeds.
    /// </summary>
    private async Task HandleSubmit()
    {
        if (await Validate())
        {
            _isDirty = false;
            await OnSubmit.InvokeAsync(_model);
        }
    }

    /// <summary>
    /// Resets the form to its initial state: clears the dirty flag, the validation errors and the
    /// per-field modified state. The model instance is kept.
    /// </summary>
    public void Reset()
    {
        _isDirty = false;
        _validationErrors = Array.Empty<ValidationResult>();
        if (_editContext != null && _validationStore != null)
        {
            _validationStore.Clear();
            _editContext.MarkAsUnmodified();
            _editContext.NotifyValidationStateChanged();
        }

        NotifyStateChanged();
    }
}
