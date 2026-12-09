using System.Globalization;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.ViewModels;

/// <summary>Describes a project grid column and its independent value filter.</summary>
public sealed class ProjectColumnFilter : ObservableObject
{
    internal static readonly StringComparer ValueComparer = StringComparer.OrdinalIgnoreCase;
    private readonly Func<ProjectRecord, string?> _readValue;
    private readonly Func<string, string>? _formatValue;
    private HashSet<string>? _selectedValues;

    private ProjectColumnFilter(string sortMemberPath, string title,
        Func<ProjectRecord, string?> readValue, Func<string, string>? formatValue = null)
    {
        SortMemberPath = sortMemberPath;
        Title = title;
        _readValue = readValue;
        _formatValue = formatValue;
    }

    public string SortMemberPath { get; }
    public string Title { get; }
    public bool IsFiltered => _selectedValues != null;
    internal IEnumerable<string> SelectedValues => _selectedValues ?? Enumerable.Empty<string>();

    public static IReadOnlyList<ProjectColumnFilter> CreateColumns() =>
    [
        new(nameof(ProjectRecord.Code), "מזהה", p => p.Code),
        new(nameof(ProjectRecord.DisplayTitle), "פרויקט / עבודה", p => p.DisplayTitle),
        new(nameof(ProjectRecord.ProjectRole), "סוג פרויקט", p => p.ProjectRole),
        new(nameof(ProjectRecord.CustomerName), "לקוח", p => p.CustomerName),
        new(nameof(ProjectRecord.SuronPartNumber), "מק״ט צורון", p => p.SuronPartNumber),
        new(nameof(ProjectRecord.Status), "סטטוס ייצור", p => p.Status),
        new(nameof(ProjectRecord.TrackingStatus), "מעקב", p => p.TrackingStatus),
        new(nameof(ProjectRecord.DeliveryStatus), "אספקה", p => p.DeliveryStatus),
        new(nameof(ProjectRecord.DeliveryDate), "תאריך אספקה",
            p => p.DeliveryDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            key => DateTime.ParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture)
                .ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))
    ];

    public string GetValue(ProjectRecord project)
    {
        var value = _readValue(project);
        return string.IsNullOrWhiteSpace(value) ? string.Empty : value;
    }

    public string GetDisplayValue(string value) => value.Length == 0
        ? "(ריקים)"
        : _formatValue?.Invoke(value) ?? value;

    public bool IsValueSelected(string value) => _selectedValues?.Contains(value) ?? true;
    public bool Matches(ProjectRecord project) => IsValueSelected(GetValue(project));

    internal bool SetSelection(IEnumerable<string>? selected)
    {
        var next = selected is null ? null : new HashSet<string>(selected, ValueComparer);
        if (_selectedValues is null && next is null) return false;
        if (_selectedValues != null && next != null && _selectedValues.SetEquals(next)) return false;
        _selectedValues = next;
        Raise(nameof(IsFiltered));
        return true;
    }
}

public sealed class ProjectFilterValue : ObservableObject
{
    private bool _isSelected;

    internal ProjectFilterValue(string key, string text, bool isSelected)
    {
        Key = key;
        Text = text;
        _isSelected = isSelected;
    }

    public string Key { get; }
    public string Text { get; }
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>Draft selections are isolated until the user applies the filter.</summary>
public sealed class ProjectColumnFilterEditor : ObservableObject
{
    private readonly Func<ProjectColumnFilter, IReadOnlyList<string>> _getValues;
    private ProjectColumnFilter _selectedColumn;
    private ProjectFilterValue[] _options = [];
    private ProjectFilterValue[] _visibleOptions = [];
    private string _searchText = string.Empty;
    private bool _updatingSelection;

    public ProjectColumnFilterEditor(IReadOnlyList<ProjectColumnFilter> columns,
        ProjectColumnFilter selectedColumn, Func<ProjectColumnFilter, IReadOnlyList<string>> getValues)
    {
        Columns = columns;
        _selectedColumn = selectedColumn;
        _getValues = getValues;
        LoadOptions();
    }

    public IReadOnlyList<ProjectColumnFilter> Columns { get; }
    public ProjectColumnFilter SelectedColumn
    {
        get => _selectedColumn;
        set
        {
            if (value is null || !SetProperty(ref _selectedColumn, value)) return;
            _searchText = string.Empty;
            Raise(nameof(SearchText));
            LoadOptions();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? string.Empty)) FilterOptions();
        }
    }

    public IReadOnlyList<ProjectFilterValue> VisibleOptions => _visibleOptions;
    public bool HasVisibleOptions => _visibleOptions.Length != 0;
    public bool HasNoVisibleOptions => !HasVisibleOptions;
    public bool? AllVisibleSelected => _visibleOptions.Length == 0 ? false
        : _visibleOptions.All(v => v.IsSelected) ? true
        : _visibleOptions.All(v => !v.IsSelected) ? false : null;
    public string SelectionSummary => $"נבחרו {_options.Count(v => v.IsSelected)} מתוך {_options.Length} ערכים";
    public bool CanClearFilter => SelectedColumn.IsFiltered;
    public bool IsAllSelected => _options.All(v => v.IsSelected);
    public string[] GetSelectedValues() => _options.Where(v => v.IsSelected).Select(v => v.Key).ToArray();

    public void ToggleVisibleSelection()
    {
        var select = AllVisibleSelected != true;
        _updatingSelection = true;
        try
        {
            foreach (var option in _visibleOptions) option.IsSelected = select;
        }
        finally { _updatingSelection = false; }
        RaiseSelection();
    }

    private void LoadOptions()
    {
        foreach (var option in _options) option.PropertyChanged -= OptionChanged;
        _options = _getValues(SelectedColumn)
            .Select(key => new ProjectFilterValue(key, SelectedColumn.GetDisplayValue(key),
                SelectedColumn.IsValueSelected(key))).ToArray();
        foreach (var option in _options) option.PropertyChanged += OptionChanged;
        Raise(nameof(CanClearFilter));
        FilterOptions();
    }

    private void FilterOptions()
    {
        var term = SearchText.Trim();
        _visibleOptions = term.Length == 0 ? _options : _options.Where(v =>
            v.Text.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        Raise(nameof(VisibleOptions));
        Raise(nameof(HasVisibleOptions));
        Raise(nameof(HasNoVisibleOptions));
        RaiseSelection();
    }

    private void OptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!_updatingSelection && e.PropertyName == nameof(ProjectFilterValue.IsSelected)) RaiseSelection();
    }

    private void RaiseSelection()
    {
        Raise(nameof(AllVisibleSelected));
        Raise(nameof(SelectionSummary));
    }
}
