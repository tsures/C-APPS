"""Offline report wiring and template checks. Runtime tests: dotnet run --project tests/ProjectReport.Tests."""
from pathlib import Path
from lxml import etree, html
import re
import sqlite3

root = Path(__file__).resolve().parents[1]
app = root / 'Suron.ProjectTracker'
view = etree.parse(str(app / 'Views/ProjectEditorWindow.xaml'))
ns = {'w': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
assert len(view.xpath('//w:Button[@Click="ExportPdf_Click"]', namespaces=ns)) == 1, 'Missing PDF export button'
code = (app / 'Views/ProjectEditorWindow.xaml.cs').read_text('utf8')
assert 'private async void ExportPdf_Click' in code
export = code.split('private async void ExportPdf_Click', 1)[1].split('private void AddTask_Click', 1)[0]
assert '_project.Clone()' in export and 'QuantityBox.Text' in export
assert 'includeAll: true' in export and 'GetTasks()' in export
assert not re.search(r'_repository\.SaveProject\s*\(', export), 'Report export must not save project fields'
assert 'SaveFileDialog' in export and 'Task.Run' in export and 'finally' in export
repo = (app / 'Data/ProjectRepository.cs').read_text('utf8')
assert 'GetProjectUpdates(long projectId, bool includeAll = false)' in repo
assert '(includeAll ? "" : " LIMIT 100")' in repo
# Prove that the query returns all rows when asked while retaining the UI cap.
query = re.search(r'"""\s*(SELECT Id,ProjectId,Note,CreatedAtUtc,CreatedBy FROM ProjectUpdates.*?DESC)\s*"""\s*\+\s*\(includeAll', repo, re.S).group(1)
with sqlite3.connect(':memory:') as db:
    db.execute('CREATE TABLE ProjectUpdates(Id INTEGER, ProjectId INTEGER, Note TEXT, CreatedAtUtc TEXT, CreatedBy TEXT)')
    db.executemany('INSERT INTO ProjectUpdates VALUES(?,?,?,?,?)', [(i, 7, f'note {i}', '2026-11-30', 'QA') for i in range(125)] + [(999, 8, 'other project', '2026-11-30', 'QA')])
    assert len(db.execute(query + ' LIMIT 100', {'id':7}).fetchall()) == 100
    rows = db.execute(query, {'id':7}).fetchall()
    assert len(rows) == 125 and rows[0][0] == 124 and rows[-1][0] == 0
report = app / 'Reports'
main = (report / 'ProjectReportTemplate.html').read_text('utf8')
assert html.fromstring(main).get('dir') == 'rtl'
assert '@page' in main and 'overflow-wrap: anywhere' in main
for name in ('Name','Code','Id','CustomerName','SuronPartNumber','CustomerPartNumber','Quantity','Status','ActiveLabel','CustomerOrderNumber','SuronOrderNumber','DeliveryDate','FollowUpDate','DeliveryStatus','TrackingStatus','OneNoteLink','LastNote','Tasks','Updates'):
    assert '{{'+name+'}}' in main, name
for file, fields in [('ProjectReportTask.html', ('Code','Title','AssignedTo','Status','Priority','OpenDate','DueDate','DeadlineStatus','LastNote')), ('ProjectReportUpdate.html', ('CreatedBy','DisplayDate','Note'))]:
    text=(report / file).read_text('utf8')
    for field in fields: assert '{{'+field+'}}' in text, field
renderer = (report / 'ProjectReportPdfService.cs').read_text('utf8')
assert 'PrintToPdfAsync' in renderer and 'File.Move' in renderer and 'ShouldPrintBackgrounds = true' in renderer
assert 'WebResourceRequested' in renderer and 'Cache-Control: no-store' in renderer
print('Project report offline wiring, SQL history limit and template coverage checks OK')
