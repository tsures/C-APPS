using System;
using System.Threading.Tasks;
using System.Windows.Input;
using Suron.ProjectTracker.Infrastructure;

namespace Suron.ProjectTracker.ViewModels;

public sealed class DatabaseSettingsViewModel : ObservableObject
{
    private readonly DatabaseConfiguration _configuration;
    private readonly RelayCommand _saveCommand;
    private readonly RelayCommand _browseCommand;
    private string _configuredPath;
    private string _errorMessage = string.Empty;
    private bool _isBusy;

    public DatabaseSettingsViewModel(DatabaseConfiguration configuration, string currentDatabasePath)
    {
        _configuration = configuration;
        CurrentDatabasePath = currentDatabasePath;
        _configuredPath = configuration.ReadConfiguredPath();
        _saveCommand = new RelayCommand(async _ => await SaveAsync(), _ => CanEdit && !string.IsNullOrWhiteSpace(ConfiguredPath));
        _browseCommand = new RelayCommand(_ => BrowseRequested?.Invoke(), _ => CanEdit);
    }

    public event Action? BrowseRequested;
    public event Action? Saved;
    public string CurrentDatabasePath { get; }
    public ICommand SaveCommand => _saveCommand;
    public ICommand BrowseCommand => _browseCommand;

    public string ConfiguredPath
    {
        get => _configuredPath;
        set
        {
            if (!SetProperty(ref _configuredPath, value)) return;
            ErrorMessage = string.Empty;
            _saveCommand.Refresh();
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            Raise(nameof(CanEdit));
            _saveCommand.Refresh();
            _browseCommand.Refresh();
        }
    }

    public bool CanEdit => !IsBusy;

    public string ResolvePathForBrowse() => _configuration.ResolvePath(ConfiguredPath);

    private async Task SaveAsync()
    {
        if (!_saveCommand.CanExecute(null))
        {
            AppLog.Warn("UI.DatabaseSettings.Save", "Save ignored: empty path or operation in progress");
            return;
        }
        AppLog.Info("UI.DatabaseSettings.Save", "Save requested");
        var path = ConfiguredPath;
        ErrorMessage = string.Empty;
        IsBusy = true;
        try
        {
            await Task.Run(() => _configuration.SaveDatabasePath(path));
        }
        catch (Exception ex)
        {
            AppLog.Error("UI.DatabaseSettings.Save", "Configuration save failed", ex);
            ErrorMessage = $"לא ניתן לשמור את הנתיב.\n{ex.Message}";
            return;
        }
        finally
        {
            IsBusy = false;
        }
        AppLog.Info("UI.DatabaseSettings.Save", "Configuration saved; new path pending restart");
        Saved?.Invoke();
    }
}
