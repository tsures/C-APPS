"""Offline checks for database-manager wiring and SQLite schema/snapshot semantics.
Does not execute the C# code or WPF runtime; use DatabaseManagement.Tests for that.
"""
from pathlib import Path
from tempfile import TemporaryDirectory
import sqlite3
import re
from lxml import etree

root = Path(__file__).resolve().parents[1]
app = root / 'Suron.ProjectTracker'
ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
main = etree.parse(str(app / 'Views/MainWindow.xaml'))
assert main.xpath('//w:Border[@*[local-name()="Name"]="Sidebar"]//w:Button[@Command="{Binding DatabaseSettingsCommand}"]', namespaces=ns), 'Missing database management button in sidebar'
assert main.xpath('//w:Grid[@*[local-name()="Name"]="MobileNavigationContainer"]//w:Button[@Command="{Binding DatabaseSettingsCommand}"]', namespaces=ns), 'Missing compact database management button'
editor = etree.parse(str(app / 'Views/DatabaseSettingsWindow.xaml'))
for command in ('CreateCommand', 'BackupCommand', 'RestoreCommand', 'CheckCommand', 'SaveCommand', 'BrowseCommand'):
    assert editor.xpath(f'//w:Button[@Command="{{Binding {command}}}"]', namespaces=ns), command
service = (app / 'Data/DatabaseManagementService.cs').read_text('utf8')
for token in ('ProjectRepository.SqlSchema', 'SqliteOpenMode.ReadOnly', 'source.BackupDatabase(backup)', 'PRAGMA integrity_check', 'PRAGMA journal_mode=DELETE', 'File.Move(', 'EnsureNewDestination(', 'Pooling = false'):
    assert token in service, token
assert 'File.Copy(' not in service, 'SQLite live database must not be copied as a file'
vm = (app / 'ViewModels/DatabaseSettingsViewModel.cs').read_text('utf8')
assert 'Task.Run(' in vm and 'IsBusy' in vm and 'ConfiguredPath = path' in vm
view = (app / 'Views/DatabaseSettingsWindow.xaml.cs').read_text('utf8')
for token in ('CreateRequested +=', 'BackupRequested +=', 'RestoreRequested +=', 'OnClosing', 'e.Cancel = true'):
    assert token in view, token
repository = (app / 'Data/ProjectRepository.cs').read_text('utf8')
assert 'DatabaseManagementService.CopyDatabase(DatabasePath, destination)' in repository
schema = re.search(r'SqlSchema\s*=\s*"""(.*?)""";', repository, re.S).group(1)
tables = ['Customers', 'Projects', 'Tasks', 'ProjectUpdates', 'TaskUpdates', 'ActivityLog']
with TemporaryDirectory() as directory:
    base = Path(directory)
    with sqlite3.connect(base / 'empty.db') as db:
        db.executescript(schema)
        for table in tables:
            assert db.execute(f'SELECT COUNT(*) FROM {table}').fetchone()[0] == 0
        assert db.execute('PRAGMA integrity_check').fetchone()[0] == 'ok'
        assert db.execute('PRAGMA foreign_key_check').fetchall() == []
        db.execute('PRAGMA journal_mode=WAL')
        db.execute('PRAGMA wal_autocheckpoint=0')
        db.execute("INSERT INTO Projects(Code,Name) VALUES ('W-001','Snapshot')")
        db.commit()
        with sqlite3.connect(base / 'backup.db') as backup:
            db.backup(backup)
            assert backup.execute('SELECT Name FROM Projects').fetchone()[0] == 'Snapshot'
            assert backup.execute('PRAGMA integrity_check').fetchone()[0] == 'ok'
            assert backup.execute('PRAGMA journal_mode=DELETE').fetchone()[0] == 'delete'
        db.execute("UPDATE Projects SET Name='Changed after backup'")
        db.commit()
        with sqlite3.connect(base / 'backup.db') as backup, sqlite3.connect(base / 'restored.db') as restored:
            backup.backup(restored)
            assert restored.execute('SELECT Name FROM Projects').fetchone()[0] == 'Snapshot'
            assert db.execute('SELECT Name FROM Projects').fetchone()[0] == 'Changed after backup'
print('Database management offline checks passed: sidebar/compact wiring, safe-copy code, empty schema and WAL snapshot semantics.')
