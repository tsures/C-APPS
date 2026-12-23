using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using Suron.ProjectTracker.Infrastructure;
using System.Windows.Input;
using Microsoft.Win32;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Models;
using Suron.ProjectTracker.ViewModels;

namespace Suron.ProjectTracker.Views;

public partial class MainWindow : Window
{
    private readonly ProjectRepository _repository;
    private readonly MainViewModel _vm;
    private bool _backupInProgress;
    private bool _chromePaddingUpdateQueued;

    public MainWindow(ProjectRepository repository)
    {
        InitializeComponent();
        _repository = repository;
        _vm = new MainViewModel(repository);
        DataContext = _vm;
        ContactManagerView.Configure(repository);
        _vm.ContactsRefreshRequested += () => _ = ContactManagerView.RefreshAsync();
        ContactManagerView.ContactsChanged += async () =>
        {
            try { await _vm.RefreshContactActivityAsync(); }
            catch (Exception ex)
            {
                AppLog.Error("UI.Contacts.RefreshActivity", "Contact change committed; activity refresh failed", ex);
            }
        };
        InitializeProjectColumnHeaders();
        _vm.EditProjectRequested += OpenProjectEditor;
        _vm.EditTaskRequested += OpenTaskEditor;
        _vm.DeleteTaskRequested += DeleteTask;
        _vm.ImportRequested += ImportExcel;
        _vm.BackupRequested += Backup;
        _vm.DatabaseSettingsRequested += OpenDatabaseSettings;
        Loaded += (_, _) =>
        {
            UpdateResponsiveLayout();
            QueueChromePaddingUpdate();
        };
        StateChanged += (_, _) => QueueChromePaddingUpdate();
        LocationChanged += (_, _) => QueueChromePaddingUpdate();
        DpiChanged += (_, _) => QueueChromePaddingUpdate();
        Closing += (_, e) =>
        {
            if (_backupInProgress || ContactManagerView.IsChanging) e.Cancel = true;
        };
        Closed += (_, _) => AppLog.Info("UI.MainWindow", "Main window closed");
        AppLog.Info("UI.MainWindow", "Main window initialized");
    }


