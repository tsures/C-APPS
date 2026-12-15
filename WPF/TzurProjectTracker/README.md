# Tsur Project Tracker

**Tsur Project Tracker** is a Windows desktop application for tracking projects, production work, tasks, contacts, follow-up dates, and delivery deadlines. It is built with **C# / WPF on .NET 8**, uses a **Hebrew right-to-left interface**, and stores application data in **SQLite**.

The application originated from the `Production_Work_Tracker_NO_MACRO.xlsx` workbook and has grown into a standalone project-management tool. It does not require Microsoft Excel or SQL Server to run.

> **Project naming:** The user-facing project name is **Tsur Project Tracker**. Existing solution paths, assemblies, and C# namespaces retain `Suron.ProjectTracker` for compatibility.

## Features

| Area | Capabilities |
| --- | --- |
| Dashboard | Active projects, overdue follow-ups, missing follow-up dates, upcoming or overdue deliveries, and overdue tasks. |
| Projects | Create, edit, search, filter, and track projects, customers, order numbers, quantities, statuses, and important dates. |
| Project hierarchy | Assign master projects and child projects while preserving each project's own details and tasks. |
| Delivery Gantt | Timeline view for master projects and their related work, with week/month navigation, searching, and delivery/follow-up indicators. |
| Tasks | Assign tasks to projects, track owners, priorities, due dates, notes, and workflow statuses. |
| Contacts | Central contact directory, business information, active/inactive status, and many-to-many project assignments. |
| Linked files | Associate local, network, or SharePoint file URLs/paths with a project; drag multiple files from Windows Explorer to add their paths. |
| Project reports | Export A4, RTL PDF reports with project information, tasks, notes, and update history. |
| Calendar | Prepare Outlook calendar events for project delivery and follow-up dates; support available calendar/ICS targets. |
| History and audit | Append-only project/task updates and a separate business activity history. |
| Database management | Select, inspect, back up, create, and restore SQLite databases from the application. |
| Diagnostics | Local structured JSON Lines logging for application and repository operations. |

### Linked files: references only

In **Project Details → קבצים מקושרים**, users can add file references manually or drag and drop multiple files from Windows File Explorer.

- Only the **original file path** is saved; the application does **not** copy, upload, move, or modify the dropped file.
- The grid displays the **file name** and a **file-type icon**. Hover over the file name to see the **complete path**.
- Existing **Open**, **Edit**, and **Remove** actions remain available. Removing a reference does not delete its source file.
- A project must be saved before file references can be added.
- References may point to local files, UNC/network paths, or supported web/SharePoint URLs. Opening a target depends on its availability and the current user's access rights.

## Technology

- **Language:** C#
- **UI:** WPF, .NET 8 (`net8.0-windows`)
- **Storage:** SQLite via `Microsoft.Data.Sqlite`
- **Excel import:** ClosedXML
- **PDF generation:** Microsoft Edge WebView2 local printing
- **Configuration:** External `App.config`
- **Target platform:** Windows 10 / 11

The repository's project file defines the dependency versions; use NuGet restore rather than maintaining package versions manually in this README.

## Getting started

### Prerequisites

- Windows 10 or Windows 11.
- Visual Studio 2022 with the **.NET desktop development** workload, or the **.NET 8 SDK**.
- Internet access for the initial NuGet package restore, unless the packages are available in a local cache.
- Microsoft Edge **WebView2 Runtime** for PDF generation.

### Build and run

Open the solution in Visual Studio:

```text
Suron.ProjectTracker/Suron.ProjectTracker.sln
```

Set `Suron.ProjectTracker` as the startup project and press **F5**.

Alternatively, run the following commands in **PowerShell** from the repository root:

```powershell
dotnet restore .\Suron.ProjectTracker\Suron.ProjectTracker.sln
dotnet build .\Suron.ProjectTracker\Suron.ProjectTracker.sln --configuration Debug
dotnet run --project .\Suron.ProjectTracker\Suron.ProjectTracker.csproj
```

