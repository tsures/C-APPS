# TzurProjectTracker: Automated test suite

## What is included

This is an additive MSTest project, compiled against the real application.
It targets **.NET 8 Windows / WPF**, matching the application's existing target.

- `ProjectFileTargetTests`: path/URL validation; invalid and dangerous input; no filesystem access.
- `ProjectFilePresentationTests`: file-name display (local/UNC/HTTP paths); empty values.
- `ProjectFilesViewMarkupTests`: grid binding to file name, tooltip, icon and existing actions (XAML-level checks only).
- `ProjectFileLinkRepositoryTests`: link CRUD, project scoping, audit, and no-copy/no-delete behavior.
- `TrackingRulesTests`: project follow-up, delivery-date and task-deadline logic.
- `ContactRulesTests`: contact validation.
- `ProjectRepositoryWorkflowTests`: projects, tasks, hierarchy, contact assignments, and database initialization.

**Important:** Repository tests create a unique SQLite database under `%TEMP%\SuronProjectTrackerTests\` and delete it after each test. They do not open the application's configured database, and do not modify the source files in the repository.

## Install in an existing checkout

1. Back up or commit your current application changes.
2. Extract the ZIP **into the TzurProjectTracker root directory**, preserving relative paths. Confirm that the two existing files are at `Suron.ProjectTracker/Suron.ProjectTracker.sln` and `Suron.ProjectTracker/Suron.ProjectTracker.csproj`. The ZIP changes these two project metadata files and adds `tests/Suron.ProjectTracker.Tests`.
3. Open `Suron.ProjectTracker/Suron.ProjectTracker.sln` in **Visual Studio 2022** (latest servicing release; .NET desktop development workload and .NET 8 SDK required).
4. Run **Build > Rebuild Solution**. The first build will restore MSTest dependencies from NuGet.
5. Open **Test > Test Explorer** and select **Run All Tests**. To debug an individual test, right-click it and choose **Debug**.

## Command line (Windows PowerShell)

From the root directory containing `Suron.ProjectTracker` and `tests`:

```powershell
dotnet restore .\Suron.ProjectTracker\Suron.ProjectTracker.sln
dotnet test .\Suron.ProjectTracker\Suron.ProjectTracker.sln --no-restore --configuration Debug
```

Run only file-reference tests:

```powershell
dotnet test .\tests\Suron.ProjectTracker.Tests\Suron.ProjectTracker.Tests.csproj --filter "FullyQualifiedName~ProjectFile" --configuration Debug
```

Run one test by its method name:

```powershell
dotnet test .\tests\Suron.ProjectTracker.Tests\Suron.ProjectTracker.Tests.csproj --filter "Name~DeleteLink_DoesNotDeleteOrModifyOriginalFile" --configuration Debug
```

Save a .trx report:

```powershell
dotnet test .\tests\Suron.ProjectTracker.Tests\Suron.ProjectTracker.Tests.csproj --logger "trx;LogFileName=TzurProjectTracker.trx" --results-directory .\TestResults
```

To list discovered tests without running them:

```powershell
dotnet test .\tests\Suron.ProjectTracker.Tests\Suron.ProjectTracker.Tests.csproj --list-tests
```

## Understanding the results

- **Passed**: the tested behavior matched the current code's expected outcome.
- **Failed**: expand the test result in Test Explorer, read the assertion/error, and navigate to the method using the stack trace.
- **Not Run / no tests discovered**: check that the .NET 8 SDK and the testing NuGet packages restored successfully; rebuild the test project; verify its `IsTestProject` property.

The project's older standalone `tests/*.py` and `tests/*/Program.cs` checks remain unchanged. They are separate from this Test Explorer suite. MSTest does **not** simulate Explorer dragging, WPF hover tooltips, or native Shell icons. Those need a short manual check in the running application:

1. Open an existing project and go to the Files tab.
2. Drag two files from File Explorer into the drop zone.
3. Check that both file names and icons appear, and the tooltips show their full original paths.
4. Remove one link and verify that its source file still exists and is unchanged.
5. Reopen the project and check that the references were persisted.

## Boundaries

- No migrations, new storage tables, or test-only runtime logic were added.
- The application stays a WPF desktop app targeting .NET 8.
- The two application project metadata files were updated only to register the test project and allow the test assembly access to existing `internal` APIs.
- Tests must run on **Windows** because they reference the WPF application assembly.
- Code was statically checked in the generation environment, but **the MSTest suite has not been executed** here because a Windows .NET test runtime/SDK is unavailable.
