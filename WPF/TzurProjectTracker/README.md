# Suron Project Tracker — WPF / SQLite

Windows desktop project and task tracker built from `Production_Work_Tracker_NO_MACRO.xlsx`.
Hebrew interface with right-to-left layout, responsive window sizes, and a local SQLite database.

## Included

- **Starter database** (`Assets/starter.db`) populated with the workbook's **10 actual projects** (2 active, 8 inactive), 2 historical notes, and 0 real tasks. Placeholder W-011..W-200 and T-001..T-300 rows are deliberately not imported.
- **Dashboard** for active projects, overdue follow-ups, missing follow-up dates, overdue deliveries, deliveries due in 7 days, and overdue tasks.
- **Projects** with search, active-only filter, creation, editing, Excel re-import, and computed tracking/delivery statuses.
- **Tasks** with searchable list, status filter, assignable project, owner, priority, dates, create/edit/delete.
- **History** of project notes and audit events. Changes to the last note append a new entry rather than deleting the old note.
- **SQLite backup**, performed through the SQLite backup API instead of copying a live WAL file.
- **Responsive WPF**: collapsible navigation at <1100 DIP, compact header at <720 DIP, card layouts replacing DataGrids at <800 DIP, and one-column edit forms at <760 / <690 DIP.

## Requirements

- Windows 10 or 11, x64 recommended.
- .NET 8 SDK for building (or Visual Studio with .NET desktop development workload).
- Internet access to restore the NuGet packages once (Microsoft.Data.Sqlite 8.0.34, ClosedXML 0.104.2, Microsoft.Web.WebView2 1.0.3967.48, and the existing configuration package).
- Microsoft Edge WebView2 Runtime on workstations using PDF export (offline installation supported; no Internet connection is needed to render a report).
- No Microsoft Excel installation or SQL Server required.

## Run in Visual Studio

1. Open `Suron.ProjectTracker/Suron.ProjectTracker.csproj`.
2. Restore NuGet dependencies (Visual Studio does this automatically).
3. Set the application as the startup project and press **F5**.

Or in PowerShell:

```powershell
cd .\Suron.ProjectTracker
dotnet restore
dotnet run
```

To create a self-contained Windows publication, execute `build.ps1` from the root directory. The output goes to `publish/`.

## Storage and data handling

The SQLite database path is configured through `Suron.ProjectTracker/App.config`:

```xml
<appSettings>
  <add key="DatabasePath" value="%LOCALAPPDATA%\SuronProjectTracker\projects.db" />
</appSettings>
```

At runtime the app reads an external **`App.config` located next to the executable** (not the generated `.dll.config`). The project copies `App.config` to build and publish output and excludes it from single-file bundling, so you can edit it without recompiling. The setting accepts an absolute path (including a UNC path), environment variables such as `%LOCALAPPDATA%`, or a relative path resolved against the application directory. Restart the app after changing it.

To change the location from the running application, click **הגדרות מסד נתונים** in the footer. The dialog displays the active database path and the editable value from the external `App.config`. Enter a path or browse to an existing SQLite database, then click **שמור נתיב**. The application validates that the database can be read and contains the six required Project Tracker tables before saving. Validation errors and configuration write errors leave the dialog open. The new setting applies after restarting; the active connection and current database path are not switched during the session.

The application must have permission to write the external `App.config` in its installation directory. If the configured database is missing or inaccessible at startup, the application displays the error and offers selection of an existing database file. A valid saved path triggers a new startup attempt; cancelling closes the application. It never creates or copies a replacement database automatically. Changing `DatabasePath` does **not** move any existing database.

Future launches retain the data at the configured path; rebuilding the application does not overwrite it. Backup using the button on the Projects page. Avoid putting the live `.db` on a OneDrive/SharePoint sync folder or a network share during concurrent editing.

The Excel importer reads the Hebrew worksheets `פרטי עבודות` and `משימות שוטפות` and only imports project rows with real fields (B:N) and task rows with a nonempty action description (E). It **updates records with matching W-/T- codes**, so the app asks before replacing previously edited values. If any parsed task refers to an unknown project, the import is rolled back.

