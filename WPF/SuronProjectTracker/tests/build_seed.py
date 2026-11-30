"""Generate the distributable first-run SQLite database from the supplied Excel workbook.

Usage: python tests/build_seed.py /path/to/workbook.xlsx /path/to/starter.db
Requires openpyxl only for this build-time utility, not for the WPF application.
"""
import datetime as dt
from pathlib import Path
import re
import sqlite3
import sys
import openpyxl


def build_schema_from_repository(root: Path) -> str:
    source = (root / "Suron.ProjectTracker" / "Data" / "ProjectRepository.cs").read_text(encoding="utf-8")
    found = re.search(r'SqlSchema\s*=\s*"""\s*(.*?)\s*""";', source, re.DOTALL)
    if not found:
        raise RuntimeError("SQL schema not found")
    return found.group(1)


def main(input_path: Path, output: Path):
    root = Path(__file__).resolve().parents[1]
    workbook = openpyxl.load_workbook(input_path, data_only=False, read_only=True)
    projects_sheet = workbook['פרטי עבודות']
    tasks_sheet = workbook['משימות שוטפות']
    output.parent.mkdir(parents=True, exist_ok=True)
    output.unlink(missing_ok=True)
    c = sqlite3.connect(output)
    c.execute('PRAGMA foreign_keys=ON')
    c.executescript(build_schema_from_repository(root))
    now = dt.datetime.now(dt.timezone.utc).isoformat()

    def ensure_customer(name):
        name = (name or '').strip()
        if not name:
            return None
        c.execute("INSERT OR IGNORE INTO Customers(Name) VALUES(?)", (name,))
        return c.execute("SELECT Id FROM Customers WHERE Name=? COLLATE NOCASE", (name,)).fetchone()[0]

    project_map = {}
    count = 0
    for values in projects_sheet.iter_rows(min_row=5, max_col=14, values_only=True):
        if not any(x is not None and str(x).strip() for x in values[1:14]):
            continue
        code, name, customer, suron_part, customer_part, quantity, status, note, corder, sorder, delivery, followup, active, url = values
        if not code:
            raise ValueError('Populated project row has no project code')
        def date(x):
            return x.date().isoformat() if isinstance(x, (dt.date, dt.datetime)) else None
        cur = c.execute('''
        INSERT INTO Projects(Code, Name, CustomerId, SuronPartNumber, CustomerPartNumber, Quantity, Status,
             LastNote, CustomerOrderNumber, SuronOrderNumber, DeliveryDate, FollowUpDate, IsActive,
             OneNoteUrl,CreatedAtUtc,UpdatedAtUtc)
        VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)
        ''', (str(code).strip(), name or '', ensure_customer(customer), suron_part or '', customer_part or '', quantity,
              status or '', note or '', str(corder) if corder is not None else '',
              str(sorder) if sorder is not None else '', date(delivery), date(followup), 1 if active=='פעיל' else 0,
              url or '', now, now))
        project_id=cur.lastrowid
        project_map[str(code).strip()]=project_id
        if note:
            c.execute("INSERT INTO ProjectUpdates(ProjectId, Note, CreatedAtUtc, CreatedBy) VALUES(?,?,?,?)",
                      (project_id,note,now,'Excel starter data'))
        count+=1
    task_count=0
    for values in tasks_sheet.iter_rows(min_row=5,max_col=11,values_only=True):
        code, project_code, _project_name, _customer_name, title, assigned, status, priority, start, due, note=values
        if not title or not str(title).strip():
            continue
        project_id=project_map.get(str(project_code).strip()) if project_code else None
        if project_code and project_id is None:
            raise ValueError('Unknown task project code: '+str(project_code))
        date=lambda x: x.date().isoformat() if isinstance(x, (dt.date, dt.datetime)) else None
        c.execute('''INSERT INTO Tasks(Code,ProjectId,Title,AssignedTo,Status,Priority,OpenDate,DueDate,LastNote,
            CreatedAtUtc,UpdatedAtUtc) VALUES(?,?,?,?,?,?,?,?,?,?,?)''',
                  (code,project_id,title,assigned or '',status or 'חדש',priority or 'בינונית',date(start),date(due),note or '',now,now))
        task_count+=1
    c.commit()
    assert c.execute('PRAGMA integrity_check').fetchone()[0]=='ok'
    assert c.execute('PRAGMA foreign_key_check').fetchall()==[]
    print(f'Generated {output}: {count} projects and {task_count} tasks')
    c.close()

if __name__=='__main__':
    if len(sys.argv)!=3:
        raise SystemExit('Usage: python build_seed.py workbook.xlsx starter.db')
    main(Path(sys.argv[1]),Path(sys.argv[2]))
