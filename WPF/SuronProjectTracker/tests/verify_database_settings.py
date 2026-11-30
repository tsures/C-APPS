"""Offline wiring and no-create regression checks; run on any platform."""
from pathlib import Path
import re
from lxml import etree

app = Path(__file__).resolve().parents[1] / 'Suron.ProjectTracker'
repo = (app / 'Data/ProjectRepository.cs').read_text('utf8')
init = repo.split('public void Initialize()', 1)[1].split('private SqliteConnection Open()', 1)[0]
assert re.search(r'if\s*\(!File\.Exists\(DatabasePath\)\)\s*(?:\{\s*)?throw\s+new\s+FileNotFoundException', init), 'Missing DB must stop startup, not return normally'
open_code = repo.split('private SqliteConnection Open()', 1)[1].split('private static void Set', 1)[0]
assert 'Mode = SqliteOpenMode.ReadWrite' in open_code, 'Repository must not create a missing database'
settings = (app / 'Infrastructure/DatabaseConfiguration.cs').read_text('utf8')
assert '"App.config"' in settings and '"DatabasePath"' in settings
assert 'OpenMappedExeConfiguration' in settings and 'ConfigurationSaveMode.Modified' in settings
assert 'SqliteOpenMode.ReadOnly' in settings, 'Candidate validation must not create or update a DB'
assert 'File.Exists' in settings and 'ValidateDatabase' in settings
assert 'new DatabaseConfiguration().GetDatabasePath()' in repo
ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
main = etree.parse(str(app / 'Views/MainWindow.xaml'))
assert main.xpath('//w:Button[@Command="{Binding DatabaseSettingsCommand}"]', namespaces=ns), 'Settings action must be available from main window'
vm = (app / 'ViewModels/MainViewModel.cs').read_text('utf8')
view = (app / 'Views/MainWindow.xaml.cs').read_text('utf8')
assert 'DatabaseSettingsRequested?.Invoke()' in vm and 'DatabaseSettingsRequested += OpenDatabaseSettings' in view
assert 'new DatabaseSettingsWindow' in view
editor = etree.parse(str(app / 'Views/DatabaseSettingsWindow.xaml'))
assert editor.xpath('//w:TextBox[contains(@Text,"ConfiguredPath")]', namespaces=ns)
assert editor.xpath('//w:Button[@Command="{Binding SaveCommand}"]', namespaces=ns)
assert editor.xpath('//w:Button[@Command="{Binding BrowseCommand}"]', namespaces=ns)
print('Database settings wiring and no-create source checks OK')
