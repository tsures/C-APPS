"""Execute the actual SQLite schema and repository SQL; check WPF wiring offline."""
from pathlib import Path
import re
import sqlite3
from tempfile import TemporaryDirectory
from lxml import etree

root = Path(__file__).resolve().parents[1]
app = root / 'Suron.ProjectTracker'
repository = (app / 'Data/ProjectRepository.cs').read_text('utf8')
contacts = (app / 'Data/ProjectRepository.Contacts.cs').read_text('utf8')
schema = re.search(r'SqlSchema\s*=\s*"""(.*?)""";', repository, re.S).group(1)

def sql(prefix):
    return re.search(r'"""\s*(' + re.escape(prefix) + r'.*?)\s*"""', contacts, re.S).group(1)

insert = sql('INSERT INTO Contacts(')
update = sql('UPDATE Contacts SET FullName=')
toggle = sql('UPDATE Contacts SET Active=')
assign = sql('INSERT INTO ProjectContacts(')
remove = sql('DELETE FROM ProjectContacts WHERE')
query = sql('SELECT c.Id,c.FullName,')

def reject(db, statement, args=()):
    try:
        db.execute(statement, args)
    except sqlite3.IntegrityError:
        return
    raise AssertionError(f'Unexpected successful operation: {statement}')


def exercise(db):
    db.execute('PRAGMA foreign_keys=ON')
    db.executescript(schema)
    db.executescript(schema)  # additive and idempotent
    before = {t: db.execute(f'SELECT * FROM {t} ORDER BY Id').fetchall()
              for t in ('Projects', 'Tasks', 'ProjectUpdates', 'Customers', 'ActivityLog')}
    a = db.execute("INSERT INTO Projects(Code,Name) VALUES('CONTACT-TEST-A','First')").lastrowid
    b = db.execute("INSERT INTO Projects(Code,Name) VALUES('CONTACT-TEST-B','Second')").lastrowid
    fields = dict(name='איש קשר', email='person@example.com', phone1='050-1234567', phone2='+972-2-1234567', business='חברה')
    cid = db.execute(insert, fields).lastrowid
    independent = db.execute(insert, dict(fields, name='Independent', email='', phone1='', phone2='', business='')).lastrowid
    assert db.execute(query, {'project': a}).fetchall() == []
    assert any(row[0] == independent and row[7] is None for row in db.execute(query, {'project': None}))
    assert db.execute(assign, dict(project=a, contact=cid)).rowcount == 1
    assert db.execute(assign, dict(project=b, contact=cid)).rowcount == 1
    assert db.execute(assign, dict(project=a, contact=cid)).rowcount == 0
    reject(db, 'INSERT INTO ProjectContacts VALUES(?,?)', (a,cid))
    reject(db, 'INSERT INTO ProjectContacts VALUES(?,?)', (-1,cid))
    reject(db, 'INSERT INTO ProjectContacts VALUES(?,?)', (a,-1))
    rows = db.execute(query, {'project': a}).fetchall()
    assert {row[7] for row in rows} == {a,b}, 'Scoped read must preserve all assignments'
    assert db.execute(update, dict(fields,id=cid,name='Updated',email='new@example.com')).rowcount == 1
    for project in (a,b):
        assert all(row[1:3] == ('Updated','new@example.com') for row in db.execute(query, {'project': project}))
    assert db.execute(toggle, dict(id=cid,active=0)).rowcount == 0
    reject(db, 'UPDATE Contacts SET Active=0 WHERE Id=?', (cid,))
    reject(db, 'DELETE FROM Contacts WHERE Id=?', (cid,))
    reject(db, 'INSERT OR REPLACE INTO Contacts(Id,FullName,Active) VALUES(?,?,0)', (cid,'Replace'))
    reject(db, 'UPDATE ProjectContacts SET ContactId=? WHERE ProjectId=? AND ContactId=?', (independent,a,cid))
    assert db.execute(remove, dict(project=a,contact=cid)).rowcount == 1
    assert db.execute(toggle, dict(id=cid,active=0)).rowcount == 0
    assert db.execute(remove, dict(project=b,contact=cid)).rowcount == 1
    assert db.execute(toggle, dict(id=cid,active=0)).rowcount == 1
    assert db.execute(assign, dict(project=a,contact=cid)).rowcount == 0
    reject(db, 'INSERT INTO ProjectContacts VALUES(?,?)', (a,cid))
    reject(db, 'DELETE FROM Contacts WHERE Id=?', (cid,))
    assert db.execute('SELECT Active FROM Contacts WHERE Id=?', (cid,)).fetchone() == (0,)
    assert db.execute(toggle, dict(id=cid,active=1)).rowcount == 1
    assert db.execute(assign, dict(project=a,contact=cid)).rowcount == 1
    assert db.execute('SELECT COUNT(*) FROM Contacts WHERE Id=?', (cid,)).fetchone() == (1,)
    reject(db, 'INSERT INTO Contacts(FullName,Active) VALUES(?,?)', ('   ',1))
    reject(db, 'INSERT INTO Contacts(FullName,Active) VALUES(?,?)', ('Invalid status',2))
    # A create+assign failure rolls back the entire unit of work.
    db.execute('SAVEPOINT create_and_assign')
    invalid = db.execute(insert, dict(fields,name='Rollback')).lastrowid
    assert db.execute(assign, dict(project=-1,contact=invalid)).rowcount == 0
    db.execute('ROLLBACK TO create_and_assign')
    db.execute('RELEASE create_and_assign')
    assert db.execute('SELECT COUNT(*) FROM Contacts WHERE FullName=?', ('Rollback',)).fetchone() == (0,)
    # Deleting a project (if done by another supported database operation) removes only its link.
    db.execute('DELETE FROM Projects WHERE Id=?', (a,))
    assert db.execute('SELECT COUNT(*) FROM ProjectContacts WHERE ProjectId=?', (a,)).fetchone() == (0,)
    assert db.execute('SELECT COUNT(*) FROM Contacts WHERE Id=?', (cid,)).fetchone() == (1,)
    db.execute('DELETE FROM Projects WHERE Id=?', (b,))
    assert db.execute('PRAGMA foreign_key_check').fetchall() == []
    assert db.execute('PRAGMA integrity_check').fetchone() == ('ok',)
    for table, rows in before.items():
        assert db.execute(f'SELECT * FROM {table} ORDER BY Id').fetchall() == rows, table
    db.commit()
    with sqlite3.connect(':memory:') as backup:
        db.backup(backup)
        assert backup.execute(query, {'project': None}).fetchall() == db.execute(query, {'project': None}).fetchall()

