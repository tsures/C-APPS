using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.ViewModels;

public sealed class DeliveryGanttViewModel : ObservableObject
{
    private readonly ProjectRepository _repository;
    private readonly RelayCommand _previousCommand;
    private readonly RelayCommand _nextCommand;
    private readonly RelayCommand _refreshCommand;
    private IReadOnlyList<ProjectRecord> _projects = Array.Empty<ProjectRecord>();
    private IReadOnlyList<DeliveryGanttRow> _rows = Array.Empty<DeliveryGanttRow>();
    private DeliveryCalendarPeriod _period;
    private DateTime _anchorDate = DateTime.Today;
    private DateTime? _selectedDate;
    private bool _isWeekly;
    private bool _isBusy;
    private bool _hasLoaded;
    private string _errorMessage = "";
    private int _undatedCount;
    private string _searchText = "";
    private long _projectRevision;

    public DeliveryGanttViewModel(ProjectRepository repository, bool isHierarchy = false)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        IsHierarchy = isHierarchy;
        _selectedDate = _anchorDate;
        _period = new DeliveryCalendarPeriod(_anchorDate, false, DateTime.Today);
        _previousCommand = new RelayCommand(_ => MovePeriod(-1), _ => _period.Start > DateTime.MinValue.Date);
        _nextCommand = new RelayCommand(_ => MovePeriod(1), _ => _period.End < DateTime.MaxValue.Date);
        _refreshCommand = new RelayCommand(async _ => await LoadAsync(), _ => !IsBusy);
        TodayCommand = new RelayCommand(_ => SetAnchor(DateTime.Today));
        MonthCommand = new RelayCommand(_ => SetWeekly(false));
        WeekCommand = new RelayCommand(_ => SetWeekly(true));
        ZoomToWeekCommand = new RelayCommand(parameter =>
        {
            if (parameter is DateTime date)
            {
                _anchorDate = date.Date;
                SetProperty(ref _selectedDate, (DateTime?)_anchorDate, nameof(SelectedDate));
                SetWeekly(true, rebuildWhenUnchanged: true);
            }
        });
    }

    public ICommand PreviousCommand => _previousCommand;
    public ICommand NextCommand => _nextCommand;
    public ICommand RefreshCommand => _refreshCommand;
    public ICommand TodayCommand { get; }
    public ICommand MonthCommand { get; }
    public ICommand WeekCommand { get; }
    public ICommand ZoomToWeekCommand { get; }
    public bool IsWeekly => _isWeekly;
    public bool IsMonthly => !_isWeekly;
    public string PeriodTitle => _period.Title;
    public IReadOnlyList<DeliveryCalendarDay> Days => _period.Days;
    public bool IsHierarchy { get; }
    public bool IsDeliveryOnly => !IsHierarchy;
    public string DateColumnHeader => IsHierarchy ? "אספקה / מעקב" : "תאריך / מצב אספקה";
    public string GridAutomationName => IsHierarchy ? "גאנט פרויקטי אב ובן" : "לוח תאריכי אספקה לפרויקטים";
    public string VisibleCountText => IsHierarchy
        ? $"{Rows.Count(r => r.IsMaster)} פרויקטי אב · {Rows.Count(r => r.IsChild)} פרויקטי בן"
        : $"{Rows.Count} פרויקטים בתקופה";
    public string UndatedCountText => IsHierarchy
        ? $"{_undatedCount} פרויקטים ללא תאריכים"
        : $"{_undatedCount} פרויקטים ללא תאריך אספקה";
    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool IsEmpty => _hasLoaded && !IsBusy && !HasError && Rows.Count == 0;
    public string EmptyTitle => IsHierarchy
        ? (string.IsNullOrWhiteSpace(SearchText) ? "אין פרויקטי אב" : "לא נמצאו קבוצות פרויקטים תואמות")
        : (string.IsNullOrWhiteSpace(SearchText) ? "אין אספקות בתקופה זו" : "לא נמצאו פרויקטים תואמים בתקופה זו");
    public string EmptyDescription => IsHierarchy
        ? (string.IsNullOrWhiteSpace(SearchText) ? "הגדר פרויקט אב בכרטיס הפרויקט ושייך אליו פרויקטי בן." : "שנה את החיפוש כדי לראות קבוצות נוספות.")
        : (string.IsNullOrWhiteSpace(SearchText) ? "בחר חודש או שבוע אחר כדי לראות אספקות מתוכננות." : "שנה את החיפוש או בחר תקופה אחרת.");

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value ?? "")) return;
            RebuildRows();
            Raise(nameof(EmptyTitle));
            Raise(nameof(EmptyDescription));
        }
    }

    public DateTime? SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (!SetProperty(ref _selectedDate, value?.Date) || !value.HasValue) return;
            _anchorDate = value.Value.Date;
            RebuildPeriod();
        }
    }

    public IReadOnlyList<DeliveryGanttRow> Rows
    {
        get => _rows;
        private set => SetProperty(ref _rows, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            _refreshCommand.Refresh();
            Raise(nameof(IsEmpty));
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (!SetProperty(ref _errorMessage, value)) return;
            Raise(nameof(HasError));
            Raise(nameof(IsEmpty));
        }
    }

    public async Task LoadAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ErrorMessage = "";
        var revision = _projectRevision;
        using var operation = AppLog.Begin(IsHierarchy ? "UI.MasterGantt.Load" : "UI.DeliveryGantt.Load");
        try
        {
            operation.Stage = "reading projects";
            var projects = await Task.Run(_repository.GetProjects);
            // The main page may have refreshed after an editor save while this read was running.
            // Do not overwrite its newer snapshot with an older asynchronous result.
            if (revision != _projectRevision)
            {
                operation.Complete("Discarded stale load; main project snapshot refreshed");
                return;
            }
            operation.Stage = "building calendar";
            UpdateProjects(projects);
            operation.Complete($"projects={projects.Count}; undated={_undatedCount}; visible={Rows.Count}");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            if (revision == _projectRevision)
                ErrorMessage = _hasLoaded
                    ? "לא ניתן לרענן את הנתונים. מוצגים הנתונים האחרונים שנטענו."
                    : "לא ניתן לטעון את הפרויקטים. ניתן לנסות שוב באמצעות רענון.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    internal void UpdateProjects(IReadOnlyList<ProjectRecord> projects)
    {
        _projects = projects;
        _hasLoaded = true;
        ErrorMessage = "";
        RebuildPeriod();
        _projectRevision++;
    }

    private void SetAnchor(DateTime date)
    {
        _anchorDate = date.Date;
        SetProperty(ref _selectedDate, (DateTime?)_anchorDate, nameof(SelectedDate));
        RebuildPeriod();
    }

    private void MovePeriod(int direction)
    {
        if ((direction < 0 && _period.Start == DateTime.MinValue.Date) ||
            (direction > 0 && _period.End == DateTime.MaxValue.Date)) return;

        if (IsWeekly)
        {
            var ticks = Math.Clamp(_anchorDate.Ticks + direction * 7L * TimeSpan.TicksPerDay,
                DateTime.MinValue.Ticks, DateTime.MaxValue.Date.Ticks);
            SetAnchor(new DateTime(ticks));
        }
        else
        {
            SetAnchor(_anchorDate.AddMonths(direction));
        }
    }

    private void SetWeekly(bool value, bool rebuildWhenUnchanged = false)
    {
        if (!SetProperty(ref _isWeekly, value, nameof(IsWeekly)))
        {
            if (rebuildWhenUnchanged) RebuildPeriod();
            return;
        }
        Raise(nameof(IsMonthly));
        RebuildPeriod();
    }

    private void RebuildPeriod()
    {
        _period = new DeliveryCalendarPeriod(_anchorDate, IsWeekly, DateTime.Today);
        Raise(nameof(PeriodTitle));
        Raise(nameof(Days));
        RebuildRows();
        _previousCommand.Refresh();
        _nextCommand.Refresh();
        AppLog.Debug(IsHierarchy ? "UI.MasterGantt.Period" : "UI.DeliveryGantt.Period", $"weekly={IsWeekly}; start={_period.Start:yyyy-MM-dd}; end={_period.End:yyyy-MM-dd}; visible={Rows.Count}");
    }

    private void RebuildRows()
    {
        var term = SearchText.Trim();
        if (IsHierarchy)
        {
            Rows = _period.CreateHierarchyRows(_projects,
                term.Length == 0 ? null : p => MatchesSearch(p, term));
            _undatedCount = Rows.Count(r => !r.Project.DeliveryDate.HasValue && !r.Project.FollowUpDate.HasValue);
        }
        else
        {
            IReadOnlyList<ProjectRecord> matches = term.Length == 0
                ? _projects
                : _projects.Where(p => MatchesSearch(p, term)).ToArray();
            Rows = _period.CreateRows(matches);
            _undatedCount = matches.Count(p => !p.DeliveryDate.HasValue);
        }
        Raise(nameof(VisibleCountText));
        Raise(nameof(UndatedCountText));
        Raise(nameof(IsEmpty));
    }

    // Search only persisted text values; never convert dates, IDs, quantity or Boolean flags.
    private static bool MatchesSearch(ProjectRecord project, string term)
    {
        bool Contains(string? value) => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;

        return Contains(project.Code)
            || Contains(project.Name)
            || Contains(project.CustomerName)
            || Contains(project.SuronPartNumber)
            || Contains(project.CustomerPartNumber)
            || Contains(project.Status)
            || Contains(project.LastNote)
            || Contains(project.CustomerOrderNumber)
            || Contains(project.SuronOrderNumber)
            || Contains(project.OneNoteUrl);
    }
}