    private void OpenProjectEditor(ProjectRecord? project)
    {
        AppLog.Info("UI.ProjectEditor", $"Open requested; projectId={project?.Id}; isNew={project is null}");
        string stage = "Creating ProjectEditorWindow";

        try
        {
            var editor = new ProjectEditorWindow(_repository, project)
            {
                Owner = this
            };

            stage = "Showing ProjectEditorWindow";
            var result = editor.ShowDialog();
            AppLog.Info("UI.ProjectEditor", $"Dialog closed; projectId={project?.Id}; saved={result == true}");

            stage = "Refreshing MainViewModel";
            _vm.Refresh();
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.ProjectEditor", $"Failed at {stage}; projectId={project?.Id}", ex);
            MessageBox.Show(
                this,
                $"Failed at: {stage}\n\n{ex}",
                "Project Editor Error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }


    private void OpenTaskEditor(TaskRecord? task)
    {
        AppLog.Info("UI.TaskEditor", $"Open requested; taskId={task?.Id}; isNew={task is null}");
        var editor = new TaskEditorWindow(_repository, _repository.GetProjects(), task) { Owner = this };
        var result = editor.ShowDialog();
        AppLog.Info("UI.TaskEditor", $"Dialog closed; taskId={task?.Id}; saved={result == true}");
        _vm.Refresh();
    }

    private void DeleteTask(TaskRecord task)
    {
        AppLog.Info("UI.DeleteTask", $"Confirmation requested; taskId={task.Id}");
        if (MessageBox.Show(this, $"למחוק את המשימה {task.Code}?\nלא ניתן לבטל פעולה זו.",
            "אישור מחיקה", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            AppLog.Info("UI.DeleteTask", $"Cancelled; taskId={task.Id}");
            return;
        }
        AppLog.Info("UI.DeleteTask", $"Confirmed; taskId={task.Id}");
        TryAction(() =>
        {
            _repository.DeleteTask(task.Id);
            _vm.Refresh();
            AppLog.Info("UI.DeleteTask", $"Delete completed; taskId={task.Id}");
        });
    }

    private void ImportExcel()
    {
        AppLog.Info("UI.ImportExcel", "File selection requested");
        var picker = new OpenFileDialog
        {
            Title = "בחר קובץ מעקב עבודות",
            Filter = "Excel workbook (*.xlsx)|*.xlsx",
            CheckFileExists = true
        };
        if (picker.ShowDialog(this) != true)
        {
            AppLog.Info("UI.ImportExcel", "File selection cancelled");
            return;
        }
        AppLog.Info("UI.ImportExcel", $"File selected; path={picker.FileName}");
        if (MessageBox.Show(this,
                "ייבוא נתוני Excel יעדכן פרויקטים ומשימות עם מזהים תואמים.\n" +
                "המידע הקיים יוחלף בשדות המיובאים. להמשיך?",
                "אישור ייבוא", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            AppLog.Info("UI.ImportExcel", "Import confirmation declined");
            return;
        }
        AppLog.Info("UI.ImportExcel", "Import confirmed");
        TryAction(() =>
        {
            var result = _repository.ImportExcel(picker.FileName);
            _vm.Refresh();
            AppLog.Info("UI.ImportExcel", $"Import completed; projects={result.Projects}; tasks={result.Tasks}");
            MessageBox.Show(this, $"הייבוא הסתיים.\nפרויקטים: {result.Projects}\nמשימות: {result.Tasks}",
                "ייבוא Excel", MessageBoxButton.OK, MessageBoxImage.Information);
        });
    }

    private async void Backup()
    {
        if (_backupInProgress) return;
        AppLog.Info("UI.Backup", "Destination selection requested");
        try
        {
            var picker = new SaveFileDialog
            {
                Title = "בחר קובץ חדש לגיבוי SQLite",
                Filter = "SQLite database (*.db)|*.db",
                DefaultExt = ".db",
                AddExtension = true,
                FileName = $"suron_projects_{DateTime.Now:yyyyMMdd_HHmmss}.db",
                OverwritePrompt = false
            };
            if (picker.ShowDialog(this) != true)
            {
                AppLog.Info("UI.Backup", "Backup cancelled");
                return;
            }
            AppLog.Info("UI.Backup", $"Destination selected; path={picker.FileName}");
            _backupInProgress = true;
            IsEnabled = false;
            try
            {
                await Task.Run(() => _repository.Backup(picker.FileName));
            }
            finally
            {
                IsEnabled = true;
                _backupInProgress = false;
            }
            AppLog.Info("UI.Backup", "Backup completed");
            MessageBox.Show(this, "קובץ הגיבוי נוצר בהצלחה.",
                "גיבוי", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.Backup", "Backup failed", ex);
            MessageBox.Show(this, ex.Message, "שגיאה בגיבוי", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenDatabaseSettings()
    {
        AppLog.Info("UI.DatabaseSettings", "Settings dialog requested");
        TryAction(() =>
        {
            var editor = new DatabaseSettingsWindow(_repository.DatabasePath) { Owner = this };
            var result = editor.ShowDialog();
            AppLog.Info("UI.DatabaseSettings", $"Dialog closed; saved={result == true}");
            if (result == true)
            {
                MessageBox.Show(this,
                    "הנתיב החדש נשמר בקובץ App.config.\n" +
                    "מסד הנתונים הנוכחי יישאר בשימוש עד לסגירה והפעלה מחדש של היישום.",
                    "ניהול מסד נתונים", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        });
    }

    private void TryAction(Action action, [CallerMemberName] string operationName = "")
    {
        try { action(); }
        catch (Exception ex)
        {
            AppLog.Error($"UI.{operationName}", "User operation failed", ex);
            MessageBox.Show(this, ex.Message, "שגיאה", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void InitializeProjectColumnHeaders()
    {
        foreach (var column in ProjectsGrid.Columns)
        {
            var filter = _vm.ProjectColumnFilters.FirstOrDefault(f => f.SortMemberPath == column.SortMemberPath);
            if (filter != null) column.Header = filter;
        }
    }

    private void ProjectFilterHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ProjectColumnFilter filter } button)
        {
            e.Handled = true;
            OpenProjectColumnFilter(button, filter);
        }
    }

    private void OpenAllProjectFilters_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            OpenProjectColumnFilter(button, _vm.ProjectColumnFilters.FirstOrDefault(c => c.IsFiltered)
                ?? _vm.ProjectColumnFilters[0]);
    }

    private void OpenProjectColumnFilter(Button target, ProjectColumnFilter column)
    {
        if (ProjectFilterPopup.IsOpen) ProjectFilterPopup.IsOpen = false;
        ProjectFilterPopup.DataContext = new ProjectColumnFilterEditor(
            _vm.ProjectColumnFilters, column, _vm.GetProjectFilterValues);
        ProjectFilterPopup.PlacementTarget = target;
        ProjectFilterPopup.IsOpen = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (ProjectFilterPopup.IsOpen) ProjectFilterSearchBox.Focus();
        }));
    }

    private ProjectColumnFilterEditor? CurrentProjectFilterEditor =>
        ProjectFilterPopup.DataContext as ProjectColumnFilterEditor;

    private void ProjectFilterPopup_Closed(object sender, EventArgs e)
    {
        ProjectFilterPopup.DataContext = null;
        ProjectFilterPopup.PlacementTarget = null;
    }

    private void ProjectFilterPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CloseProjectColumnFilter();
    }

    private void ProjectFilterSelectAll_Click(object sender, RoutedEventArgs e) =>
        CurrentProjectFilterEditor?.ToggleVisibleSelection();

    private void ApplyProjectFilter_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentProjectFilterEditor is { } editor)
            TryAction(() => _vm.ApplyProjectColumnFilter(editor));
        CloseProjectColumnFilter();
    }

    private void ClearProjectFilter_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentProjectFilterEditor is { } editor)
            TryAction(() => _vm.ClearProjectColumnFilter(editor.SelectedColumn));
        CloseProjectColumnFilter();
    }

    private void CancelProjectFilter_Click(object sender, RoutedEventArgs e) => CloseProjectColumnFilter();

    private void CloseProjectColumnFilter()
    {
        var target = ProjectFilterPopup.PlacementTarget as Button;
        ProjectFilterPopup.IsOpen = false;
        target?.Focus();
    }

    private void ProjectFilterSortAscending_Click(object sender, RoutedEventArgs e) =>
        SortProjectColumn(ListSortDirection.Ascending);

    private void ProjectFilterSortDescending_Click(object sender, RoutedEventArgs e) =>
        SortProjectColumn(ListSortDirection.Descending);

    private void SortProjectColumn(ListSortDirection direction)
    {
        if (CurrentProjectFilterEditor is not { } editor) return;
        var sortPath = editor.SelectedColumn.SortMemberPath;
        TryAction(() =>
        {
            // Both the grid and the compact cards use this same default collection view.
            var view = CollectionViewSource.GetDefaultView(_vm.Projects);
            using (view.DeferRefresh())
            {
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(new SortDescription(sortPath, direction));
            }
            foreach (var column in ProjectsGrid.Columns)
                column.SortDirection = column.SortMemberPath == sortPath ? direction : null;
        });
        CloseProjectColumnFilter();
    }

    private void ProjectCompletion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: ProjectRecord project } checkBox) return;
        var completed = checkBox.IsChecked == true;
        checkBox.IsEnabled = false;
        try
        {
            _repository.SetProjectCompleted(project.Id, completed);
            _vm.Refresh();
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.ProjectCompletion", $"projectId={project.Id}; completed={completed}", ex);
            checkBox.IsChecked = project.IsCompleted;
            MessageBox.Show(this, ex.Message, "שגיאה בשינוי סטטוס פרויקט", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { checkBox.IsEnabled = true; }
        e.Handled = true;
    }

    private void TaskCompletion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TaskRecord task } checkBox) return;
        var completed = checkBox.IsChecked == true;
        checkBox.IsEnabled = false;
        try
        {
            _repository.SetTaskCompleted(task.Id, completed);
            _vm.Refresh();
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.TaskCompletion", $"taskId={task.Id}; completed={completed}", ex);
            checkBox.IsChecked = task.IsCompleted;
            MessageBox.Show(this, ex.Message, "שגיאה בשינוי סטטוס משימה", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { checkBox.IsEnabled = true; }
        e.Handled = true;
    }

    private void ProjectsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            FindParent<System.Windows.Controls.Button>(source) is null &&
            FindParent<System.Windows.Controls.CheckBox>(source) is null &&
            FindParent<System.Windows.Controls.DataGridRow>(source) is { DataContext: ProjectRecord project })
            OpenProjectEditor(project);
    }

    private void TasksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            FindParent<System.Windows.Controls.Button>(source) is null &&
            FindParent<System.Windows.Controls.CheckBox>(source) is null &&
            FindParent<System.Windows.Controls.DataGridRow>(source) is { DataContext: TaskRecord task })
            OpenTaskEditor(task);
    }

    private static T? FindParent<T>(DependencyObject? item) where T : DependencyObject
    {
        while (item != null)
        {
            if (item is T result) return result;
            item = item switch
            {
                System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D =>
                    System.Windows.Media.VisualTreeHelper.GetParent(item),
                FrameworkContentElement content => content.Parent,
                _ => null
            };
        }
        return null;
    }

    private void ChromeMinimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void ChromeMaximizeRestore_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private void ChromeClose_Click(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveLayout();
        QueueChromePaddingUpdate();
    }

    private void QueueChromePaddingUpdate()
    {
        if (ChromeFrame is null || !IsLoaded || _chromePaddingUpdateQueued)
            return;

        _chromePaddingUpdateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _chromePaddingUpdateQueued = false;
            if (IsLoaded)
                UpdateChromePadding();
        }));
    }

    private void UpdateChromePadding()
    {
        // WindowChrome may extend the maximized client rectangle beyond the visible work area.
        // Calculate only the clipped insets on the current monitor, in WPF units.
        // Do not override Windows' native maximize/restore placement.
        if (WindowState == WindowState.Minimized)
            return;

        var padding = WindowState == WindowState.Maximized
            ? GetMaximizedClientInsets()
            : new Thickness(0);

        if (ChromeFrame.Padding != padding)
            ChromeFrame.Padding = padding;
    }

    private Thickness GetMaximizedClientInsets()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var compositionTarget = PresentationSource.FromVisual(this)?.CompositionTarget;
        if (handle == IntPtr.Zero || compositionTarget is null)
            return SystemParameters.WindowResizeBorderThickness;

        const uint MonitorDefaultToNearest = 2;
        var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info) || !GetClientRect(handle, out var client))
            return SystemParameters.WindowResizeBorderThickness;

        var topLeft = new NativePoint { X = client.Left, Y = client.Top };
        var bottomRight = new NativePoint { X = client.Right, Y = client.Bottom };
        if (!ClientToScreen(handle, ref topLeft) || !ClientToScreen(handle, ref bottomRight))
            return SystemParameters.WindowResizeBorderThickness;

        var fromDevice = compositionTarget.TransformFromDevice;
        return new Thickness(
            Math.Max(0, info.Work.Left - topLeft.X) * fromDevice.M11,
            Math.Max(0, info.Work.Top - topLeft.Y) * fromDevice.M22,
            Math.Max(0, bottomRight.X - info.Work.Right) * fromDevice.M11,
            Math.Max(0, bottomRight.Y - info.Work.Bottom) * fromDevice.M22);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);

    private void UpdateResponsiveLayout()
    {
        if (SidebarColumn is null || ProjectsGrid is null || TasksGrid is null) return;
        var compactNav = ActualWidth < 1100;
        SidebarColumn.Width = compactNav ? new GridLength(0) : new GridLength(230);
        Sidebar.Visibility = compactNav ? Visibility.Collapsed : Visibility.Visible;
        MobileNavigationContainer.Visibility = compactNav ? Visibility.Visible : Visibility.Collapsed;
        var stackedHeader = ActualWidth < 720;
        DesktopHeaderButtons.Visibility = stackedHeader ? Visibility.Collapsed : Visibility.Visible;
        MobileHeaderButtons.Visibility = stackedHeader ? Visibility.Visible : Visibility.Collapsed;

        var cardMode = ActualWidth < 800;
        ProjectsGrid.Visibility = cardMode ? Visibility.Collapsed : Visibility.Visible;
        ProjectCards.Visibility = cardMode ? Visibility.Visible : Visibility.Collapsed;
        TasksGrid.Visibility = cardMode ? Visibility.Collapsed : Visibility.Visible;
        TaskCards.Visibility = cardMode ? Visibility.Visible : Visibility.Collapsed;

        // Hide optional desktop columns before moving to cards; the remaining grid can scroll.
        if (ProjectsGrid.Columns.Count > 7)
        {
            ProjectsGrid.Columns[3].Visibility = ActualWidth < 1260 ? Visibility.Collapsed : Visibility.Visible;
            ProjectsGrid.Columns[7].Visibility = ActualWidth < 1260 ? Visibility.Collapsed : Visibility.Visible;
        }
        if (TasksGrid.Columns.Count > 6)
            TasksGrid.Columns[4].Visibility = ActualWidth < 1180 ? Visibility.Collapsed : Visibility.Visible;
    }
}
