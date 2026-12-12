using System.Collections.ObjectModel;
using System.Windows.Input;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly ProjectRepository _repository;
    private List<ProjectRecord> _allProjects = [];
    private List<TaskRecord> _allTasks = [];
    private string _currentPage = "Dashboard";
    private string _projectSearch = "";
    private string _taskSearch = "";
    private bool _onlyActive;
    private string _taskStatusFilter = "הכול";
    private ProjectRecord? _selectedProject;
    private TaskRecord? _selectedTask;
    private int _activeCount;
    private int _overdueFollowups;
    private int _missingFollowups;
    private int _overdueDeliveries;
    private int _upcomingDeliveries;
    private int _overdueTasks;

    public event Action<ProjectRecord?>? EditProjectRequested;
    public event Action<TaskRecord?>? EditTaskRequested;
    public event Action<TaskRecord>? DeleteTaskRequested;
    public event Action? ImportRequested;
    public event Action? BackupRequested;
    public event Action? DatabaseSettingsRequested;
    public event Action? ContactsRefreshRequested;

    public MainViewModel(ProjectRepository repository)
    {
        _repository = repository;
        DeliveryGantt = new DeliveryGanttViewModel(repository);
        MasterGantt = new DeliveryGanttViewModel(repository, isHierarchy: true);
        NavigateCommand = new RelayCommand(p => CurrentPage = p as string ?? "Dashboard");
        NewProjectCommand = new RelayCommand(_ => EditProjectRequested?.Invoke(null));
        EditProjectCommand = new RelayCommand(p =>
        {
            var project = p as ProjectRecord ?? SelectedProject;
            if (project != null) EditProjectRequested?.Invoke(project);
            else AppLog.Warn("UI.ProjectEditor", "Edit ignored: no project selected");
        });
        NewTaskCommand = new RelayCommand(_ => EditTaskRequested?.Invoke(null));
        EditTaskCommand = new RelayCommand(p =>
        {
            var task = p as TaskRecord ?? SelectedTask;
            if (task != null) EditTaskRequested?.Invoke(task);
            else AppLog.Warn("UI.TaskEditor", "Edit ignored: no task selected");
        });
        DeleteTaskCommand = new RelayCommand(p =>
        {
            var task = p as TaskRecord ?? SelectedTask;
            if (task != null) DeleteTaskRequested?.Invoke(task);
            else AppLog.Warn("UI.DeleteTask", "Delete ignored: no task selected");
        });
        ImportCommand = new RelayCommand(_ => ImportRequested?.Invoke());
        BackupCommand = new RelayCommand(_ => BackupRequested?.Invoke());
        DatabaseSettingsCommand = new RelayCommand(_ => DatabaseSettingsRequested?.Invoke());
        DeliveryGanttCommand = new RelayCommand(_ => CurrentPage = "DeliveryGantt");
        RefreshCommand = new RelayCommand(_ =>
        {
            AppLog.Info("UI.Refresh", "Manual refresh requested");
            Refresh();
            if (IsContacts) ContactsRefreshRequested?.Invoke();
        });
        ClearAllProjectFiltersCommand = new RelayCommand(_ => ClearAllProjectFilters());
        Refresh();
    }

    public IReadOnlyList<ProjectColumnFilter> ProjectColumnFilters { get; } = ProjectColumnFilter.CreateColumns();
    public bool HasProjectColumnFilters => ProjectColumnFilters.Any(c => c.IsFiltered);
    public ICommand ClearAllProjectFiltersCommand { get; }
    public ObservableCollection<ProjectRecord> Projects { get; } = [];
    public ObservableCollection<ProjectRecord> AttentionProjects { get; } = [];
    public ObservableCollection<TaskRecord> Tasks { get; } = [];
    public ObservableCollection<ActivityRecord> Activity { get; } = [];
    public string[] TaskFilterOptions { get; } = ["הכול", ..TrackingRules.TaskStatuses];

    public ICommand NavigateCommand { get; }
    public ICommand NewProjectCommand { get; }
    public ICommand EditProjectCommand { get; }
    public ICommand NewTaskCommand { get; }
    public ICommand EditTaskCommand { get; }
    public ICommand DeleteTaskCommand { get; }
    public ICommand ImportCommand { get; }
    public ICommand BackupCommand { get; }
    public ICommand DatabaseSettingsCommand { get; }
    public DeliveryGanttViewModel DeliveryGantt { get; }
    public DeliveryGanttViewModel MasterGantt { get; }
    public ICommand DeliveryGanttCommand { get; }
    public ICommand RefreshCommand { get; }

    public string CurrentPage
    {
        get => _currentPage;
        set
        {
            var previousPage = _currentPage;
            if (!SetProperty(ref _currentPage, value)) return;
            AppLog.Info("UI.Navigate", $"from={previousPage}; to={value}");
            Raise(nameof(IsDashboard)); Raise(nameof(IsProjects));
            Raise(nameof(IsTasks)); Raise(nameof(IsActivity)); Raise(nameof(IsDeliveryGantt)); Raise(nameof(IsMasterGantt)); Raise(nameof(IsContacts));
            Raise(nameof(PageTitle)); Raise(nameof(PageSubtitle));
            if (IsDeliveryGantt)
                _ = DeliveryGantt.LoadAsync();
            else if (IsMasterGantt)
                _ = MasterGantt.LoadAsync();
        }
    }
    public bool IsDashboard => CurrentPage == "Dashboard";
    public bool IsProjects => CurrentPage == "Projects";
    public bool IsTasks => CurrentPage == "Tasks";
    public bool IsActivity => CurrentPage == "Activity";
    public bool IsContacts => CurrentPage == "Contacts";
    public bool IsDeliveryGantt => CurrentPage == "DeliveryGantt";
    public bool IsMasterGantt => CurrentPage == "MasterGantt";
    public string PageTitle => CurrentPage switch
    {
        "Projects" => "פרויקטים ועבודות",
        "DeliveryGantt" => "לוח אספקות (Gantt)",
        "MasterGantt" => "גאנט פרויקטי אב",
        "Tasks" => "משימות שוטפות",
        "Contacts" => "ניהול אנשי קשר",
        "Activity" => "יומן פעילות",
        _ => "סקירה כללית"
    };
    public string PageSubtitle => CurrentPage switch
    {
        "Projects" => "פרטי עבודות, סטטוסים ותאריכי אספקה",
        "DeliveryGantt" => "פרויקטים לפי תאריך אספקה. לחיצה על יום בציר הזמן תפתח את השבוע המתאים.",
        "MasterGantt" => "פרויקטי אב ובן לפי מועדי אספקה ומעקב. כל קבוצה נשארת מוצגת גם ללא תאריכים בתקופה.",
        "Tasks" => "משימות, אחריות ומועדי ביצוע",
        "Contacts" => "ספר אנשי קשר מרכזי ושיוכים לפרויקטים",
        "Activity" => "פעולות שנשמרו בבסיס הנתונים",
        _ => "תמונת מצב של עבודות ומעקבים"
    };

    public ProjectRecord? SelectedProject
    {
        get => _selectedProject;
        set
        {
            if (SetProperty(ref _selectedProject, value))
                AppLog.Debug("UI.SelectProject", $"projectId={value?.Id}");
        }
    }
    public TaskRecord? SelectedTask
    {
        get => _selectedTask;
        set
        {
            if (SetProperty(ref _selectedTask, value))
                AppLog.Debug("UI.SelectTask", $"taskId={value?.Id}");
        }
    }
    public string ProjectSearch
    {
        get => _projectSearch;
        set { if (SetProperty(ref _projectSearch, value)) FilterProjects(); }
    }
    public string TaskSearch
    {
        get => _taskSearch;
        set { if (SetProperty(ref _taskSearch, value)) FilterTasks(); }
    }
    public bool OnlyActive
    {
        get => _onlyActive;
        set { if (SetProperty(ref _onlyActive, value)) FilterProjects(); }
    }
    public string TaskStatusFilter
    {
        get => _taskStatusFilter;
        set { if (SetProperty(ref _taskStatusFilter, value)) FilterTasks(); }
    }
    public int ActiveCount { get => _activeCount; private set => SetProperty(ref _activeCount, value); }
    public int OverdueFollowups { get => _overdueFollowups; private set => SetProperty(ref _overdueFollowups, value); }
    public int MissingFollowups { get => _missingFollowups; private set => SetProperty(ref _missingFollowups, value); }
    public int OverdueDeliveries { get => _overdueDeliveries; private set => SetProperty(ref _overdueDeliveries, value); }
    public int UpcomingDeliveries { get => _upcomingDeliveries; private set => SetProperty(ref _upcomingDeliveries, value); }
    public int OverdueTasks { get => _overdueTasks; private set => SetProperty(ref _overdueTasks, value); }
    public string ProjectCountText => $"{Projects.Count} פרויקטים";
    public string TaskCountText => $"{Tasks.Count} משימות";
    public string DbPath => _repository.DatabasePath;

    public void Refresh()
    {
        using var operation = AppLog.Begin("UI.Refresh", $"page={CurrentPage}");
        try
        {
            var selectedProjectId = SelectedProject?.Id;
            var selectedTaskId = SelectedTask?.Id;
            operation.Stage = "loading projects";
            _allProjects = _repository.GetProjects();
            operation.Stage = "loading tasks";
            _allTasks = _repository.GetTasks();
            operation.Stage = "calculating dashboard counts";
            ActiveCount = _allProjects.Count(p => p.IsActive && p.Status != TrackingRules.Completed);
            OverdueFollowups = _allProjects.Count(p => p.TrackingStatus == "באיחור");
            MissingFollowups = _allProjects.Count(p => p.TrackingStatus == "חסר תאריך מעקב");
            OverdueDeliveries = _allProjects.Count(p => p.DeliveryStatus == "אספקה באיחור");
            UpcomingDeliveries = _allProjects.Count(p => p.DeliveryStatus == "אספקה ב-7 ימים");
            OverdueTasks = _allTasks.Count(t => t.DeadlineStatus == "באיחור");

            Reset(AttentionProjects, _allProjects.Where(p => p.IsActive && p.Status != TrackingRules.Completed)
                .OrderByDescending(p => p.DeliveryStatus == "אספקה באיחור")
                .ThenByDescending(p => p.TrackingStatus == "באיחור")
                .ThenByDescending(p => p.TrackingStatus == "חסר תאריך מעקב")
                .ThenBy(p => p.DeliveryDate ?? DateTime.MaxValue).Take(25));
            operation.Stage = "loading activity";
            Reset(Activity, _repository.GetActivity());
            operation.Stage = "applying filters and restoring selection";
            FilterProjects(); FilterTasks();
            SelectedProject = Projects.FirstOrDefault(p => p.Id == selectedProjectId);
            SelectedTask = Tasks.FirstOrDefault(t => t.Id == selectedTaskId);
            // Share the refreshed project snapshot, including after closing the existing editor.
            DeliveryGantt.UpdateProjects(_allProjects);
            MasterGantt.UpdateProjects(_allProjects);
            operation.Complete($"projects={_allProjects.Count}; tasks={_allTasks.Count}; activity={Activity.Count}; active={ActiveCount}; overdueTasks={OverdueTasks}");
        }
        catch (Exception ex)
        {
            operation.Fail(ex);
            throw;
        }
    }

    public async Task RefreshContactActivityAsync()
    {
        var entries = await Task.Run(_repository.GetActivity);
        Reset(Activity, entries);
    }

    // Filter options use the original project snapshot, not the already-filtered grid.
    // Keep the current selection even when other filters temporarily hide those values.
    public IReadOnlyList<string> GetProjectFilterValues(ProjectColumnFilter column)
    {
        var term = ProjectSearch.Trim();
        return _allProjects.Where(p => MatchesProjectSearch(p, term) &&
                ProjectColumnFilters.All(c => ReferenceEquals(c, column) || c.Matches(p)))
            .Select(column.GetValue)
            .Concat(column.SelectedValues)
            .Distinct(ProjectColumnFilter.ValueComparer)
            .OrderBy(key => key.Length == 0)
            .ThenBy(key => key, column.SortMemberPath == nameof(ProjectRecord.DeliveryDate)
                ? StringComparer.Ordinal : StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public void ApplyProjectColumnFilter(ProjectColumnFilterEditor editor)
    {
        var column = editor.SelectedColumn;
        // Applying an untouched, unrestricted list must not exclude values hidden by other filters.
        if (!column.IsFiltered && editor.IsAllSelected) return;
        var selected = new HashSet<string>(editor.GetSelectedValues(), ProjectColumnFilter.ValueComparer);
        // Remove the predicate only when all values in the full dataset are included.
        if (selected.Count > 0 && _allProjects.All(p => selected.Contains(column.GetValue(p))))
            ClearProjectColumnFilter(column);
        else if (column.SetSelection(selected))
            RefreshProjectColumnFilters();
    }

    public void ClearProjectColumnFilter(ProjectColumnFilter column)
    {
        if (column.SetSelection(null)) RefreshProjectColumnFilters();
    }

    private void ClearAllProjectFilters()
    {
        var changed = false;
        foreach (var column in ProjectColumnFilters) changed |= column.SetSelection(null);
        if (changed) RefreshProjectColumnFilters();
    }

    private void RefreshProjectColumnFilters()
    {
        Raise(nameof(HasProjectColumnFilters));
        FilterProjects();
    }

    private bool MatchesProjectSearch(ProjectRecord p, string term) =>
        (!OnlyActive || p.IsActive) &&
        (term.Length == 0 || new[] {p.Code, p.Name, p.CustomerName, p.SuronPartNumber,
            p.CustomerPartNumber, p.Status, p.CustomerOrderNumber, p.SuronOrderNumber,
            p.ProjectRole, p.MasterProjectLabel}
            .Any(s => s.Contains(term, StringComparison.OrdinalIgnoreCase)));

    private void FilterProjects()
    {
        var term = ProjectSearch.Trim();
        var selectedProjectId = SelectedProject?.Id;
        var filtered = _allProjects.Where(p => MatchesProjectSearch(p, term) &&
            ProjectColumnFilters.All(c => c.Matches(p)));
        Reset(Projects, filtered);
        if (selectedProjectId.HasValue)
            SelectedProject = Projects.FirstOrDefault(p => p.Id == selectedProjectId);
        Raise(nameof(ProjectCountText));
        AppLog.Debug("UI.FilterProjects", $"searchLength={term.Length}; onlyActive={OnlyActive}; columnFilters={ProjectColumnFilters.Count(c => c.IsFiltered)}; results={Projects.Count}");
    }

    private void FilterTasks()
    {
        var term = TaskSearch.Trim();
        var filtered = _allTasks.Where(t =>
            (TaskStatusFilter == "הכול" || t.Status == TaskStatusFilter) &&
            (term.Length == 0 || new[] { t.Code,t.Title,t.AssignedTo,t.ProjectCode,t.ProjectTitle,t.Priority }
                .Any(s => s.Contains(term, StringComparison.OrdinalIgnoreCase))));
        Reset(Tasks, filtered);
        Raise(nameof(TaskCountText));
        AppLog.Debug("UI.FilterTasks", $"searchLength={term.Length}; statusFilter={TaskStatusFilter}; results={Tasks.Count}");
    }

    private static void Reset<T>(ObservableCollection<T> collection, IEnumerable<T> records)
    {
        collection.Clear();
        foreach (var record in records) collection.Add(record);
    }
}