### Publish a Windows build

Run the repository's publishing script from PowerShell:

```powershell
.\build.ps1
```

This publishes a **self-contained, single-file `win-x64` release** into the `publish/` directory. The `App.config` file is distributed separately from the executable so the database connection can be configured without rebuilding.

> A self-contained publication still requires the **WebView2 Runtime** for PDF reports.

## Database configuration

The application stores its database path in the **external** `App.config` file located alongside the running executable:

```xml
<appSettings>
  <add key="DatabasePath" value="%LOCALAPPDATA%\SuronProjectTracker\projects.db" />
</appSettings>
```

`DatabasePath` supports absolute Windows paths, UNC paths, environment variables, and paths relative to the application directory.

From within the application, use **ניהול מסד נתונים** (Database Management) to:

- View the currently active database.
- Run integrity checks and create a consistent backup.
- Create a new empty database or restore a backup **to a new destination file**.
- Select an existing database and save its path for the next launch.

**Changing the configured database path takes effect only after restarting the application.** Changing the path does not move existing data. The application validates a selected database before accepting it, and it does not silently create a replacement if the configured database is missing.

The runtime must have permission to write `App.config` if users need to change the path through the UI.

### Data safety

- Keep a backup of the SQLite database before deployments or bulk imports.
- An application update should **preserve the deployed `App.config`** and the database file.
- SQLite backups use SQLite's backup API rather than copying a potentially live WAL database file.
- The application is a **local, single-user-oriented desktop application**, not a multi-user database server. Do not assume concurrent editing over a network share or a OneDrive/SharePoint-synchronized database is supported.
- The starter database (`Suron.ProjectTracker/Assets/starter.db`) is seed data, **not** the runtime database to overwrite during updates.

## Importing the original workbook

The Excel import reads the Hebrew worksheets:

- `פרטי עבודות` — project data.
- `משימות שוטפות` — task data.

Project and task records are matched using their existing `W-` and `T-` codes. Matching records may be updated, so the application requests confirmation before replacing existing edits. An import with task references to unknown projects is rolled back.

The included starter database was originally seeded with **10 real projects** from the source workbook (2 active, 8 inactive), 2 historical notes, and no real tasks. Workbook placeholder rows were excluded.

## Tracking rules

Project follow-up status is calculated from activity, completion status, and the follow-up date:

| Condition | Status |
| --- | --- |
| Inactive project | `לא פעיל` |
| Completed project | `נסגר` |
| Missing follow-up date | `חסר תאריך מעקב` |
| Follow-up date passed | `באיחור` |
| Follow-up due today | `היום` |
| Follow-up due in 1–3 days | `בקרוב` |
| Later follow-up | `תקין` |

Delivery status is calculated **separately** from follow-up status. A project can have a missing follow-up date while its delivery date is overdue.

Task workflow statuses are:

`התחלה` → `בטיפול` → `בעבודה` → `סיום`

Legacy task statuses are normalized when read or subsequently saved. Completed tasks are excluded from overdue task counts.

## Reports and calendar integration

### PDF reports

Select **הפק דוח PDF** in Project Details to generate an A4, right-to-left PDF. Reports contain the project's current form values, linked tasks, notes, history, and calculated statuses.

- The report includes **unsaved form edits** but exporting does **not** save them to SQLite.
- Long update histories can span multiple PDF pages.
- Rendering uses local WebView2 facilities; project report content is not intentionally submitted to an external reporting service.

### Outlook events

Use the calendar actions beside the project's delivery or follow-up dates to prepare an Outlook event. The event is a **draft**; it is only added to the calendar after the user completes the action in Outlook. Available methods depend on the Outlook version and account configuration.

## Diagnostics

Diagnostic logs are written as **JSON Lines (`.jsonl`)** independently of the SQLite `ActivityLog` table.

Default log directory:

```text
%LOCALAPPDATA%\Suron\ProjectTracker\Logs
```

