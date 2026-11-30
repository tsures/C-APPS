using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using System.Windows;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;
using Suron.ProjectTracker.Reports;

namespace Suron.ProjectTracker.Views;

public partial class ProjectEditorWindow : Window
{
    public static string[] Statuses { get; } = ["", ..TrackingRules.ProjectStatuses];
    private readonly ProjectRepository _repository;
    private readonly ProjectRecord _project;
    private bool _isExporting;
    public ObservableCollection<TaskRecord> ProjectTasks { get; } = [];
    public ObservableCollection<ProjectUpdateRecord> Updates { get; } = [];

    public ProjectEditorWindow(ProjectRepository repository, ProjectRecord? existing)
    {
        InitializeComponent();
        _repository = repository;
        _project = existing?.Clone() ?? new ProjectRecord();
        AppLog.Info("UI.ProjectEditor", $"Editor initialized; projectId={_project.Id}");
        DataContext = _project;
        if (existing == null)
        {
            ProjectHeader.Text = "פרויקט חדש";
            ProjectCodeHeader.Text = "מזהה יוקצה אוטומטית בשמירה";
        }
        QuantityBox.Text = _project.Quantity?.ToString(CultureInfo.CurrentCulture) ?? "";
        RefreshDetails();
        Loaded += (_, _) => AdjustFields();
        Closing += (_, e) => { if (_isExporting) e.Cancel = true; };
    }

