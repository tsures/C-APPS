"""Offline coverage checks (not a substitute for runtime tests)."""
from pathlib import Path
import re

app = Path(__file__).resolve().parents[1] / 'Suron.ProjectTracker'
logger = app / 'Infrastructure/AppLog.cs'
assert logger.exists(), 'Diagnostic logger missing'
source = logger.read_text('utf8')
for token in ['LocalApplicationData', 'Path.GetTempPath()', 'SessionId', 'DateTimeOffset.UtcNow', 'Environment.UserName', 'Environment.MachineName', 'Environment.CurrentManagedThreadId', 'JsonSerializer.Serialize', 'lock (Gate)', 'exception?.ToString()', 'File.AppendAllText', 'MaxFileBytes', 'RetentionDays']:
    assert token in source, token
startup = (app / 'App.xaml.cs').read_text('utf8')
for token in ['DispatcherUnhandledException +=', 'AppDomain.CurrentDomain.UnhandledException +=', 'TaskScheduler.UnobservedTaskException +=', 'OnExit(', 'AppLog.Warn(', 'AppLog.Error(', 'Shutdown(1)']:
    assert token in startup, token
for file in app.rglob('*.cs'):
    if file == logger: continue
    text = file.read_text('utf8')
    for match in re.finditer(r'catch\s*\([^)]*\b(Exception|ArgumentException|NotSupportedException)\s+\w+\)\s*\{', text):
        after = text[match.end():match.end()+350]
        assert 'AppLog.' in after or '.Fail(' in after, f'Unlogged catch: {file.name}: {match.group()}'
repo = (app / 'Data/ProjectRepository.cs').read_text('utf8')
for operation in ['Initialize', 'Open', 'GetProjects', 'GetTasks', 'GetProjectUpdates', 'GetActivity', 'SaveProject', 'SaveTask', 'DeleteTask', 'Backup', 'ImportExcel']:
    assert f'AppLog.Begin("Repository.{operation}"' in repo, operation
assert 'AppLog.Begin("Configuration.SaveDatabasePath"' in (app / 'Infrastructure/DatabaseConfiguration.cs').read_text('utf8')
vm = (app / 'ViewModels/MainViewModel.cs').read_text('utf8')
for token in ['UI.Navigate', 'UI.Refresh', 'UI.FilterProjects', 'UI.FilterTasks', 'UI.SelectProject', 'UI.SelectTask']:
    assert token in vm, token
for file, tokens in {'MainWindow': ['UI.ProjectEditor', 'UI.TaskEditor', 'UI.DeleteTask', 'UI.ImportExcel', 'UI.Backup', 'UI.DatabaseSettings'], 'ProjectEditorWindow': ['UI.Project.Save','UI.Project.AddTask','UI.Project.OpenLink','UI.Project.Cancel'], 'TaskEditorWindow': ['UI.Task.Save','UI.Task.Cancel'], 'DatabaseSettingsWindow': ['UI.DatabaseSettings.Browse']}.items():
    text = (app / 'Views' / (file + '.xaml.cs')).read_text('utf8')
    for token in tokens: assert token in text, token
print('Logging source coverage checks OK (not runtime validation)')
