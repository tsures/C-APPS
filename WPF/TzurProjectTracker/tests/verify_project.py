"""Offline structural and starter-data checks. Run: python tests/verify_project.py"""
from pathlib import Path
import re
import sqlite3
from lxml import etree

ROOT=Path(__file__).resolve().parents[1]
APP=ROOT/'Suron.ProjectTracker'
SEED=APP/'Assets'/'starter.db'
XAML='http://schemas.microsoft.com/winfx/2006/xaml'
resources=set()
for path in APP.rglob('*.xaml'):
    doc=etree.parse(str(path))
    root=doc.getroot()
    for element in doc.iter():
        key=element.get(f'{{{XAML}}}Key')
        if key:
            resources.add(key)
    class_name=root.get(f'{{{XAML}}}Class')
    assert class_name, f'No x:Class in {path}'
    code_path=Path(str(path)+'.cs')
    if path.name != 'App.xaml':
        assert code_path.exists(), f'No code-behind for {path}'
    assert re.search(r'partial class '+re.escape(class_name.rsplit('.',1)[1])+r'\b',code_path.read_text('utf8'))
    source=code_path.read_text('utf8')
    handlers=[]
    for element in doc.iter():
        for attribute_name,handler in element.attrib.items():
            if attribute_name in ('Click','SizeChanged','MouseDoubleClick'):
                handlers.append(handler)
    for handler in handlers:
        assert re.search(r'\b'+re.escape(handler)+r'\s*\(',source), f'Missing handler {handler} in {path.name}'
    print('XAML OK:',path.relative_to(ROOT),'class',class_name)

for path in APP.rglob('*.xaml'):
    s=path.read_text('utf8')
    for ref in re.findall(r'\{StaticResource\s+(\w+)\}',s):
        assert ref in resources, f'Undefined resource {ref} in {path}'
print('Resource references OK:',len(resources),'defined')

with sqlite3.connect(SEED) as c:
    c.execute('PRAGMA foreign_keys=ON')
    assert c.execute('PRAGMA integrity_check').fetchone()[0]=='ok'
    assert c.execute('PRAGMA foreign_key_check').fetchall()==[]
    assert c.execute('SELECT COUNT(*) FROM Projects').fetchone()[0]==10
    assert c.execute('SELECT COUNT(*) FROM Projects WHERE IsActive=1').fetchone()[0]==2
    assert c.execute('SELECT COUNT(*) FROM Tasks').fetchone()[0]==0
    assert c.execute('SELECT COUNT(*) FROM ProjectUpdates').fetchone()[0]==2
    assert c.execute('SELECT COUNT(*) FROM Projects WHERE IsActive=1 AND FollowUpDate IS NULL').fetchone()[0]==2
    assert c.execute('SELECT COUNT(*) FROM Projects WHERE IsActive=1 AND DeliveryDate<date(?)',('2026-11-18',)).fetchone()[0]==2
    assert set(c.execute('SELECT Code FROM Projects WHERE IsActive=1').fetchall())=={('W-001',),('W-004',)}
    c.execute('SAVEPOINT dryrun')
    c.execute('INSERT INTO Projects(Code,Name,Status,IsActive) VALUES (?,?,?,?)',('W-011','Test project','חדש',1))
    project_id=c.execute('SELECT Id FROM Projects WHERE Code=?',('W-011',)).fetchone()[0]
    c.execute('INSERT INTO Tasks(Code,ProjectId,Title,Status,Priority) VALUES(?,?,?,?,?)',('T-001',project_id,'Test task','פתוח','בינונית'))
    assert c.execute('SELECT COUNT(*) FROM Tasks WHERE ProjectId=?',(project_id,)).fetchone()[0]==1
    c.execute('UPDATE Projects SET Name=? WHERE Id=?',('Renamed',project_id))
    assert c.execute('SELECT Name FROM Projects WHERE Id=?',(project_id,)).fetchone()[0]=='Renamed'
    c.execute('ROLLBACK TO dryrun')
    c.execute('RELEASE dryrun')
    assert c.execute('SELECT COUNT(*) FROM Projects').fetchone()[0]==10
print('Starter SQLite checks OK: 10 projects, 2 active, 2 preserved notes, CRUD transaction validated')
source=(APP/'Data'/'ProjectRepository.cs').read_text('utf8')
assert 'LastInsertRowId' not in source
assert 'SELECT last_insert_rowid()' in source
assert 'source.BackupDatabase(backup)' in (APP/'Data'/'DatabaseManagementService.cs').read_text('utf8')
assert 'tx.Commit()' in source
layout=(APP/'Views'/'MainWindow.xaml.cs').read_text('utf8')
for token in ('ActualWidth < 1100','ActualWidth < 800','ActualWidth < 720'):
    assert token in layout
print('Static code and responsive breakpoints checks OK')