If that directory is unavailable, the logger attempts a fallback under `%TEMP%` and then .NET Trace output. Logs include timestamps, severity, operation/session identifiers, durations, and exception details. Log files rotate at approximately 5 MB with best-effort retention of 30 days.

To inspect the latest log in PowerShell:

```powershell
$logDir = Join-Path $env:LOCALAPPDATA 'Suron\ProjectTracker\Logs'
Get-ChildItem $logDir -Filter 'tracker-*.jsonl' |
    Sort-Object LastWriteTimeUtc -Descending |
    Select-Object -First 1 |
    Get-Content -Encoding UTF8 |
    ForEach-Object { $_ | ConvertFrom-Json } |
    Select-Object timestampUtc, sequence, level, operation, message, exception
```

Logs may contain user identities, paths, record IDs, and exception messages. Handle them as internal diagnostic data.

## Testing

The repository includes lightweight offline verification scripts under `tests/`, alongside dedicated .NET test projects.

### Offline regression checks

From the repository root, with Python available:

```powershell
python .\tests\verify_project.py
python .\tests\verify_database_settings.py
python .\tests\verify_project_file_links.py
python .\tests\verify_project_file_drop.py
python .\tests\verify_contact_management.py
python .\tests\verify_project_hierarchy.py
python .\tests\verify_master_gantt.py
python .\tests\verify_project_report.py
python .\tests\verify_task_management.py
python .\tests\verify_logging.py
```

These checks cover source/XAML wiring and selected SQLite behavior. They **do not substitute for compiling and interacting with the WPF application on Windows**.

### .NET tests

For checkouts containing the separate MSTest project (`tests/Suron.ProjectTracker.Tests/`), run:

```powershell
dotnet test .\tests\Suron.ProjectTracker.Tests\Suron.ProjectTracker.Tests.csproj --configuration Debug
```

This covers file-link handling, tracking rules, contact rules, and repository workflows. It can also be run from **Visual Studio → Test → Test Explorer**.

The repository also contains standalone .NET verification projects for report generation, database management, and the delivery Gantt. For example:

```powershell
dotnet run --project .\tests\ProjectReport.Tests\ProjectReport.Tests.csproj
dotnet run --project .\tests\DatabaseManagement.Tests\DatabaseManagement.Tests.csproj
dotnet run --project .\tests\DeliveryGantt.Tests\DeliveryGantt.Tests.csproj
```

**Validation boundary:** Static checks and source inspection do not prove Windows build, native icon rendering, drag-and-drop interaction, or PDF printing. Run the .NET test suites and perform UI acceptance checks on a Windows development machine.

## Repository layout

```text
.
├── README.md
├── build.ps1
├── Suron.ProjectTracker/
│   ├── Suron.ProjectTracker.sln
│   ├── Suron.ProjectTracker.csproj
│   ├── App.xaml / App.xaml.cs
│   ├── App.config
│   ├── Assets/                  # Starter database and application image
│   ├── Data/                    # SQLite repository, contacts, database management
│   ├── Infrastructure/          # Configuration, logging, file path validation, MVVM primitives
│   ├── Models/                  # Project, task, contact, and Gantt records/rules
│   ├── Reports/                 # PDF templates and rendering logic
│   ├── Services/                # Outlook and calendar integration
│   ├── ViewModels/              # Dashboard, contacts, Gantt, settings, calendar
│   └── Views/                   # WPF windows and user controls
└── tests/
    ├── verify_*.py             # Offline regression checks
    ├── ProjectReport.Tests/
    ├── DatabaseManagement.Tests/
    ├── DeliveryGantt.Tests/
    └── Suron.ProjectTracker.Tests/  # MSTest suite, when merged into the checkout
```

## Current scope

Tsur Project Tracker is intended for Windows desktop project tracking with a local SQLite database. Linked files are **references**, not managed attachments or uploads. Calculated delivery deadlines are **not** the same as item-level shipment or partial-delivery accounting.
