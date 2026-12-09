"""Offline hierarchy tests: execute repository SQL against a migrated copy and a fresh database."""
from pathlib import Path
import re
import sqlite3
from lxml import etree

root = Path(__file__).resolve().parents[1]
app = root / 'Suron.ProjectTracker'
repo = (app / 'Data/ProjectRepository.cs').read_text('utf8')
schema = re.search(r'SqlSchema\s*=\s*"""(.*?)""";', repo, re.S).group(1)


def rejected(db, statement, parameters=()):
    try:
        db.execute(statement, parameters)
    except sqlite3.IntegrityError:
        return
    raise AssertionError('Invalid hierarchy accepted: ' + statement)


def exercise(db):
    db.execute('PRAGMA foreign_keys=ON')
    db.executescript(schema)
    db.executescript(schema)  # startup migration must be idempotent
    for i in range(1, 7):
        db.execute('INSERT INTO Projects(Code,Name) VALUES(?,?)', (f'TEST-{i}', f'Project {i}'))
    a, b, c, d, e, f = [r[0] for r in db.execute("SELECT Id FROM Projects WHERE Code LIKE 'TEST-%' ORDER BY Code")]
    # Exercise the real repository statements, including stale selections (zero affected rows).
    mark, unmark = re.search(r'var sql = isMaster \? """(.*?)"""\s*:\s*"""(.*?)""";', repo, re.S).groups()
    assign = re.search(r'public void AssignChildProject.*?ChangeHierarchy\(childProjectId, masterProjectId, """(.*?)"""', repo, re.S).group(1)
    detach = re.search(r'public void DetachChildProject.*?ChangeHierarchy\(childProjectId, masterProjectId, """(.*?)"""', repo, re.S).group(1)
    assert db.execute(mark, {'id': a}).rowcount == 1
    assert db.execute(mark, {'id': d}).rowcount == 1
    assert db.execute(assign, {'id': b, 'master': a}).rowcount == 1
    assert db.execute(assign, {'id': c, 'master': a}).rowcount == 1
    assert db.execute(mark, {'id': b}).rowcount == 0
    assert db.execute(mark, {'id': a}).rowcount == 0
    assert db.execute(mark, {'id': -1}).rowcount == 0
    assert db.execute(assign, {'id': b, 'master': d}).rowcount == 0
    assert db.execute(assign, {'id': a, 'master': a}).rowcount == 0
    assert db.execute(assign, {'id': d, 'master': a}).rowcount == 0
    assert db.execute(assign, {'id': e, 'master': f}).rowcount == 0
    assert db.execute(assign, {'id': -1, 'master': a}).rowcount == 0
    assert db.execute(unmark, {'id': a}).rowcount == 0
    assert db.execute(detach, {'id': b, 'master': d}).rowcount == 0
    rejected(db, 'INSERT INTO ProjectMasters VALUES(?)', (b,))  # child cannot become a master
    rejected(db, 'INSERT INTO ProjectChildren VALUES(?,?)', (d,a))  # master cannot become a child
    rejected(db, 'INSERT INTO ProjectChildren VALUES(?,?)', (e,f))  # parent must be a master
    rejected(db, 'INSERT INTO ProjectChildren VALUES(?,?)', (a,a))  # no self link
    rejected(db, 'INSERT INTO ProjectChildren VALUES(?,?)', (b,d))  # only one master per child
    rejected(db, 'DELETE FROM ProjectMasters WHERE ProjectId=?', (a,))  # must detach first
    rejected(db, 'UPDATE ProjectChildren SET ChildProjectId=? WHERE ChildProjectId=?', (d,b))
    rejected(db, 'UPDATE ProjectMasters SET ProjectId=? WHERE ProjectId=?', (b,d))
    rejected(db, 'DELETE FROM Projects WHERE Id=?', (a,))  # no orphaning children
    # Use the actual GetProjects SELECT to verify mapping; roles must be independent of status.
    query = re.search(r'cmd.CommandText = """\s*(SELECT p.Id,p.Code,p.Name,.*?ORDER BY p.IsActive DESC,p.Code COLLATE NOCASE)\s*""";', repo, re.S).group(1)
    rows = {row[0]: row for row in db.execute(query)}
    assert rows[a][15:17] == (1, None)
    assert rows[b][15:17] == (0, a)
    assert rows[e][15:17] == (0, None)
    assert 'TEST-1' in rows[b][17]
    # Detachment must preserve project and task content; can then reassign.
    db.execute("INSERT INTO Tasks(Code,ProjectId,Title) VALUES('TEST-TASK',?,'keep')", (b,))
    assert db.execute(detach, {'id': b, 'master': a}).rowcount == 1
    assert db.execute('SELECT Name FROM Projects WHERE Id=?', (b,)).fetchone()[0] == 'Project 2'
    assert db.execute('SELECT Title FROM Tasks WHERE ProjectId=?', (b,)).fetchone()[0] == 'keep'
    assert db.execute(assign, {'id': b, 'master': d}).rowcount == 1
    assert db.execute(detach, {'id': c, 'master': a}).rowcount == 1
    assert db.execute(unmark, {'id': a}).rowcount == 1
    assert db.execute('PRAGMA foreign_key_check').fetchall() == []

with sqlite3.connect(':memory:') as db:
    exercise(db)
with sqlite3.connect(':memory:') as db, sqlite3.connect(f"file:{app / 'Assets/starter.db'}?mode=ro", uri=True) as seed:
    seed.backup(db)
    original = db.execute('SELECT * FROM Projects ORDER BY Id').fetchall()
    exercise(db)
    assert db.execute("SELECT * FROM Projects WHERE Code NOT LIKE 'TEST-%' ORDER BY Id").fetchall() == original
    assert db.execute('SELECT COUNT(*) FROM ProjectUpdates').fetchone()[0] == 2

ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
main = etree.parse(str(app / 'Views/MainWindow.xaml'))
assert main.xpath('//w:DataGridTextColumn[@SortMemberPath="ProjectRole"][@HeaderTemplate="{StaticResource ProjectFilterHeader}"] | //w:DataGridTemplateColumn[@SortMemberPath="ProjectRole"][@HeaderTemplate="{StaticResource ProjectFilterHeader}"]', namespaces=ns)
filters = (app / 'ViewModels/ProjectColumnFilter.cs').read_text('utf8')
assert 'nameof(ProjectRecord.ProjectRole)' in filters
editor = etree.parse(str(app / 'Views/ProjectEditorWindow.xaml'))
assert editor.xpath('//w:DataGrid[@*[local-name()="Name"]="ChildProjectsGrid"]', namespaces=ns)
for handler in ('AssignChild_Click', 'DetachChild_Click', 'OpenChild_Click', 'ToggleMaster_Click'):
    assert editor.xpath(f'//w:Button[@Click="{handler}"]', namespaces=ns)
print('Project hierarchy checks passed: fresh schema, migration, role invariants, detach/reassign, task preservation, query mapping and UI wiring.')