The computed follow-up status matches the workbook's original rules:

- Inactive: `לא פעיל`
- Completed: `נסגר`
- Missing follow-up date: `חסר תאריך מעקב`
- Past follow-up date: `באיחור`
- Today: `היום`
- 1–3 days: `בקרוב`
- Later: `תקין`

**Delivery status is computed independently**; a project can simultaneously be missing a follow-up date and be overdue for delivery.

The database is stored per Windows account. This is a **local single-user first release**, not a multi-user central service.

## Project structure

```text
Suron.ProjectTracker/
  App.xaml[.cs]                Shared styles and startup
  Models/Records.cs            Project/task/updates and tracking rules
  Data/ProjectRepository.cs    SQLite schema, CRUD, transaction-based XLSX import, backup
  Infrastructure/              ObservableObject and RelayCommand
  ViewModels/MainViewModel.cs  Navigation, filters, summaries, actions
  Views/MainWindow.xaml[.cs]   Dashboard, project/task lists, activity, responsive switching
  Views/ProjectEditorWindow.*  Project details, notes, linked tasks
  Views/TaskEditorWindow.*     Task CRUD editor
  Assets/starter.db            Initial data from workbook
```

## Validation status

The SQLite starter database is validated with `PRAGMA integrity_check` and `PRAGMA foreign_key_check`. All XAML files are XML-validated, static resources and named event handlers are checked, and CRUD is smoke-tested against the SQLite schema via `tests/verify_project.py`. The offline checks in `tests/verify_database_settings.py` verify settings UI wiring, the missing-file startup guard and the no-create connection mode. These are static regression checks, not a substitute for running the WPF application.

**The WPF application could not be compiled or executed in the authoring environment (Linux, no Windows .NET desktop toolchain).** Run `dotnet build` or F5 on Windows to complete a true compiler and UI validation pass.


## Diagnostic logging and user actions

`Infrastructure/AppLog.cs` adds an independent, thread-safe local JSON Lines diagnostic logger. It does not write to SQLite, does not replace the existing `ActivityLog` business audit table, and adds no NuGet dependency. Logging failures are isolated from application operations.

**Default location:** `%LOCALAPPDATA%\Suron\ProjectTracker\Logs`.

If the primary location is unavailable, the logger switches for the rest of that process to `%TEMP%\Suron\ProjectTracker\Logs`. If both are unavailable, it attempts to write to the .NET Trace output. Each process has a unique session ID and file name (`tracker-YYYYMMDD-<session>-001.jsonl`); files roll by UTC date and approximately 5 MB, and old log files are cleaned up on first use (30-day best-effort retention). Individual records are appended and closed immediately rather than buffered in memory. A single exceptionally large record may exceed the size threshold.

Each record contains UTC time, sequence, severity (`DEBUG`, `INFO`, `WARN`, `ERROR`, `FATAL`), session and operation IDs, process/thread IDs, Windows username, machine name, event name, message, and exception details when applicable. Repository operations record elapsed milliseconds and success or failure; nested operations include a parent ID in their START message. Exception records preserve stack traces and inner exceptions, subject to best-effort URL and credential redaction. Unhandled exception hooks log without suppressing existing exception behavior.

Coverage includes startup/shutdown, database connection and recovery, configuration validation and saves, navigation, selection, searches (length/count only, not text), filtering, refresh, project/task editor actions and validation, delete confirmations, import and backup, SQLite query counts and transaction commits. Import failure logs identify the parsing row or upsert stage; successful imports log totals rather than every row. A committed DB operation remains distinguishable from a later refresh/UI failure. No SQL parameter payloads, project/task descriptions, notes, workbook cell values or external link URLs are intentionally recorded. File paths, record IDs, Windows identities and library exception text can still be sensitive; treat logs as internal diagnostic records.

### Inspect logs in PowerShell

