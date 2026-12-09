"""Offline SQLite and XAML checks; does not execute the WPF runtime."""
from pathlib import Path
import re
import sqlite3
from lxml import etree

root = Path(__file__).resolve().parents[1]
app = root / 'Suron.ProjectTracker'
repo = (app / 'Data/ProjectRepository.cs').read_text('utf8')
schema = re.search(r'SqlSchema\s*=\s*"""(.*?)""";', repo, re.S).group(1)


def sql(prefix):
    return re.search(r'"""\s*(' + re.escape(prefix) + r'.*?)\s*"""', repo, re.S).group(1)


def exercise(db):
    db.execute('PRAGMA foreign_keys=ON')
    db.executescript(schema)
    db.executescript(schema)
    assert db.execute('SELECT COUNT(*) FROM ProjectFileLinks').fetchone()[0] == 0
    a = db.execute("INSERT INTO Projects(Code,Name) VALUES('FILE-TEST-A','First')").lastrowid
    b = db.execute("INSERT INTO Projects(Code,Name) VALUES('FILE-TEST-B','Second')").lastrowid
    insert = sql('INSERT INTO ProjectFileLinks(')
    update = sql('UPDATE ProjectFileLinks SET')
    delete = sql('DELETE FROM ProjectFileLinks WHERE')
    select = sql('SELECT Id,ProjectId,Target,Description FROM ProjectFileLinks')
    first = {'project': a, 'target': r'\\server\share\Drawing #1.pdf', 'description': ''}
    second = {'project': b, 'target': 'https://example.com/document?x=1&y=2', 'description': 'מסמך'}
    fid = db.execute(insert, first).lastrowid
    sid = db.execute(insert, second).lastrowid
    assert db.execute(select, {'project': a}).fetchall() == [(fid, a, first['target'], '')]
    assert db.execute(select, {'project': b}).fetchall() == [(sid, b, second['target'], 'מסמך')]
    assert db.execute(update, dict(first, id=fid, project=b)).rowcount == 0
    assert db.execute(delete, {'id': fid, 'project': b}).rowcount == 0
    assert db.execute(update, dict(first, id=fid, target=r'C:\Docs\new.pdf', description='עדכון')).rowcount == 1
    assert db.execute(select, {'project': a}).fetchall() == [(fid, a, r'C:\Docs\new.pdf', 'עדכון')]
    assert db.execute(delete, {'id': fid, 'project': a}).rowcount == 1
    assert db.execute(delete, {'id': fid, 'project': a}).rowcount == 0
    assert db.execute('SELECT Name FROM Projects WHERE Id=?', (a,)).fetchone() == ('First',)
    try:
        db.execute(insert, dict(first, project=-1))
    except sqlite3.IntegrityError:
        pass
    else:
        raise AssertionError('Orphan link accepted')
    try:
        db.execute(insert, dict(first, target='   '))
    except sqlite3.IntegrityError:
        pass
    else:
        raise AssertionError('Blank target accepted')
    db.execute('DELETE FROM Projects WHERE Id=?', (b,))
    assert not db.execute(select, {'project': b}).fetchall()
    assert db.execute('PRAGMA foreign_key_check').fetchall() == []


with sqlite3.connect(':memory:') as db:
    exercise(db)
with sqlite3.connect(':memory:') as db, sqlite3.connect(f"file:{app / 'Assets/starter.db'}?mode=ro", uri=True) as seed:
    seed.backup(db)
    before = {t: db.execute(f'SELECT * FROM {t} ORDER BY Id').fetchall() for t in ('Projects', 'Tasks', 'ProjectUpdates')}
    exercise(db)
    db.execute("DELETE FROM Projects WHERE Code='FILE-TEST-A'")
    for table, rows in before.items():
        assert db.execute(f'SELECT * FROM {table} ORDER BY Id').fetchall() == rows

ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
view = etree.parse(str(app / 'Views/ProjectEditorWindow.xaml'))
assert view.xpath('//w:DataGrid[@*[local-name()="Name"]="ProjectFileLinksGrid"]', namespaces=ns)
for handler in ('AddFileLink_Click', 'OpenFileLink_Click', 'EditFileLink_Click', 'DeleteFileLink_Click'):
    assert view.xpath(f'//w:Button[@Click="{handler}"]', namespaces=ns)
assert (app / 'Views/ProjectFileLinkEditorWindow.xaml').exists()
assert 'File.Delete(' not in (app / 'Views/ProjectEditorWindow.xaml.cs').read_text('utf8')
print('Project file links checks passed: idempotent migration, scoped CRUD, foreign keys, optional descriptions, existing data preservation and UI wiring.')
