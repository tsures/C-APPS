using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using System.Windows;
using System.Windows.Controls;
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
    private bool _isUpdatingFileLinks;
    private bool _isCreatingCalendarEvent;
    public ObservableCollection<TaskRecord> ProjectTasks { get; } = [];
    public ObservableCollection<ProjectUpdateRecord> Updates { get; } = [];

    public ProjectEditorWindow(ProjectRepository repository, ProjectRecord? existing)
    {
        InitializeComponent();
        _repository = repository;
        _project = existing?.Clone() ?? new ProjectRecord();
        AppLog.Info("UI.ProjectEditor", $"Editor initialized; projectId={_project.Id}");
        DataContext = _project;
        ProjectContactsView.Configure(repository, _project.Id);
        if (existing == null)
        {
            ProjectHeader.Text = "פרויקט חדש";
            ProjectCodeHeader.Text = "מזהה יוקצה אוטומטית בשמירה";
        }
        QuantityBox.Text = _project.Quantity?.ToString(CultureInfo.CurrentCulture) ?? "";
        RefreshDetails();
        RefreshHierarchy();
        Loaded += (_, _) => AdjustFields();
        Closing += (_, e) => { if (_isExporting || _isUpdatingFileLinks || _isCreatingCalendarEvent || ProjectContactsView.IsChanging) e.Cancel = true; };
    }

    private void RefreshDetails()
    {
        ProjectTasks.Clear();
        Updates.Clear();
        RefreshFileLinks();
        if (ProjectContactsView.IsLoaded) _ = ProjectContactsView.RefreshAsync();
        if (_project.Id == 0)
        {
            AppLog.Debug("UI.Project.RefreshDetails", "Skipped for unsaved project");
            return;
        }
        foreach (var task in _repository.GetTasks().Where(t => t.ProjectId == _project.Id)) ProjectTasks.Add(task);
        foreach (var update in _repository.GetProjectUpdates(_project.Id)) Updates.Add(update);
        AppLog.Debug("UI.Project.RefreshDetails", $"projectId={_project.Id}; tasks={ProjectTasks.Count}; updates={Updates.Count}");
    }

    private void RefreshHierarchy()
    {
        bool isNew = _project.Id == 0;
        NewMasterCheck.Visibility = isNew ? Visibility.Visible : Visibility.Collapsed;
        ToggleMasterButton.Visibility = Visibility.Collapsed;
        MasterChildrenPanel.Visibility = Visibility.Collapsed;
        ChildOfPanel.Visibility = Visibility.Collapsed;
        ChildCandidateBox.ItemsSource = null;
        ChildProjectsGrid.ItemsSource = null;
        if (isNew)
        {
            HierarchyNotice.Text = "ניתן לסמן פרויקט חדש כפרויקט אב. לאחר השמירה יהיה אפשר לשייך אליו פרויקטי בן קיימים.";
            UpdateHierarchyHeader(NewMasterCheck.IsChecked == true ? "פרויקט אב (חדש)" : "פרויקט עצמאי", NewMasterCheck.IsChecked == true, false);
            return;
        }

        var projects = _repository.GetProjects();
        var current = projects.FirstOrDefault(p => p.Id == _project.Id)
            ?? throw new InvalidOperationException("הפרויקט לא נמצא במסד הנתונים.");
        // Do not replace the edit buffer: the user may have unsaved changes to project fields.
        _project.IsMaster = current.IsMaster;
        _project.MasterProjectId = current.MasterProjectId;
        _project.MasterProjectLabel = current.MasterProjectLabel;
        UpdateHierarchyHeader(current.ProjectRole, current.IsMaster, current.MasterProjectId.HasValue);
        if (current.IsMaster)
        {
            var children = projects.Where(p => p.MasterProjectId == current.Id).ToList();
            var candidates = projects.Where(p => p.Id != current.Id && !p.IsMaster && !p.MasterProjectId.HasValue).ToList();
            HierarchyNotice.Text = "שיוך וניתוק פרויקטים נשמרים מיד, בנפרד משמירת פרטי העבודה. כל פרויקט בן שומר על הנתונים והמשימות שלו.";
            ToggleMasterButton.Content = "בטל הגדרת פרויקט אב";
            ToggleMasterButton.IsEnabled = children.Count == 0;
            ToggleMasterButton.ToolTip = children.Count == 0 ? "החזר לפרויקט עצמאי" : "יש לנתק את כל פרויקטי הבן תחילה";
            ToggleMasterButton.Visibility = Visibility.Visible;
            ChildCountText.Text = $"פרויקטי בן ({children.Count})";
            ChildCandidateBox.ItemsSource = candidates;
            ChildCandidateBox.IsEnabled = candidates.Count != 0;
            ChildCandidateBox.ToolTip = candidates.Count == 0 ? "אין פרויקטים עצמאיים זמינים לשיוך" : "בחר פרויקט עצמאי לשיוך";
            ChildProjectsGrid.ItemsSource = children;
            NoChildrenText.Visibility = children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ChildProjectsGrid.Visibility = children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            MasterChildrenPanel.Visibility = Visibility.Visible;
        }
        else if (current.MasterProjectId.HasValue)
        {
            HierarchyNotice.Text = "פרויקט בן אינו יכול לשמש כפרויקט אב. להסרת השיוך אין השפעה על פרטי העבודה או על משימותיה.";
            MasterProjectLabelText.Text = current.MasterProjectLabel;
            ChildOfPanel.Visibility = Visibility.Visible;
        }
        else
        {
            HierarchyNotice.Text = "פרויקט עצמאי. אפשר להגדיר אותו כפרויקט אב, או לשייך אותו מתוך כרטיס של פרויקט אב קיים. שינוי ההגדרה נשמר מיד.";
            ToggleMasterButton.Content = "הגדר כפרויקט אב";
            ToggleMasterButton.IsEnabled = true;
            ToggleMasterButton.ToolTip = "אפשר לשייך לפרויקט זה פרויקטי בן";
            ToggleMasterButton.Visibility = Visibility.Visible;
        }
    }

    private void UpdateHierarchyHeader(string role, bool isMaster, bool isChild)
    {
        HierarchyHeaderText.Text = role;
        HierarchyHeaderBadge.Background = (System.Windows.Media.Brush)FindResource(isMaster ? "Sidebar" : isChild ? "SoftAccent" : "Canvas");
        HierarchyHeaderText.Foreground = isMaster ? System.Windows.Media.Brushes.White
            : (System.Windows.Media.Brush)FindResource(isChild ? "Accent" : "Muted");
    }

    private void NewMasterCheck_Click(object sender, RoutedEventArgs e)
    {
        bool selected = NewMasterCheck.IsChecked == true;
        UpdateHierarchyHeader(selected ? "פרויקט אב (חדש)" : "פרויקט עצמאי", selected, false);
    }

    private void ChildCandidate_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (AssignChildButton != null) AssignChildButton.IsEnabled = ChildCandidateBox?.SelectedItem is ProjectRecord;
    }

    private void ToggleMaster_Click(object sender, RoutedEventArgs e)
    {
        if (_project.Id == 0 || _project.MasterProjectId.HasValue) return;
        RunHierarchyAction(() => _repository.SetMasterProject(_project.Id, !_project.IsMaster));
    }

    private void AssignChild_Click(object sender, RoutedEventArgs e)
    {
        if (!_project.IsMaster || ChildCandidateBox.SelectedItem is not ProjectRecord child) return;
        RunHierarchyAction(() => _repository.AssignChildProject(_project.Id, child.Id));
    }

    private void DetachChild_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ProjectRecord child } || !_project.IsMaster || child.MasterProjectId != _project.Id)
            return;
        if (ConfirmDetach(child.Label)) RunHierarchyAction(() => _repository.DetachChildProject(_project.Id, child.Id));
    }

    private void DetachFromMaster_Click(object sender, RoutedEventArgs e)
    {
        if (_project.MasterProjectId is not long masterId) return;
        if (ConfirmDetach(_project.Label)) RunHierarchyAction(() => _repository.DetachChildProject(masterId, _project.Id));
    }

    private bool ConfirmDetach(string label) => MessageBox.Show(this,
        $"להסיר את שיוך הפרויקט {label}?\nהפרויקט, משימותיו והיסטוריית העדכונים שלו לא יימחקו.",
        "הסרת שיוך", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void OpenChild_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ProjectRecord child }) return;
        try
        {
            // Reload before opening: a different editor may have updated or detached this child.
            var current = _repository.GetProjects().FirstOrDefault(p => p.Id == child.Id && p.MasterProjectId == _project.Id);
            if (current is null) throw new InvalidOperationException("שיוך הפרויקט השתנה. יש לרענן את הרשימה.");
            var editor = new ProjectEditorWindow(_repository, current) { Owner = this };
            editor.ShowDialog();
            RefreshDetails();
            RefreshHierarchy();
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.OpenChild", $"Failed; masterId={_project.Id}; childId={child.Id}", ex);
            MessageBox.Show(this, ex.Message, "פתיחת פרויקט בן", MessageBoxButton.OK, MessageBoxImage.Error);
            TryRefreshHierarchy();
        }
    }

    private void RunHierarchyAction(Action action)
    {
        bool saved = false;
        try
        {
            action();
            saved = true;
            RefreshHierarchy();
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.Hierarchy", $"Hierarchy operation failed; projectId={_project.Id}; saved={saved}", ex);
            MessageBox.Show(this, saved ? $"השינוי נשמר, אך רענון הרשימה נכשל.\n{ex.Message}" : ex.Message,
                "קשרי פרויקטים", MessageBoxButton.OK, MessageBoxImage.Error);
            TryRefreshHierarchy();
        }
    }

    private void TryRefreshHierarchy()
    {
        try { RefreshHierarchy(); }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.Hierarchy", $"Unable to refresh hierarchy; projectId={_project.Id}", ex);
            // Hide actions based on potentially stale state until the editor is reopened.
            ToggleMasterButton.Visibility = Visibility.Collapsed;
            MasterChildrenPanel.Visibility = Visibility.Collapsed;
            ChildOfPanel.Visibility = Visibility.Collapsed;
            HierarchyNotice.Text = "לא ניתן לרענן את קשרי הפרויקט. יש לסגור ולפתוח שוב את הכרטיס.";
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ProjectContactsView.IsChanging)
        {
            MessageBox.Show(this, "מתבצע עדכון של אנשי הקשר. יש לסיים אותו לפני שמירת הפרויקט.", "אנשי קשר", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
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
            _repository.SaveProject(_project, createAsMaster: _project.Id == 0 && NewMasterCheck.IsChecked == true);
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

    private void RefreshFileLinks()
    {
        var links = _project.Id == 0 ? new List<ProjectFileLinkRecord>() : _repository.GetProjectFileLinks(_project.Id);
        DisplayFileLinks(links);
    }

    private void DisplayFileLinks(List<ProjectFileLinkRecord> links)
    {
        AddFileLinkButton.IsEnabled = _project.Id != 0;
        FileLinksHeading.Text = $"קבצים מקושרים ({links.Count})";
        NoFileLinksText.Text = _project.Id == 0 ? "יש לשמור את הפרויקט לפני הוספת קישורים לקבצים." : "טרם נוספו קישורים לקבצים.";
        NoFileLinksText.Visibility = links.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ProjectFileLinksGrid.ItemsSource = links;
        ProjectFileLinksGrid.Visibility = links.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AddFileLink_Click(object sender, RoutedEventArgs e)
    {
        if (_project.Id == 0 || _isUpdatingFileLinks) return;
        OpenFileLinkEditor(null);
    }

    private void EditFileLink_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingFileLinks || sender is not FrameworkElement { DataContext: ProjectFileLinkRecord link } ||
            link.ProjectId != _project.Id) return;
        OpenFileLinkEditor(link);
    }

    private void OpenFileLinkEditor(ProjectFileLinkRecord? link)
    {
        bool saved = false;
        try
        {
            var editor = new ProjectFileLinkEditorWindow(_repository, _project.Id, link) { Owner = this };
            saved = editor.ShowDialog() == true;
            if (saved) RefreshFileLinks();
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.FileLink.Edit", $"projectId={_project.Id}; linkId={link?.Id}; saved={saved}", ex);
            MessageBox.Show(this, saved ? $"הקישור נשמר, אך רענון הרשימה נכשל.\n{ex.Message}" : ex.Message,
                "קישורים לקבצים", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DeleteFileLink_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdatingFileLinks || sender is not FrameworkElement { DataContext: ProjectFileLinkRecord link } ||
            link.ProjectId != _project.Id) return;
        if (MessageBox.Show(this, "להסיר את הקישור מהפרויקט? הקובץ עצמו לא יימחק.", "הסרת קישור",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        _isUpdatingFileLinks = true;
        FileLinksPanel.IsEnabled = EditorActions.IsEnabled = false;
        bool deleted = false;
        try
        {
            await Task.Run(() => _repository.DeleteProjectFileLink(link.ProjectId, link.Id));
            deleted = true;
            var links = await Task.Run(() => _repository.GetProjectFileLinks(link.ProjectId));
            DisplayFileLinks(links);
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.FileLink.Delete", $"projectId={_project.Id}; linkId={link.Id}; deleted={deleted}", ex);
            MessageBox.Show(this, deleted ? $"הקישור הוסר, אך רענון הרשימה נכשל.\n{ex.Message}" : ex.Message,
                "קישורים לקבצים", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isUpdatingFileLinks = false;
            FileLinksPanel.IsEnabled = EditorActions.IsEnabled = true;
        }
    }

    private async void OpenFileLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ProjectFileLinkRecord link } button ||
            link.ProjectId != _project.Id) return;
        if (!ProjectFileTarget.TryNormalize(link.Target, out var target))
        {
            MessageBox.Show(this, "הקישור אינו תקין או שסוג הכתובת אינו נתמך.", "פתיחת קובץ",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        button.IsEnabled = false;
        try
        {
            await Task.Run(() =>
            {
                bool isWeb = target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                             target.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
                if (!isWeb && !File.Exists(target))
                    throw new FileNotFoundException("הקובץ לא נמצא או שאינו נגיש. בדוק את הנתיב ואת הרשאות הגישה.");
                using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            });
            AppLog.Info("UI.Project.FileLink.Open", $"projectId={link.ProjectId}; linkId={link.Id}");
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.FileLink.Open", $"projectId={link.ProjectId}; linkId={link.Id}", ex);
            if (IsLoaded)
                MessageBox.Show(this, $"לא ניתן לפתוח את הקובץ או הקישור.\n{ex.Message}", "פתיחת קובץ",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            button.IsEnabled = true;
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

    private void CalendarOptions_Click(object sender, RoutedEventArgs e)
    {
        if (_isCreatingCalendarEvent || _isExporting || _isUpdatingFileLinks || ProjectContactsView.IsChanging) return;
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private async void OpenCalendarEvent_Click(object sender, RoutedEventArgs e) =>
        await CreateCalendarEventAsync(sender, openEvent: true);

    private async void SaveCalendarEvent_Click(object sender, RoutedEventArgs e) =>
        await CreateCalendarEventAsync(sender, openEvent: false);

    private async Task CreateCalendarEventAsync(object sender, bool openEvent)
    {
        if (_isCreatingCalendarEvent || _isExporting || _isUpdatingFileLinks || ProjectContactsView.IsChanging) return;
        if (sender is not MenuItem { Tag: string tag }) return;
        ProjectCalendarDateKind kind;
        DatePicker datePicker;
        string dateLabel;
        switch (tag)
        {
            case "Delivery":
                kind = ProjectCalendarDateKind.Delivery;
                datePicker = DeliveryDatePicker;
                dateLabel = "אספקה";
                break;
            case "FollowUp":
                kind = ProjectCalendarDateKind.FollowUp;
                datePicker = FollowUpDatePicker;
                dateLabel = "מעקב";
                break;
            default:
                return;
        }

        const string operation = "UI.Project.Calendar";
        if (Validation.GetHasError(datePicker) || datePicker.SelectedDate is not DateTime selectedDate ||
            selectedDate.Date == DateTime.MaxValue.Date)
        {
            AppLog.Warn(operation, $"Invalid or missing date; projectId={_project.Id}; kind={kind}");
            MessageBox.Show(this, $"יש לבחור תאריך {dateLabel} תקין לפני הוספה ליומן.", "יומן Outlook",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Work with the current editor values, including dates not yet saved to SQLite.
        var snapshot = _project.Clone();
        DateTime date = selectedDate.Date;
        string? path = null;
        _isCreatingCalendarEvent = true;
        ProjectDetailsScroll.IsEnabled = false;
        EditorActions.IsEnabled = false;
        try
        {
            if (!openEvent)
            {
                var dialog = new SaveFileDialog
                {
                    Title = "שמירת קובץ אירוע ליומן Outlook",
                    Filter = "iCalendar (*.ics)|*.ics",
                    DefaultExt = ".ics",
                    AddExtension = true,
                    ValidateNames = true,
                    OverwritePrompt = true,
                    FileName = ProjectCalendarService.SuggestedFileName(kind, date)
                };
                if (dialog.ShowDialog(this) != true) return;
                if (!string.Equals(Path.GetExtension(dialog.FileName), ".ics", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, "יש לבחור קובץ עם סיומת .ics.", "יומן Outlook",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                path = dialog.FileName;
            }

            AppLog.Info(operation, $"Calendar event requested; projectId={snapshot.Id}; kind={kind}; date={date:yyyy-MM-dd}; open={openEvent}");
            string contents = ProjectCalendarService.BuildEvent(snapshot, kind, date);
            if (openEvent)
            {
                string temporaryFile = await Task.Run(() => ProjectCalendarService.CreateTemporaryFile(contents));
                try
                {
                    await Task.Run(() => ProjectCalendarService.OpenFile(temporaryFile));
                    AppLog.Info(operation, $"Shell launch requested; projectId={snapshot.Id}; kind={kind}");
                }
                catch (Exception ex)
                {
                    AppLog.Error(operation, $"Calendar shell launch failed; projectId={snapshot.Id}; kind={kind}", ex);
                    MessageBox.Show(this,
                        "קובץ האירוע נוצר, אך לא ניתן לפתוח אותו אוטומטית. בחר באפשרות 'שמור קובץ לייבוא ל-Outlook' וייבא אותו ליומן.\n" + ex.Message,
                        "פתיחת אירוע Outlook", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else
            {
                // The user explicitly selected the destination and approved any overwrite.
                string destination = path!;
                await Task.Run(() => ProjectCalendarService.SaveFile(destination, contents));
                AppLog.Info(operation, $"Calendar file saved; projectId={snapshot.Id}; kind={kind}");
                MessageBox.Show(this,
                    "קובץ האירוע נשמר.\n\nב-Outlook החדש: פתח את לוח השנה, בחר 'הוסף לוח שנה', 'העלה מקובץ' ובחר את הקובץ ואת היומן הרצוי.\n\n" + destination,
                    "יומן Outlook", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error(operation, $"Calendar export failed; projectId={snapshot.Id}; kind={kind}", ex);
            MessageBox.Show(this, $"לא ניתן ליצור את קובץ האירוע.\n{ex.Message}", "יומן Outlook",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isCreatingCalendarEvent = false;
            ProjectDetailsScroll.IsEnabled = true;
            EditorActions.IsEnabled = true;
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
        if (ProjectContactsView.IsChanging) return;
        AppLog.Info("UI.Project.Cancel", $"User cancelled editor; projectId={_project.Id}");
        DialogResult = false;
    }
    private void Editor_SizeChanged(object sender, SizeChangedEventArgs e) => AdjustFields();
    private void AdjustFields()
    {
        if (ProjectFields != null) ProjectFields.Columns = ActualWidth < 760 ? 1 : 2;
    }
}
