"""Offline schema and XAML contract checks; run MSTest on Windows for C# behavior."""
from pathlib import Path
from lxml import etree
import re
import sqlite3
import tempfile

root = Path(__file__).resolve().parents[1]
app = root / 'Suron.ProjectTracker'
repo = (app / 'Data/ProjectRepository.cs').read_text('utf-8')
orders = (app / 'Data/ProjectRepository.OrderLines.cs').read_text('utf-8')
legacy_schema = re.search(r'internal static readonly string SqlSchema = """(.*?)""";', repo, re.S).group(1)
order_schema = re.search(r'private const string OrderSchema = """(.*?)""";', orders, re.S).group(1)
assert 'InitializeOrderSchema(connection);' in repo

with sqlite3.connect(':memory:') as db:
    db.execute('PRAGMA foreign_keys=ON')
    db.executescript(legacy_schema)
    db.execute("INSERT INTO Projects(Code,Name,Quantity,Status) VALUES('W-001','Example',50,'בייצור')")
    before = db.execute('SELECT Quantity FROM Projects').fetchone()[0]
    db.executescript(order_schema)
    db.executescript(order_schema)
    after = db.execute('SELECT Quantity FROM Projects').fetchone()[0]
    assert before == after == 50
    db.execute('INSERT INTO ProjectOrderLines(ProjectId,LineNumber,ItemName,OrderedQuantity) VALUES(1,1,?,50)', ('A',))
    db.execute('INSERT INTO ProjectOrderLines(ProjectId,LineNumber,ItemName,OrderedQuantity) VALUES(1,2,?,100)', ('B',))
    db.execute('INSERT INTO ProjectDeliveries(OrderLineId,DeliveryDate,Quantity,DeliveryType,DeliveryState,ApprovalStatus) VALUES(1,?,?,?,?,?)',
               ('2026-12-15',5,'דוגמאות לאישור','סופק','ממתין לאישור'))
    db.execute('INSERT INTO ProjectDeliveries(OrderLineId,DeliveryDate,Quantity,DeliveryType,DeliveryState,ApprovalStatus) VALUES(1,?,?,?,?,?)',
               ('2026-12-20',45,'אספקה רגילה','מתוכנן','לא נדרש'))
    assert db.execute("SELECT SUM(Quantity) FROM ProjectDeliveries WHERE OrderLineId=1 AND DeliveryState='סופק'").fetchone()[0] == 5
    assert db.execute("SELECT SUM(Quantity) FROM ProjectDeliveries WHERE OrderLineId=2 AND DeliveryState='סופק'").fetchone()[0] is None
    assert db.execute('PRAGMA foreign_key_check').fetchall() == []

ns = {'w':'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
main = etree.parse(str(app/'Views/MainWindow.xaml'))
assert len(main.xpath('//w:CheckBox[@Click="ProjectCompletion_Click"]',namespaces=ns)) == 2
assert len(main.xpath('//w:CheckBox[@Click="TaskCompletion_Click"]',namespaces=ns)) == 2
editor = etree.parse(str(app/'Views/ProjectEditorWindow.xaml'))
assert len(editor.xpath('//w:TabItem[@Header="שורות הזמנה"]',namespaces=ns)) == 1
orders_view = etree.parse(str(app/'Views/ProjectOrderLinesView.xaml'))
assert len(orders_view.xpath('//w:DataGrid[@x:Name="LinesGrid"]', namespaces={**ns, 'x':'http://schemas.microsoft.com/winfx/2006/xaml'})) == 1
assert len(orders_view.xpath('//w:DataGrid[@x:Name="DeliveriesGrid"]', namespaces={**ns, 'x':'http://schemas.microsoft.com/winfx/2006/xaml'})) == 1
progress_bars = orders_view.xpath('//w:ProgressBar', namespaces=ns)
assert len(progress_bars) == 1
assert progress_bars[0].get('Value') == '{Binding ProgressPercent, Mode=OneWay}'
print('Quick completion and partial delivery offline schema/XAML checks passed')