```powershell
$logDir = Join-Path $env:LOCALAPPDATA 'Suron\ProjectTracker\Logs'
Get-ChildItem $logDir -Filter 'tracker-*.jsonl' |
    Sort-Object LastWriteTimeUtc -Descending |
    Select-Object -First 1 |
    Get-Content -Encoding UTF8 |
    ForEach-Object { $_ | ConvertFrom-Json } |
    Select-Object timestampUtc, sequence, level, operation, message, exception
```

To reconstruct a session, filter all files by the same session ID and sort parsed records by `sequence`. The independent SQLite activity table continues to hold committed business events. The diagnostic files are not a tamper-proof or centralized audit system.

### Offline verification

Run `python tests/verify_logging.py` for source coverage, `python tests/verify_database_settings.py` for startup/settings checks, and `python tests/verify_project.py` for XAML and starter database smoke checks. These checks do not execute the C# logger or Windows WPF runtime. Build and exercise startup recovery, editor cancellation/save, import, backup, and exception logging on Windows.

## Project PDF report

Open a project and click **הפק דוח PDF** in the editor footer. Choose a PDF destination. When the export succeeds, the editor offers to open it in the default PDF viewer.

The A4 RTL report includes all project form fields, current note, computed delivery/follow-up status, the OneNote link, linked tasks with owners, priorities, dates and notes, and every saved project update (including entries beyond the editor's 100-item display limit). The form's current values are exported, including unsaved edits; a new project is labelled as a draft. Export does not save project edits or change the database. Multiple pages are written to one PDF, with no intentional note or history truncation.

The report uses embedded HTML templates and Microsoft Edge WebView2's local PDF printing API. No report data is sent to a remote service; the document is served to the browser in memory, requests for other resources are blocked, and the browser uses an InPrivate controller. A WebView2 runtime is required even for the self-contained publish. The destination is replaced only after the staging PDF is generated and checked. If the target cannot be written or the runtime is missing, the user receives an error and can retry.

### Verification

- `python tests/verify_project_report.py` checks XAML wiring, template field coverage, and both the limited and unlimited history SQL queries using SQLite.
- `dotnet run --project tests/ProjectReport.Tests` exercises the actual C# report builder, including escaping, missing data, 125 updates and date statuses.
- On Windows, run `dotnet build`, open an existing project, change the quantity or note without saving, export a PDF, and confirm that the exported values are current while SQLite remains unchanged. Also test an empty draft, a project with more than 100 updates, cancellation of Save As, a locked/unwritable destination, repeated exports, and the `build.ps1` self-contained publication.

The offline Python checks passed in the authoring environment. The HTML templates were separately rendered with synthetic data in WeasyPrint and visually inspected; a 19-page stress test preserved 20 long task notes and 125 update markers. The environment had no .NET SDK or Windows WPF/WebView2 runtime, so the actual C# tests, build, native PDF generation and publish remain unverified.

### Project task management

Every task in the project editor has an `עריכת משימה` action. It opens the existing task editor with all fields available (title, owner, linked project, status, priority, opening date, due date, and note). Saving a task commits it independently of project edits; the project task list reloads on successful save and the main screen refreshes after the project editor closes. Cancelling the task editor does not persist its edits.

Task workflow statuses are now `התחלה` (default), `בטיפול`, `בעבודה`, and `סיום`. Legacy values are normalized when read and on subsequent writes: `חדש`/`פתוח`/blank → `התחלה`; `ממתין` → `בטיפול`; `בביצוע` → `בעבודה`; `הושלם / נסגר` → `סיום`. Unknown historical values are preserved and require selecting a supported status when manually editing the task. Existing databases are not rebuilt or bulk-updated; no schema migration is necessary. Finished tasks are excluded from overdue counts and included in the PDF completion count. Project-level statuses are unchanged.

Verification: `python tests/verify_task_management.py` exercises XAML wiring and the actual repository SQLite statements using an isolated database. `dotnet run --project tests/ProjectReport.Tests` includes status normalization, deadlines and PDF regression assertions. Windows WPF runtime interaction must be tested on a Windows workstation.