with sqlite3.connect(':memory:') as db:
    exercise(db)
with sqlite3.connect(':memory:') as db, sqlite3.connect(f"file:{app / 'Assets/starter.db'}?mode=ro", uri=True) as seed:
    seed.backup(db)
    exercise(db)

# Independent connections: both orderings of an assignment/deactivation attempt are safe.
with TemporaryDirectory() as tmp:
    path = Path(tmp) / 'concurrent.db'
    with sqlite3.connect(path) as db:
        db.executescript(schema)
        db.execute('PRAGMA foreign_keys=ON')
        pid = db.execute("INSERT INTO Projects(Code) VALUES('P')").lastrowid
        cid = db.execute("INSERT INTO Contacts(FullName) VALUES('C')").lastrowid
        db.commit()
        with sqlite3.connect(path) as other:
            other.execute('PRAGMA foreign_keys=ON')
            assert db.execute(assign, dict(project=pid,contact=cid)).rowcount == 1
            db.commit()
            assert other.execute(toggle, dict(id=cid,active=0)).rowcount == 0
            other.commit()
            db.execute(remove, dict(project=pid,contact=cid)); db.commit()
            assert other.execute(toggle, dict(id=cid,active=0)).rowcount == 1
            other.commit()
            assert db.execute(assign, dict(project=pid,contact=cid)).rowcount == 0

ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation', 'v': 'clr-namespace:Suron.ProjectTracker.Views'}
main = etree.parse(str(app / 'Views/MainWindow.xaml'))
assert main.xpath('//w:Button[@CommandParameter="Contacts"]', namespaces=ns)
assert main.xpath('//w:ComboBoxItem[@Tag="Contacts"]', namespaces=ns)
assert main.xpath('//v:ContactDirectoryView[@*[local-name()="Name"]="ContactManagerView"]', namespaces=ns)
project = etree.parse(str(app / 'Views/ProjectEditorWindow.xaml'))
assert project.xpath('//v:ContactDirectoryView[@*[local-name()="Name"]="ProjectContactsView"]', namespaces=ns)
view = etree.parse(str(app / 'Views/ContactDirectoryView.xaml'))
for field in ('FullName','BusinessName','EmailAddress','Phone1','Phone2','AssignedProjects','ActiveLabel'):
    assert view.xpath(f'//*[@Binding="{{Binding {field}}}" or @Text="{{Binding {field}}}"]')
for handler in ('NewContact_Click','EditContact_Click','AssignExisting_Click','ManageAssignments_Click','RemoveAssignment_Click','ToggleActive_Click'):
    assert view.xpath(f'//w:Button[@Click="{handler}"]', namespaces=ns)
for token in ('ContactRules.Validate(contact)', 'AssignContactInternal(connection, tx, projectId.Value, id)', 'tx.Commit()', 'NOT EXISTS (SELECT 1 FROM ProjectContacts WHERE ContactId=$id)'):
    assert token in contacts
assert 'DELETE FROM Contacts' not in contacts
for name in ('ContactDirectoryView','ContactEditorWindow','ContactAssignmentsWindow'):
    path=app / f'Views/{name}.xaml'
    tree=etree.parse(str(path))
    source=path.with_suffix('.xaml.cs').read_text('utf8')
    for handler in tree.xpath('//@Click | //@SelectionChanged | //@TextChanged'):
        assert re.search(r'\b' + re.escape(handler) + r'\s*\(', source), (name,handler)
print('Contact management: actual SQL, migration, M:N, lifecycle constraints, rollback, backup, independent connections, and UI wiring: OK')