    private void RefreshDetails()
    {
        ProjectTasks.Clear();
        Updates.Clear();
        if (_project.Id == 0)
        {
            AppLog.Debug("UI.Project.RefreshDetails", "Skipped for unsaved project");
            return;
        }
        foreach (var task in _repository.GetTasks().Where(t => t.ProjectId == _project.Id)) ProjectTasks.Add(task);
        foreach (var update in _repository.GetProjectUpdates(_project.Id)) Updates.Add(update);
        AppLog.Debug("UI.Project.RefreshDetails", $"projectId={_project.Id}; tasks={ProjectTasks.Count}; updates={Updates.Count}");
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Info("UI.Project.Save", $"Save requested; projectId={_project.Id}; isNew={_project.Id == 0}");
        if (string.IsNullOrWhiteSpace(_project.Name) && string.IsNullOrWhiteSpace(_project.CustomerName)
            && string.IsNullOrWhiteSpace(_project.SuronPartNumber))
        {
            AppLog.Warn("UI.Project.Save", $"Validation failed: identifying fields empty; projectId={_project.Id}");
            MessageBox.Show(this, "יש להזין שם פרויקט, שם לקוח או מק״ט צורון.",
                "בדיקת נתונים", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var input = QuantityBox.Text.Trim();
        if (input.Length == 0) _project.Quantity = null;
        else if (double.TryParse(input, NumberStyles.Number, CultureInfo.CurrentCulture, out var quantity)
                 || double.TryParse(input, NumberStyles.Number, CultureInfo.InvariantCulture, out quantity))
        {
            if (quantity < 0)
            {
                AppLog.Warn("UI.Project.Save", $"Validation failed: negative quantity; projectId={_project.Id}");
                MessageBox.Show(this, "כמות לא יכולה להיות שלילית.", "בדיקת נתונים",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            _project.Quantity = quantity;
        }
        else
        {
            AppLog.Warn("UI.Project.Save", $"Validation failed: invalid quantity; projectId={_project.Id}");
            MessageBox.Show(this, "ערך הכמות אינו מספר תקין.", "בדיקת נתונים",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _project.Status ??= "";
        try
        {
            _repository.SaveProject(_project);
            AppLog.Info("UI.Project.Save", $"Project saved; projectId={_project.Id}");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.Save", $"Save failed; projectId={_project.Id}", ex);
            MessageBox.Show(this, ex.Message, "שגיאה בשמירה", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_isExporting) return;
        AppLog.Info("UI.Project.ExportPdf", $"Export requested; projectId={_project.Id}");
        var snapshot = _project.Clone();
        // Quantity is the only editor field that is not data-bound. Export the current input,
        // without mutating the project or committing any edits to SQLite.
        var input = QuantityBox.Text.Trim();
        if (input.Length == 0) snapshot.Quantity = null;
        else if ((double.TryParse(input, NumberStyles.Number, CultureInfo.CurrentCulture, out var quantity)
                  || double.TryParse(input, NumberStyles.Number, CultureInfo.InvariantCulture, out quantity))
                 && double.IsFinite(quantity) && quantity >= 0)
            snapshot.Quantity = quantity;
        else
        {
            AppLog.Warn("UI.Project.ExportPdf", $"Invalid quantity; projectId={snapshot.Id}");
            MessageBox.Show(this, "יש להזין כמות מספרית שאינה שלילית לפני הפקת הדוח.", "בדיקת נתונים",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var generatedAt = DateTime.Now;
        var code = snapshot.Id == 0 ? "Draft" : snapshot.Code;
        if (string.IsNullOrWhiteSpace(code)) code = snapshot.Id.ToString(CultureInfo.InvariantCulture);
        var safeCode = string.Concat(code.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (safeCode.Length > 60) safeCode = safeCode[..60];
        var dialog = new SaveFileDialog
        {
            Title = "שמירת דוח פרויקט",
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            OverwritePrompt = true,
            ValidateNames = true,
            FileName = $"Project_{safeCode}_{generatedAt:yyyyMMdd}.pdf"
        };
        if (dialog.ShowDialog(this) != true)
        {
            AppLog.Debug("UI.Project.ExportPdf", $"Export cancelled; projectId={snapshot.Id}");
            return;
        }

        if (!string.Equals(Path.GetExtension(dialog.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Warn("UI.Project.ExportPdf", $"Non-PDF destination rejected; projectId={snapshot.Id}");
            MessageBox.Show(this, "יש לבחור שם קובץ עם סיומת PDF.", "שמירת דוח", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _isExporting = true;
        ProjectDetailsScroll.IsEnabled = false;
        EditorActions.IsEnabled = false;
        ExportPdfButton.Content = "מפיק דוח...";
        bool exported = false;
        try
        {
            var html = await Task.Run(() =>
            {
                IReadOnlyList<TaskRecord> tasks = snapshot.Id == 0 ? [] :
                    _repository.GetTasks().Where(t => t.ProjectId == snapshot.Id).ToList();
                IReadOnlyList<ProjectUpdateRecord> updates = snapshot.Id == 0 ? [] :
                    _repository.GetProjectUpdates(snapshot.Id, includeAll: true);
                AppLog.Debug("UI.Project.ExportPdf", $"Report data loaded; projectId={snapshot.Id}; tasks={tasks.Count}; updates={updates.Count}");
                return ProjectReportHtml.Build(snapshot, tasks, updates, generatedAt);
            });
            await ProjectReportPdfService.ExportAsync(PdfRenderHost, html, dialog.FileName);
            exported = true;
            AppLog.Info("UI.Project.ExportPdf", $"Export completed; projectId={snapshot.Id}");
        }
        catch (WebView2RuntimeNotFoundException ex)
        {
            AppLog.Error("UI.Project.ExportPdf", "Microsoft Edge WebView2 Runtime is missing", ex);
            MessageBox.Show(this, "לא ניתן להפיק דוח. יש להתקין את Microsoft Edge WebView2 Runtime בעמדת העבודה.",
                "שגיאה בהפקת דוח", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.ExportPdf", $"Export failed; projectId={snapshot.Id}", ex);
            MessageBox.Show(this, $"הפקת הדוח נכשלה.\n{ex.Message}", "שגיאה בהפקת דוח",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isExporting = false;
            ProjectDetailsScroll.IsEnabled = true;
            EditorActions.IsEnabled = true;
            ExportPdfButton.Content = "הפק דוח PDF";
        }
        if (!exported) return;
        if (MessageBox.Show(this, "הדוח נשמר בהצלחה. האם לפתוח אותו כעת?", "דוח פרויקט",
                MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return;
        try
        {
            Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.ExportPdf", $"PDF saved but shell open failed; projectId={snapshot.Id}", ex);
            MessageBox.Show(this, "הדוח נשמר בהצלחה, אך לא ניתן לפתוח אותו באופן אוטומטי.",
                "פתיחת דוח", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Info("UI.Project.AddTask", $"Add task requested; projectId={_project.Id}");
        if (_project.Id == 0)
        {
            AppLog.Warn("UI.Project.AddTask", "Add task rejected: project not yet saved");
            MessageBox.Show(this, "שמור את הפרויקט לפני הוספת משימות.",
                "פרויקט חדש", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        OpenProjectTaskEditor(new TaskRecord { ProjectId = _project.Id });
    }

    private void EditTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskRecord task } || task.ProjectId != _project.Id)
            return;

        AppLog.Info("UI.Project.EditTask", $"Edit task requested; projectId={_project.Id}; taskId={task.Id}");
        OpenProjectTaskEditor(task);
    }

    private void OpenProjectTaskEditor(TaskRecord task)
    {
        var operation = task.Id == 0 ? "UI.Project.AddTask" : "UI.Project.EditTask";
        var saved = false;
        try
        {
            var editor = new TaskEditorWindow(_repository, _repository.GetProjects(), task) { Owner = this };
            var result = editor.ShowDialog();
            saved = result == true;
            AppLog.Info(operation, $"Task editor closed; projectId={_project.Id}; taskId={task.Id}; saved={saved}");
            if (result == true) RefreshDetails();
        }
        catch (Exception ex)
        {
            AppLog.Error(operation, $"Task editor or refresh failed; projectId={_project.Id}; taskId={task.Id}; saved={saved}", ex);
            MessageBox.Show(this, saved ? $"המשימה נשמרה, אך רענון הנתונים נכשל.\n{ex.Message}" : $"לא ניתן לפתוח את עורך המשימה.\n{ex.Message}",
                "שגיאה", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenLink_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Info("UI.Project.OpenLink", $"External link requested; projectId={_project.Id}");
        if (!Uri.TryCreate(_project.OneNoteUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != "onenote"))
        {
            AppLog.Warn("UI.Project.OpenLink", $"Link rejected: invalid URI or unsupported scheme; projectId={_project.Id}");
            MessageBox.Show(this, "יש להזין כתובת HTTP, HTTPS או OneNote תקינה.",
                "פתיחת קישור", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            AppLog.Info("UI.Project.OpenLink", $"Shell launch requested; projectId={_project.Id}; scheme={uri.Scheme}");
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.OpenLink", $"Shell launch failed; projectId={_project.Id}", ex);
            MessageBox.Show(this, ex.Message, "לא ניתן לפתוח קישור", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        AppLog.Info("UI.Project.Cancel", $"User cancelled editor; projectId={_project.Id}");
        DialogResult = false;
    }
    private void Editor_SizeChanged(object sender, SizeChangedEventArgs e) => AdjustFields();
    private void AdjustFields()
    {
        if (ProjectFields != null) ProjectFields.Columns = ActualWidth < 760 ? 1 : 2;
    }
}
