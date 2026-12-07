using System;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.ViewModels;

namespace Suron.ProjectTracker.Views;

public partial class DatabaseSettingsWindow : Window
{
    private const string DatabaseFilter = "SQLite database (*.db;*.sqlite;*.sqlite3)|*.db;*.sqlite;*.sqlite3";
    private readonly DatabaseSettingsViewModel _vm;

    public DatabaseSettingsWindow(string currentDatabasePath)
    {
        InitializeComponent();
        _vm = new DatabaseSettingsViewModel(new DatabaseConfiguration(), currentDatabasePath);
        DataContext = _vm;
        _vm.BrowseRequested += Browse;
        _vm.CreateRequested += Create;
        _vm.BackupRequested += Backup;
        _vm.RestoreRequested += Restore;
        _vm.Saved += () => DialogResult = true;
    }

    private void Browse()
    {
        AppLog.Info("UI.DatabaseSettings.Browse", "File selection requested");
        try
        {
            var picker = CreateOpenPicker("בחר מסד נתונים קיים");
            try
            {
                var resolved = _vm.ResolvePathForBrowse();
                SetInitialDirectory(picker, resolved);
                picker.FileName = Path.GetFileName(resolved);
            }
            catch (Exception ex)
            {
                AppLog.Warn("UI.DatabaseSettings.Browse", "Invalid initial path; using default directory", ex);
            }
            if (picker.ShowDialog(this) == true)
            {
                _vm.ConfiguredPath = picker.FileName;
                AppLog.Info("UI.DatabaseSettings.Browse", $"Path selected; path={picker.FileName}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.DatabaseSettings.Browse", "File dialog operation failed", ex);
            ShowDialogError(ex);
        }
    }

    private async void Create() => await WithNewFileAsync("Create", "צור מסד נתונים ריק בקובץ חדש",
        $"projects_{DateTime.Now:yyyyMMdd_HHmmss}.db", _vm.CreateAsync);

    private async void Backup() => await WithNewFileAsync("Backup", "שמור גיבוי בקובץ חדש",
        $"projects_backup_{DateTime.Now:yyyyMMdd_HHmmss}.db", _vm.BackupAsync);

    private async void Restore()
    {
        if (!_vm.CanEdit) return;
        try
        {
            var source = CreateOpenPicker("בחר קובץ גיבוי לשחזור");
            if (source.ShowDialog(this) != true) return;
            await WithNewFileAsync("Restore", "בחר קובץ חדש לשחזור הגיבוי",
                $"projects_restored_{DateTime.Now:yyyyMMdd_HHmmss}.db",
                destination => _vm.RestoreAsync(source.FileName, destination));
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.DatabaseSettings.Restore", "File dialog operation failed", ex);
            ShowDialogError(ex);
        }
    }

    private OpenFileDialog CreateOpenPicker(string title)
    {
        var picker = new OpenFileDialog
        {
            Title = title,
            Filter = DatabaseFilter + "|All files (*.*)|*.*",
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false
        };
        SetInitialDirectory(picker, _vm.CurrentDatabasePath);
        return picker;
    }

    private async Task WithNewFileAsync(string operation, string title, string fileName, Func<string, Task> execute)
    {
        if (!_vm.CanEdit) return;
        try
        {
            var picker = new SaveFileDialog
            {
                Title = title,
                Filter = DatabaseFilter,
                DefaultExt = ".db",
                AddExtension = true,
                CheckPathExists = true,
                OverwritePrompt = false,
                FileName = fileName
            };
            SetInitialDirectory(picker, _vm.CurrentDatabasePath);
            if (picker.ShowDialog(this) == true)
                await execute(picker.FileName);
            else
                AppLog.Info($"UI.DatabaseSettings.{operation}", "File selection cancelled");
        }
        catch (Exception ex)
        {
            AppLog.Error($"UI.DatabaseSettings.{operation}", "File dialog operation failed", ex);
            ShowDialogError(ex);
        }
    }

    private static void SetInitialDirectory(FileDialog picker, string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
            picker.InitialDirectory = directory;
    }

    private void ShowDialogError(Exception exception) =>
        MessageBox.Show(this, exception.Message, "שגיאה", MessageBoxButton.OK, MessageBoxImage.Error);

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_vm is not null && _vm.IsBusy)
        {
            e.Cancel = true;
            AppLog.Warn("UI.DatabaseSettings", "Close blocked: database operation in progress");
        }
    }
}
