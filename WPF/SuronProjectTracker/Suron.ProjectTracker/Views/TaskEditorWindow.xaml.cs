using System.Windows;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Views;

public partial class TaskEditorWindow : Window
{
    public static string[] Statuses { get; } = TrackingRules.TaskStatuses;
    public static string[] Priorities { get; } = ["", ..TrackingRules.Priorities];
    private readonly ProjectRepository _repository;
    private readonly TaskRecord _task;

    public sealed record ProjectChoice(long? Id, string Display);

    public TaskEditorWindow(ProjectRepository repository, List<ProjectRecord> projects, TaskRecord? existing)
    {
        InitializeComponent();
        _repository = repository;
        _task = existing?.Clone() ?? new TaskRecord();
        AppLog.Info("UI.TaskEditor", $"Editor initialized; taskId={_task.Id}; projectId={_task.ProjectId}; projectChoices={projects.Count}");
        _task.Status = TrackingRules.NormalizeTaskStatus(_task.Status);
        if (!Statuses.Contains(_task.Status))
        {
            LegacyStatusText.Text = $"סטטוס קודם: {_task.Status}. יש לבחור סטטוס חדש.";
            LegacyStatusText.Visibility = Visibility.Visible;
        }
        DataContext = _task;
        var choices = new List<ProjectChoice> { new(null, "משימה כללית (ללא פרויקט)") };
        choices.AddRange(projects.Select(p => new ProjectChoice(p.Id, p.Label)));
        ProjectCombo.ItemsSource = choices;
        ProjectCombo.SelectedItem = choices.FirstOrDefault(c => c.Id == _task.ProjectId) ?? choices[0];
        Loaded += (_, _) => AdjustFields();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Info("UI.Task.Save", $"Save requested; taskId={_task.Id}; isNew={_task.Id == 0}");
        if (string.IsNullOrWhiteSpace(_task.Title))
        {
            AppLog.Warn("UI.Task.Save", $"Validation failed: empty title; taskId={_task.Id}");
            MessageBox.Show(this, "יש להזין תיאור משימה.", "בדיקת נתונים",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (TaskStatusCombo.SelectedItem is not string status || !Statuses.Contains(status))
        {
            AppLog.Warn("UI.Task.Save", $"Validation failed: invalid status; taskId={_task.Id}");
            MessageBox.Show(this, "יש לבחור סטטוס משימה.", "בדיקת נתונים",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _task.ProjectId = (ProjectCombo.SelectedItem as ProjectChoice)?.Id;
        _task.Status = status;
        _task.Priority ??= "";
        try
        {
            _repository.SaveTask(_task);
            AppLog.Info("UI.Task.Save", $"Task saved; taskId={_task.Id}; projectId={_task.ProjectId}");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Task.Save", $"Save failed; taskId={_task.Id}; projectId={_task.ProjectId}", ex);
            MessageBox.Show(this, ex.Message, "שגיאה בשמירה", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Info("UI.Task.Cancel", $"User cancelled editor; taskId={_task.Id}");
        DialogResult = false;
    }
    private void Editor_SizeChanged(object sender, SizeChangedEventArgs e) => AdjustFields();
    private void AdjustFields()
    {
        if (TaskFields != null) TaskFields.Columns = ActualWidth < 690 ? 1 : 2;
    }
}
