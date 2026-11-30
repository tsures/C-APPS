"""Offline task-management checks: actual SQLite statements and XAML wiring."""
from pathlib import Path
import re
import sqlite3
from lxml import etree

APP = Path(__file__).resolve().parents[1] / 'Suron.ProjectTracker'
source = lambda name: (APP / name).read_text('utf8')
ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
view = etree.parse(str(APP / 'Views/ProjectEditorWindow.xaml'))
assert view.xpath('//w:ItemsControl[contains(@ItemsSource,"ProjectTasks")]//w:Button[@Click="EditTask_Click"]', namespaces=ns), 'Each project task needs an edit action'
editor = source('Views/ProjectEditorWindow.xaml.cs')
assert 'DataContext: TaskRecord task' in editor and 'OpenProjectTaskEditor(task)' in editor
assert 'editor.ShowDialog()' in editor and 'if (result == true) RefreshDetails();' in editor
model = source('Models/Records.cs')
assert 'TaskStatuses = [TaskStarted, TaskInTreatment, TaskInProgress, TaskFinished]' in model
assert 'public string Status { get; set; } = TrackingRules.TaskStarted;' in model
assert 'IsTaskCompleted(task.Status)' in model
repo = source('Data/ProjectRepository.cs')
assert 'Status = TrackingRules.NormalizeTaskStatus(reader.GetString(7))' in repo
assert 'task.Status = TrackingRules.NormalizeTaskStatus(task.Status);' in repo
assert 'TrackingRules.NormalizeTaskStatus(oldStatus)' in repo
query = re.search(r'"""\s*(SELECT t\.Id,t\.Code,t\.ProjectId,.*?t\.DueDate,t\.Code)\s*"""', repo, re.S).group(1)
schema = re.search(r'SqlSchema\s*=\s*"""\s*(.*?)\s*""";', repo, re.S).group(1)
update = re.search(r'"""\s*(UPDATE Tasks SET ProjectId=.*?WHERE Id=\$id)\s*"""', repo, re.S).group(1)
with sqlite3.connect(':memory:') as db:
    db.execute('PRAGMA foreign_keys=ON')
    db.executescript(schema)
    db.execute("INSERT INTO Projects(Code,Name) VALUES('W-1','Project')")
    db.execute("INSERT INTO Tasks(Code,ProjectId,Title,DueDate) VALUES('T-1',1,'Default','2026-12-31')")
    assert db.execute('SELECT Status FROM Tasks WHERE Id=1').fetchone()[0] == 'התחלה'
    for i, status in enumerate(['סיום','הושלם / נסגר','בעבודה','בטיפול'], 2):
        db.execute('INSERT INTO Tasks(Code,ProjectId,Title,Status,DueDate) VALUES(?,1,?,?,?)',(f'T-{i}',f'Task {i}',status,'2020-01-01'))
    db.execute("INSERT INTO TaskUpdates(TaskId,Note,CreatedAtUtc,CreatedBy) VALUES(4,'historical note','2020-01-01','test')")
    assert [row[0] for row in db.execute(query)][-2:] == [2,3], 'Both old and new completion statuses must sort last'
    db.execute(update, dict(id=4, project=1, title='Edited task', assigned='QA', status='סיום', priority='גבוהה', open='2026-11-01', due='2026-11-30', note='New note'))
    assert db.execute('SELECT Title,AssignedTo,Status,Priority,OpenDate,DueDate,LastNote,ProjectId FROM Tasks WHERE Id=4').fetchone() == ('Edited task','QA','סיום','גבוהה','2026-11-01','2026-11-30','New note',1)
    assert db.execute('SELECT Note FROM TaskUpdates WHERE TaskId=4').fetchone()[0]=='historical note'
    assert db.execute('SELECT COUNT(*) FROM Tasks').fetchone()[0]==5
    assert db.execute('PRAGMA foreign_key_check').fetchall()==[]
report = source('Reports/ProjectReportHtml.cs')
assert 'TrackingRules.NormalizeTaskStatus(task.Status)' in report
assert 'TrackingRules.IsTaskCompleted(t.Status)' in report
assert 'Statuses { get; } = TrackingRules.TaskStatuses;' in source('Views/TaskEditorWindow.xaml.cs')
print('Task management offline checks passed: per-task edit wiring, canonical statuses, SQLite update and history preservation, completion sort, report wiring.')
