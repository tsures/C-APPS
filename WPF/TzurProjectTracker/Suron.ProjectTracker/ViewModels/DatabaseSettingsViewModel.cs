using System;
using System.Threading.Tasks;
using System.Windows.Input;
using Suron.ProjectTracker.Data;
using Suron.ProjectTracker.Infrastructure;

namespace Suron.ProjectTracker.ViewModels;

public sealed class DatabaseSettingsViewModel : ObservableObject
{
    private readonly DatabaseConfiguration _configuration;
    private readonly RelayCommand _saveCommand;
    private readonly RelayCommand[] _commands;
    private string _configuredPath;
    private string _errorMessage = string.Empty;
    private string _statusMessage = string.Empty;
    private bool _isBusy;

    public DatabaseSettingsViewModel(DatabaseConfiguration configuration, string currentDatabasePath)
    {
        _configuration = configuration;
        CurrentDatabasePath = currentDatabasePath;
        _configuredPath = configuration.ReadConfiguredPath();
        _saveCommand = new RelayCommand(async _ => await SaveAsync(), _ => CanEdit && !string.IsNullOrWhiteSpace(ConfiguredPath));
        var browse = new RelayCommand(_ => BrowseRequested?.Invoke(), _ => CanEdit);
        var create = new RelayCommand(_ => CreateRequested?.Invoke(), _ => CanEdit);
        var backup = new RelayCommand(_ => BackupRequested?.Invoke(), _ => CanEdit);
        var restore = new RelayCommand(_ => RestoreRequested?.Invoke(), _ => CanEdit);
        var check = new RelayCommand(async _ => await CheckAsync(), _ => CanEdit);
        var current = new RelayCommand(_ => ConfiguredPath = CurrentDatabasePath, _ => CanEdit);
        _commands = [_saveCommand, browse, create, backup, restore, check, current];
        BrowseCommand = browse;
        CreateCommand = create;
        BackupCommand = backup;
        RestoreCommand = restore;
        CheckCommand = check;
        UseCurrentCommand = current;
    }

    public event Action? BrowseRequested;
    public event Action? CreateRequested;
    public event Action? BackupRequested;
    public event Action? RestoreRequested;
    public event Action? Saved;

    public string CurrentDatabasePath { get; }
    public ICommand SaveCommand => _saveCommand;
    public ICommand BrowseCommand { get; }
    public ICommand CreateCommand { get; }
    public ICommand BackupCommand { get; }
    public ICommand RestoreCommand { get; }
    public ICommand CheckCommand { get; }
    public ICommand UseCurrentCommand { get; }

    public string ConfiguredPath
    {
        get => _configuredPath;
        set
        {
            if (!SetProperty(ref _configuredPath, value)) return;
            ErrorMessage = string.Empty;
            StatusMessage = string.Empty;
            _saveCommand.Refresh();
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            Raise(nameof(CanEdit));
            foreach (var command in _commands) command.Refresh();
        }
    }

    public bool CanEdit => !IsBusy;

    public string ResolvePathForBrowse() => _configuration.ResolvePath(ConfiguredPath);

    public Task CreateAsync(string path) => RunAsync(
        "Create", "יוצר מסד נתונים חדש ובודק את תקינותו...",
        () =>
        {
            DatabaseManagementService.CreateEmptyDatabase(path);
            return "מסד הנתונים הריק נוצר בהצלחה. לשימוש בו, שמור את הנתיב והפעל את היישום מחדש.";
        },
        () => ConfiguredPath = path);

    public Task BackupAsync(string path) => RunAsync(
        "Backup", "מגבה את מסד הנתונים הפעיל ובודק את קובץ הגיבוי...",
        () =>
        {
            DatabaseManagementService.CopyDatabase(CurrentDatabasePath, path);
            return $"הגיבוי נוצר בהצלחה:\n{path}";
        });

    public Task RestoreAsync(string sourcePath, string path) => RunAsync(
        "Restore", "משחזר את הגיבוי לקובץ חדש ובודק את תקינותו...",
        () =>
        {
            DatabaseManagementService.CopyDatabase(sourcePath, path);
            return "עותק השחזור נוצר בהצלחה. לשימוש בו, שמור את הנתיב והפעל את היישום מחדש.";
        },
        () => ConfiguredPath = path);

    private Task CheckAsync() => RunAsync(
        "Check", "בודק את תקינות מסד הנתונים הפעיל...",
        () =>
        {
            var info = DatabaseManagementService.CheckDatabase(CurrentDatabasePath);
            var result = $"בדיקת SQLite הסתיימה בהצלחה.\nפרויקטים: {info.Projects:N0} | משימות: {info.Tasks:N0} | לקוחות: {info.Customers:N0}\n" +
                         $"גודל קובץ מסד הנתונים: {info.FileBytes / 1024d:N1} KB (ללא קובצי עזר).";
            return info.ForeignKeyViolations == 0
                ? result + "\nלא נמצאו בעיות בקשרים בין הטבלאות."
                : result + $"\nאזהרה: נמצאו {info.ForeignKeyViolations:N0} הפרות של קשרים בין הטבלאות.";
        });

    private async Task SaveAsync()
    {
        if (!_saveCommand.CanExecute(null)) return;
        var path = ConfiguredPath;
        var saved = await RunAsync("Save", "בודק את מסד הנתונים ושומר את הנתיב...", () =>
        {
            var resolved = _configuration.ResolvePath(path);
            DatabaseManagementService.CheckDatabase(resolved);
            _configuration.SaveDatabasePath(path);
            return "הנתיב נשמר. השינוי ייכנס לתוקף בהפעלה הבאה.";
        });
        if (saved) Saved?.Invoke();
    }

    private async Task<bool> RunAsync(string name, string busyMessage, Func<string> work, Action? onSuccess = null)
    {
        if (IsBusy) return false;
        var operation = $"UI.DatabaseSettings.{name}";
        ErrorMessage = string.Empty;
        StatusMessage = busyMessage;
        IsBusy = true;
        AppLog.Info(operation, "Operation requested");
        try
        {
            var message = await Task.Run(work);
            onSuccess?.Invoke();
            StatusMessage = message;
            AppLog.Info(operation, "Operation completed");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error(operation, "Database management operation failed", ex);
            StatusMessage = string.Empty;
            ErrorMessage = $"הפעולה נכשלה.\n{ex.Message}";
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
