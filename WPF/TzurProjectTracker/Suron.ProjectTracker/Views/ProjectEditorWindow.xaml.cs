using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using System.Windows;
using System.Windows.Controls;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Models;
using Suron.ProjectTracker.Reports;
using Suron.ProjectTracker.Services;
using Suron.ProjectTracker.ViewModels;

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
        OrderLinesView.Configure(repository, _project.Id);
        if (existing == null)
        {
            ProjectHeader.Text = "פרויקט חדש";
            ProjectCodeHeader.Text = "מזהה יוקצה אוטומטית בשמירה";
        }
        QuantityBox.Text = _project.Quantity?.ToString(CultureInfo.CurrentCulture) ?? "";
        RefreshDetails();
        RefreshHierarchy();
        Loaded += (_, _) => AdjustFields();
        Closing += (_, e) => { if (_isExporting || _isUpdatingFileLinks || _isCreatingCalendarEvent || ProjectContactsView.IsChanging || OrderLinesView.IsChanging) e.Cancel = true; };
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
        FileLinkDropZone.IsEnabled = _project.Id != 0;
        if (!_isUpdatingFileLinks)
        {
            FileLinkDropHint.Text = _project.Id == 0
                ? "יש לשמור את הפרויקט לפני שניתן להוסיף קבצים."
                : "יישמרו רק הנתיבים המקוריים, ללא העתקה או העלאה של הקבצים.";
            FileLinkDropHint.ClearValue(TextBlock.ForegroundProperty);
        }
        FileLinksHeading.Text = $"קבצים מקושרים ({links.Count})";
        NoFileLinksText.Text = _project.Id == 0 ? "יש לשמור את הפרויקט לפני הוספת קישורים לקבצים." : "טרם נוספו קישורים לקבצים.";
        NoFileLinksText.Visibility = links.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ProjectFileLinksGrid.ItemsSource = links;
        ProjectFileLinksGrid.Visibility = links.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void FileLinkDropZone_DragOver(object sender, DragEventArgs e)
    {
        bool canDrop = _project.Id != 0 && !_isUpdatingFileLinks &&
                       e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = !canDrop ? DragDropEffects.None
            : (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link
            : (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
            : DragDropEffects.None;
        FileLinkDropZone.Background = (System.Windows.Media.Brush)FindResource(
            e.Effects == DragDropEffects.None ? "Canvas" : "SoftAccent");
        e.Handled = true;
    }

    private void FileLinkDropZone_DragLeave(object sender, DragEventArgs e)
    {
        FileLinkDropZone.Background = (System.Windows.Media.Brush)FindResource("Canvas");
        e.Handled = true;
    }

    private async void FileLinkDropZone_Drop(object sender, DragEventArgs e)
    {
        FileLinkDropZone.Background = (System.Windows.Media.Brush)FindResource("Canvas");
        e.Handled = true;

        if (_project.Id == 0 || _isUpdatingFileLinks ||
            !e.Data.GetDataPresent(DataFormats.FileDrop) ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0)
            return;

        long projectId = _project.Id;
        _isUpdatingFileLinks = true;
        FileLinksPanel.IsEnabled = EditorActions.IsEnabled = false;
        FileLinkDropHint.Text = "שומר קישורים לקבצים...";
        try
        {
            // Use exactly the same validation and repository write path as the manual editor.
            // Each dropped item stores a reference only; no file contents are opened or copied.
            var result = await Task.Run(() =>
            {
                int added = 0;
                int skipped = 0;
                int failed = 0;
                for (int index = 0; index < paths.Length; index++)
                {
                    string path = paths[index];
                    if (Directory.Exists(path) || !ProjectFileTarget.TryNormalize(path, out var target))
                    {
                        skipped++;
                        continue;
                    }
                    try
                    {
                        _repository.SaveProjectFileLink(new ProjectFileLinkRecord
                        {
                            ProjectId = projectId,
                            Target = target,
                            Description = string.Empty
                        });
                        added++;
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        AppLog.Error("UI.Project.FileLink.Drop.Save",
                            $"projectId={projectId}; itemIndex={index}; itemCount={paths.Length}", ex);
                    }
                }
                return (Added: added, Skipped: skipped, Failed: failed);
            });

            // Refresh from the database, preserving existing grid, actions and ordering.
            var links = await Task.Run(() => _repository.GetProjectFileLinks(projectId));
            DisplayFileLinks(links);
            FileLinkDropHint.Text = $"נוספו {result.Added} קישורים. " +
                                    (result.Skipped + result.Failed > 0
                                        ? $"לא נוספו {result.Skipped + result.Failed} פריטים (תיקיות, נתיבים לא תקינים או שגיאות שמירה)."
                                        : "הקבצים המקוריים לא שונו.");
            FileLinkDropHint.Foreground = (System.Windows.Media.Brush)FindResource(
                result.Skipped + result.Failed > 0 ? "Warning" : "Success");
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Project.FileLink.Drop", $"projectId={projectId}; itemCount={paths.Length}", ex);
            FileLinkDropHint.Text = "שמירת הקישורים או רענון הרשימה נכשלו. יש לבדוק את הקישורים הקיימים לפני ניסיון חוזר.";
            FileLinkDropHint.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            MessageBox.Show(this, $"לא ניתן להשלים את הפעולה.\n{ex.Message}",
                "קישורים לקבצים", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isUpdatingFileLinks = false;
            FileLinksPanel.IsEnabled = EditorActions.IsEnabled = true;
        }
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

    private void OpenProjectCalendar_Click(object sender, RoutedEventArgs e)
    {
        if (_isCreatingCalendarEvent || _isExporting || _isUpdatingFileLinks || ProjectContactsView.IsChanging) return;
        if (sender is not Button { Tag: string tag }) return;

        DatePicker datePicker;
        string dateLabel;
        switch (tag)
        {
            case "Delivery":
                datePicker = DeliveryDatePicker;
                dateLabel = "אספקה";
                break;
            case "FollowUp":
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
            AppLog.Warn(operation, $"Invalid or missing date; projectId={_project.Id}; kind={tag}");
            MessageBox.Show(this, $"יש לבחור תאריך {dateLabel} תקין לפני הוספה ליומן.", "יומן Outlook",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // Use the current editor values; the project does not have to be saved first.
        string title = string.IsNullOrWhiteSpace(_project.DisplayTitle) ? "פרויקט חדש" : _project.DisplayTitle.Trim();
        string code = _project.Code?.Trim() ?? string.Empty;
        string projectLabel = code.Length > 0 && !string.Equals(code, title, StringComparison.Ordinal)
            ? $"{code} · {title}" : title;
        string subject = $"{dateLabel} – {projectLabel}";

        _isCreatingCalendarEvent = true;
        try
        {
            AppLog.Info(operation, $"Opening calendar dialog; projectId={_project.Id}; kind={tag}; date={selectedDate:yyyy-MM-dd}");
            var viewModel = new OutlookAppointmentViewModel(new OutlookCalendarService(), subject, selectedDate.Date);
            var dialog = new OutlookAppointmentWindow(viewModel, dateLabel) { Owner = this };
            dialog.ShowDialog();
        }
        catch (Exception ex)
        {
            AppLog.Error(operation, $"Calendar dialog failed; projectId={_project.Id}; kind={tag}", ex);
            MessageBox.Show(this, $"לא ניתן לפתוח את חלון יומן Outlook.\n{ex.Message}", "יומן Outlook",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _isCreatingCalendarEvent = false;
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


// Presentation-only converters. The stored link target is never changed.
public sealed class ProjectFileLinkNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return ProjectFileLinkPresentation.GetFileName(value as string);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

public sealed class ProjectFileLinkIconConverter : IValueConverter
{
    private const uint FileAttributeNormal = 0x80;
    private const uint ShgfiIcon = 0x00000100;
    private const uint ShgfiSmallIcon = 0x00000001;
    private const uint ShgfiUseFileAttributes = 0x00000010;
    private static readonly Dictionary<string, ImageSource?> CachedIcons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object CacheLock = new();

    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var target = value as string;
        var fileName = ProjectFileLinkPresentation.GetFileName(target);
        bool isWeb = Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
                     (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        string extension = Path.GetExtension(fileName);
        string iconKey = !string.IsNullOrWhiteSpace(extension) && extension.Length <= 20
            ? extension
            : isWeb ? ".url" : ".file";

        lock (CacheLock)
        {
            if (CachedIcons.TryGetValue(iconKey, out var icon)) return icon;
            icon = LoadIcon(iconKey);
            CachedIcons[iconKey] = icon;
            return icon;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }

    private static ImageSource? LoadIcon(string extension)
    {
        var info = new ShFileInfo();
        try
        {
            // SHGFI_USEFILEATTRIBUTES resolves the registered file-type icon without touching the target file.
            IntPtr result = SHGetFileInfo(extension, FileAttributeNormal, ref info,
                (uint)Marshal.SizeOf<ShFileInfo>(),
                ShgfiIcon | ShgfiSmallIcon | ShgfiUseFileAttributes);
            if (result == IntPtr.Zero || info.IconHandle == IntPtr.Zero) return null;

            var bitmap = Imaging.CreateBitmapSourceFromHIcon(info.IconHandle, Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(20, 20));
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or
                                   ExternalException or ArgumentException)
        {
            return null;
        }
        finally
        {
            if (info.IconHandle != IntPtr.Zero) DestroyIcon(info.IconHandle);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr IconHandle;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info,
        uint infoSize, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);
}

internal static class ProjectFileLinkPresentation
{
    internal static string GetFileName(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) return string.Empty;

        if (Uri.TryCreate(target, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            // Ignore URL queries/fragments; decode only the final path segment.
            string path = uri.AbsolutePath.TrimEnd('/');
            int slash = path.LastIndexOf('/');
            string segment = Uri.UnescapeDataString(path.Substring(slash + 1));
            return segment.Length > 0 ? segment : uri.Host;
        }

        string normalized = target.TrimEnd('\\', '/');
        int separator = normalized.LastIndexOfAny(['\\', '/']);
        string name = normalized.Substring(separator + 1);
        return name.Length > 0 ? name : target;
    }
}
