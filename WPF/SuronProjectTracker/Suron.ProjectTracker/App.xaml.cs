using System;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;
using Suron.ProjectTracker.Views;

namespace Suron.ProjectTracker;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
            AppLog.Fatal("Application.DispatcherUnhandledException", $"handled={args.Handled}", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
                AppLog.Fatal("Application.UnhandledException", $"isTerminating={args.IsTerminating}", exception);
            else
                AppLog.Warn("Application.UnhandledException", $"Non-Exception failure; isTerminating={args.IsTerminating}");
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
            AppLog.Error("Application.UnobservedTaskException", "Unobserved background task exception", args.Exception);
        AppLog.Info("Application.Startup", $"version={typeof(App).Assembly.GetName().Version}; runtime={Environment.Version}; os={Environment.OSVersion}");
        var originalShutdownMode = ShutdownMode;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        base.OnStartup(e);

        try
        {
            ProjectRepository repository;

            var attempt = 0;
            while (true)
            {
                AppLog.Info("Application.Startup", $"Database initialization attempt={++attempt}");
                try
                {
                    repository = await Task.Run(() =>
                    {
                        var candidate = new ProjectRepository();
                        candidate.Initialize();
                        return candidate;
                    });
                    AppLog.Info("Application.Startup", $"Database ready; path={repository.DatabasePath}");
                    break;
                }
                catch (Exception ex)
                {
                    AppLog.Error("Application.Startup", $"Database initialization failed; attempt={attempt}", ex);
                    if (!await OpenDatabaseSettings(ex))
                    {
                        AppLog.Warn("Application.Startup", "Database selection cancelled; shutting down");
                        Shutdown(1);
                        return;
                    }
                }
            }

            AppLog.Info("Application.Startup", "Creating MainWindow");
            var window = new MainWindow(repository);
            MainWindow = window;
            window.Show();
            ShutdownMode = originalShutdownMode;
            AppLog.Info("Application.Startup", "MainWindow shown; startup completed");
        }
        catch (Exception ex)
        {
            AppLog.Fatal("Application.Startup", "Startup failed; shutting down", ex);
            MessageBox.Show(
                $"לא ניתן להפעיל את מנהל הפרויקטים:\n{ex.Message}",
                "Suron Project Tracker",
                MessageBoxButton.OK,
                MessageBoxImage.Error);

            Shutdown(1);
        }
    }

    private async Task<bool> OpenDatabaseSettings(Exception startupError)
    {
        var configuration = new DatabaseConfiguration();
        var errorMessage = startupError.Message;

        while (true)
        {
            var result = MessageBox.Show(
                $"לא ניתן לפתוח את מסד הנתונים:\n{errorMessage}\n\n" +
                "לחץ על אישור לבחירת קובץ מסד נתונים קיים, או על ביטול לסגירת היישום.",
                "הגדרות מסד נתונים",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Error,
                MessageBoxResult.OK);

            if (result != MessageBoxResult.OK)
            {
                AppLog.Info("Application.DatabaseRecovery", "User declined database recovery");
                return false;
            }
            AppLog.Info("Application.DatabaseRecovery", "User requested database selection");

            var picker = new OpenFileDialog
            {
                Title = "בחר קובץ מסד נתונים קיים",
                Filter = "SQLite database (*.db;*.sqlite;*.sqlite3)|*.db;*.sqlite;*.sqlite3|All files (*.*)|*.*",
                CheckFileExists = true,
                CheckPathExists = true,
                Multiselect = false
            };

            if (picker.ShowDialog() != true)
            {
                AppLog.Info("Application.DatabaseRecovery", "File picker cancelled");
                return false;
            }

            var selectedPath = picker.FileName;
            AppLog.Info("Application.DatabaseRecovery", $"Selected path={selectedPath}");

            try
            {
                await Task.Run(() => configuration.SaveDatabasePath(selectedPath));
                AppLog.Info("Application.DatabaseRecovery", "Configuration saved; retrying startup");
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("Application.DatabaseRecovery", $"Unable to save selected path={selectedPath}", ex);
                errorMessage = $"לא ניתן לשמור את נתיב מסד הנתונים:\n{ex.Message}";
            }
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        AppLog.Info("Application.Exit", $"exitCode={e.ApplicationExitCode}");
        base.OnExit(e);
    }
}
