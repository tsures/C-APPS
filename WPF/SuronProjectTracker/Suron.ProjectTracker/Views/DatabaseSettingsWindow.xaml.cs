using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.ViewModels;

namespace Suron.ProjectTracker.Views;

public partial class DatabaseSettingsWindow : Window
{
    private readonly DatabaseSettingsViewModel _vm;

    public DatabaseSettingsWindow(string currentDatabasePath)
    {
        InitializeComponent();
        _vm = new DatabaseSettingsViewModel(new DatabaseConfiguration(), currentDatabasePath);
        DataContext = _vm;
        _vm.BrowseRequested += Browse;
        _vm.Saved += () => DialogResult = true;
        Loaded += (_, _) => DatabasePathBox.Focus();
    }

    private void Browse()
    {
        AppLog.Info("UI.DatabaseSettings.Browse", "File selection requested");
        var picker = new OpenFileDialog
        {
            Title = "בחר מסד נתונים קיים",
            Filter = "SQLite database (*.db;*.sqlite;*.sqlite3)|*.db;*.sqlite;*.sqlite3|All files (*.*)|*.*",
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false
        };
        try
        {
            var resolvedPath = _vm.ResolvePathForBrowse();
            picker.InitialDirectory = Path.GetDirectoryName(resolvedPath) ?? string.Empty;
            picker.FileName = Path.GetFileName(resolvedPath) ?? string.Empty;
        }
        catch (ArgumentException ex)
        {
            AppLog.Warn("UI.DatabaseSettings.Browse", "Invalid initial path; using default dialog directory", ex);
            // The user can use Browse to correct an empty or malformed path.
        }
        catch (NotSupportedException ex)
        {
            AppLog.Warn("UI.DatabaseSettings.Browse", "Unsupported initial path; using default dialog directory", ex);
            // Leave the dialog at its default starting directory.
        }

        try
        {
            if (picker.ShowDialog(this) == true)
            {
                _vm.ConfiguredPath = picker.FileName;
                AppLog.Info("UI.DatabaseSettings.Browse", $"Path selected; path={picker.FileName}");
            }
            else AppLog.Info("UI.DatabaseSettings.Browse", "File selection cancelled");
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.DatabaseSettings.Browse", "File selection failed", ex);
            MessageBox.Show(this, ex.Message, "שגיאה בבחירת קובץ", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_vm is not null && _vm.IsBusy)
        {
            e.Cancel = true;
            AppLog.Warn("UI.DatabaseSettings", "Close blocked: save in progress");
        }
    }
}
