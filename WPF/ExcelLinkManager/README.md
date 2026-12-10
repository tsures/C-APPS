# Excel Link Manager

Windows desktop application in C# / WPF / .NET 9, using MVVM. It inventories **outgoing workbook data links** in a selected workbook, stages replacement file/folder mappings and saves a verified copy or replaces the original only after explicit confirmation.

## Build and run

Requirements: Windows, .NET 9 SDK, or Visual Studio 2022 17.12+ with the .NET desktop development workload and .NET 9 SDK installed. Excel is not needed to analyze, edit or save. It is needed for the manual Excel interoperability tests below. No third-party NuGet packages or commercial Excel library licenses are required. The implementation uses the .NET framework libraries `System.IO.Compression`, `System.Xml.Linq`, `System.Security.Cryptography` and WPF. Microsoft .NET/WPF are open-source components (MIT); the application does not automate or redistribute Office.

**Lifecycle:** .NET 9 reached end of support in November 2026. It is used here because it was expressly requested. It is not a supported security baseline for a new production deployment as of December 2026. The projects can be retargeted to a supported .NET version after testing.

From an extracted solution directory in PowerShell:

```powershell
.\Build.ps1
.\Run-Tests.ps1
.\Run.ps1
```

Or directly:

```powershell
dotnet build .\ExcelLinkManager.sln -c Release
dotnet run --project .\tests\ExcelLinkManager.Tests\ExcelLinkManager.Tests.csproj -c Release
dotnet run --project .\src\ExcelLinkManager.Wpf\ExcelLinkManager.Wpf.csproj -c Release
```

In Visual Studio: open `ExcelLinkManager.sln`, set `ExcelLinkManager.Wpf` as the startup project and press F5. A successful build produces `src/ExcelLinkManager.Wpf/bin/Release/net9.0-windows/ExcelLinkManager.exe`. To publish a standalone Windows x64 folder with the runtime included (restore access required):

```powershell
dotnet publish .\src\ExcelLinkManager.Wpf\ExcelLinkManager.Wpf.csproj -c Release -r win-x64 --self-contained true -o .\publish
```

No EXE is supplied in this archive; source and build scripts are supplied. The authoring environment was Linux without a .NET SDK and could not fetch one, so a compiled build, execution of the included C# regression harness, visual WPF inspection, and Office interoperability were not verified here. Run the checks below before deploying or using with production workbooks.

## Operation

1. **Open workbook**: select `.xlsx` or `.xlsm` at its original location. Initial validation checks readable local targets; optionally enable trusted network validation. The selected source is opened read-only and fingerprinted. If Excel already holds a conflicting write lock, close it first.
2. Review the reference inventory. Each indexed external link definition has a record even if no formula references it. A cell with several external references can have several rows. Counts are records, not unique cells. Workbook groups combine the same resolved local target (case-insensitive) or exactly matching URL. Select a group or a grid row; search and status filters work together. Horizontal scrolling exposes all columns. Column headers sort. Selected reference details are copyable; coverage notes show limitations and save blockers.
3. **Replace selected workbook** stages a replacement selected from a file picker across every link definition in that group. Original paths remain visible, as do proposed target paths and separate file/reference validation. The selected replacement does not modify the source. **Replace folder path** maps effective targets under an old folder to a new folder, preserving relative subfolders and filenames; an old folder may be missing. Path segment boundaries are enforced. Repeated folder mappings operate on the currently staged paths. **Discard pending** clears the draft.
4. **Save** previews replacing the original; **Save As** chooses a destination while retaining the original extension and previews the exact stored targets (including automatic relocation changes) and current target checks. Review all rows and acknowledge the preview. Missing or unverified targets are permitted with this explicit acknowledgment, but unsupported/ambiguous metadata is blocked. Commit creates a temporary copy in the destination folder, edits and verifies only planned relationships, and then performs an atomic file move/replace where supported. An overwrite creates a uniquely named workbook backup beside the destination. It never silently falls back to delete-and-copy. After a successful save the app reloads the new location; a failed/canceled reload is reported separately from the successful commit.
5. **Cancel operation** requests cooperative cancellation during analysis, validation and staging. The UI remains responsive while these IO operations run on a worker. Windows filesystem calls on unavailable network shares can block until the OS returns; a cancellation request cannot interrupt a synchronous filesystem call or a final atomic commit already in progress. Closing during work requests cancellation and leaves the window open. Unsaved drafts prompt before closing or opening another workbook.

## Support matrix

| Item | Analysis | Update / relocation |
|---|---|---|
| Transitional, unencrypted `.xlsx` | Supported | Supported for standard indexed relationships |
| Transitional, unencrypted `.xlsm` | Supported | Same extension; opaque VBA project and unrelated entries preserved |
| `.xls`, `.xlsb`, templates, add-ins as selected source | Rejected | Not supported |
| Strict OOXML, encrypted/IRM-protected or malformed source | Rejected or explicitly blocked | Not supported |
| Normal indexed cell formulas, names, shared/array formula master, known formula nodes | Workbook index, sheet and A1/name token where available | Relationship changed once; formula bytes not rewritten |
| Shared formula follower / array spill | Shared followers listed, inherited target sheet; relative target cell/spill results not inferred | Indexed relationship applies to the whole formula group |
| Standard external workbook relationship (relative, absolute, UNC, simple HTTP/S) | Stored target and resolved path; URL never fetched | Local file replacement; unchanged URLs preserved; relative links rebased to absolute file URIs on relocation |
| Recognized Excel 2021 `alternateUrls` with consistent local `absoluteUrl` / `relativeUrl` targets | All relationship IDs and paths inspected | Primary and alternate relationship targets updated together; unknown/cloud forms rejected |
| DDE, OLE, unknown indices, unrecognized/cloud alternate IDs, XLStart/library/missing-base or long-path relationship metadata | Explicit blocker | Save disabled to avoid partial or contradictory rewrites |
| Literal external workbook formulas or recognizable dynamic string-based workbook links | Explicit blocker if detected | Not rewritten |
| Other `INDIRECT` expressions | Coverage notices; no inferred external target | Not evaluated; may contain hidden dependencies |
| Digitally signed workbook / signed VBA project | Explicit blocker | Save disabled |
| Legacy/binary referenced workbook | File accessibility only | Standard relationship can be retargeted; sheet/range not inspected |
| Charts, conditional formats, data validation and table formula nodes with indexed syntax | Best-effort static detection of recognizable formula XML; location may be package part | Standard index still points to updated relationship |
| Power Query, external connections, pivot cache dependencies, external hyperlinks, VBA-generated paths, embedded objects, arbitrary extensions | Outside scope; known feature warnings or blockers when recognizable | Not rewritten; relative dependencies may break on relocation, even though package bytes are preserved |

**Not a full Excel formula parser or calculation engine.** The scanner skips quoted text, understands ordinary indexed sheet/name references and reports suspicious workbook-like tokens it cannot map. Complex reference syntax, shared/array targets, dynamic reference construction, linked objects and arbitrary Office extensions may not be attributable to an exact cell/range. The inventory is not proof that every possible external dependency was discovered. URL/SharePoint credentials are never requested. Only known local Excel 2021 alternate path metadata is rewritten; SharePoint cloud alternate URL/drive/item metadata is not edited, even when a local sync path also appears. `Found` means the file can be opened for reading, not that the workbook or a particular reference calculates correctly. Target catalog validation checks worksheet existence, simple A1 address bounds and some defined-name existence; it does not assert that cells are populated, a named formula resolves, values are correct or links have refreshed. The application does not open Excel, evaluate formulas, execute macros, or update caches. Excel may show old cached values until you deliberately update the links using trusted files. If the replacement workbook has different sheets/names or sheet ordering, Excel must verify them; the application does not rewrite sheet names or cached sheet catalogs. All discovered external definitions must be safely resolvable before editing is enabled; this conservative policy may reject a workbook with otherwise editable links.

## Architecture

```
ExcelLinkManager.sln
  src/ExcelLinkManager.Core/        # .NET 9, no UI dependencies
    Models.cs
    PathResolver.cs                # stored-target decoding, path types, folder mapping
    PackageReader.cs               # safe ZIP/XML reads, OPC relationship resolution, SHA-256
    FormulaScanner.cs              # static lexical index and target extraction
    WorkbookAnalyzer.cs            # external reference order, formula and name inventory
    LinkValidator.cs                # file readability, worksheet/name catalog, A1 bounds
    SavePlanner.cs                  # destination-aware rebase and conflict checks
    WorkbookSaver.cs                # fingerprint, staged changes, verification, atomic commit
  src/ExcelLinkManager.Wpf/         # WPF presentation layer
    Views/                         # main window, folder mapping and save preview
    ViewModels/                    # MVVM commands, filters, records and pending state
    Services/                      # dialog abstraction and WPF implementation
    Infrastructure/                # cached commands and notification base
    Themes/                        # reusable styles
  tests/ExcelLinkManager.Tests/     # dependency-free executable regression harness
  docs/DESIGN.md                   # technical design and verification plan
```

### Link detection and storage

In transitional SpreadsheetML, the order of `workbook.xml`'s `externalReferences` identifies the one-based workbook index. The application follows each relationship ID through the package to the actual external link part and its own relationships. It never assumes `[1]` means `externalLink1.xml`. A formula such as `SUM('[1]Data'!$A$1:$A$20)` can be left byte-for-byte unchanged when its external path relationship changes. A defined name with `[1]` shares that same relationship. `Stored path` shows the XML attribute value exactly as parsed (XML entity escapes are decoded); `Resolved location` shows the intended file relative to the selected workbook's original directory, not relative to the ZIP part. A single-leading-slash root-relative file path is resolved against the original volume/share root. Relative targets are decoded as URI references once, and nonstandard drive-relative/device/URI paths are refused. No attempt is made to reconstruct the previous location of a file already moved before analysis.

### Save safety

Unmodified relative paths remain unchanged for same-folder saves. For relocation, the original absolute target is captured and stored as a percent-encoded `file:///C:/...` or `file://server/share/...` URI. Replacement paths are written the same way. Absolute paths/URLs with no explicit replacement remain byte-equivalent at the relationship-attribute level. Grouped replacements update all corresponding indexed relationship definitions, including consistent local Excel 2021 alternate path relationships. Relative alternate URLs are rewritten relative to the saved workbook location; formula strings are not edited. Source content is hashed at analysis and rechecked before staging. The saver checks destination existence, length and last-write time at preview and commit. It compares the ZIP entry sets, hashes **every untouched entry's uncompressed bytes**, and compares changed relationship XML against exactly the expected attribute changes before publishing. This preserves worksheets, styles, VBA bytes, caches and unrelated workbook XML, but is not a claim of semantic preservation for unrecognized dependencies. ZIP compression and metadata may differ; it is not a byte-identical whole-file round trip. Workbook signatures are refused. The final filesystem commit is atomic on filesystems implementing `File.Replace`/`File.Move`; the ordinary path/metadata checks do not eliminate a hostile concurrent rename/alias race, and mapped-drive/UNC aliases, junctions and symlinks are not unified. Use an exclusive, trusted working directory; do not edit the same workbook concurrently. Temporary copies are removed on normal failures, but OS/process termination or permissions can leave a staging file. Backups remain for recovery.

### Security and operational notes

Use trusted workbooks, especially when enabling network probes; Windows SMB access can present your Windows credentials to a remote server. Network probes are opt-in for discovered UNC/mapped/unknown drives. A mapped drive such as `U:` will display **Not verified**, not **Missing**, until network validation is enabled; link editability is displayed separately from file status. The program does not fetch URL targets or trigger Excel external refresh. XML DTD processing is prohibited, XML parts over 256 MiB are rejected, and duplicate/case-conflicting ZIP entries are rejected. Large files can require considerable RAM and time because ZIP update and integrity checks are conservative; this is not an unbounded streaming spreadsheet parser. Workbooks with macros are treated as opaque packages, never executed. No application log with file contents is persisted.

## Verification

The executable integration harness constructs small synthetic OPC packages, executes the actual analyzer/validator/planner/saver and asserts expected outcomes; it uses no mocks or test-only application behavior. The VBA fixture tests opaque byte preservation, not actual executable macro validity. Run `Run-Tests.ps1` on Windows and expect a zero exit code and `All integration checks passed.` The harness deletes temporary test files at exit. The authoring environment did not run this harness.

For real Office acceptance, make disposable copies and run these cases in Excel. Use trusted source workbooks only and respect your organization's external content policy.

| Case | Setup and action | Expected |
|---|---|---|
| Relative link | `C:\LinkTest\Reports\Report.xlsx` refers to `C:\LinkTest\Data\Input.xlsx` with Data!A1 and Data!B2. Close Excel; analyze original. | Same target group, two or more reference records, stored relative target where Excel used relative storage, resolved `C:\LinkTest\Data\Input.xlsx`. |
| Absolute link | Create a source workbook on a different drive or UNC share and link to it from Report.xlsx. | Absolute/UNC path identified (depending on Excel's stored metadata); no relocation rewrite if unchanged. |
| Multiple refs / names | In a source workbook use several formulas, e.g. `='[Input.xlsx]Data'!$A$1`, and a workbook defined name referring to the same file. | Same group; every detectable reference remains indexed to the same definition after replacement. |
| Missing target | Rename Input.xlsx to InputMoved.xlsx after closing Excel, then analyze Report.xlsx. | File status Missing or Inaccessible (depending on drive/OS), no claim about sheet/range. Browse to replacement, review proposed file and reference statuses. |
| Missing worksheet | Choose a readable replacement with no Data worksheet. | File Found; separate Missing worksheet message. Preview requires explicit acknowledgment. |
| Batch folder | Move two linked files and nested subfolders from Data to NewData; type old folder and choose new folder. | Every matching group staged; nested paths preserved; sibling `Data2` not affected. |
| Discard | Stage replacements, discard, compare source file hash with `Get-FileHash`. | Original hash unchanged. Pending count returns to zero. |
| Save As | Save Report.xlsx in `C:\LinkTest\Relocated\Report.xlsx` while leaving original target files in place. | Original preserved; preview converts relative stored links to absolute file URIs; reopening the copy with this app resolves the same intended targets. |
| Verify Excel | Open the output in Excel; use Data > Workbook Links (or Edit Links), verify exact paths, allow updates only for trusted sources, inspect results and names. | No repair prompt; expected reference values and paths after actual Excel refresh. If Excel reports a problem, retain source/backup and do not deploy. |
| Macro workbook | Repeat with real unsigned `.xlsm` that contains a harmless test macro and formatting. | Extension and VBA content preserved; workbook opens normally and the harmless macro works when authorized. |
| Locked / concurrent edit | Open the analyzed source for conflicting write access or change it in another process before save. | Clear failure or stale-fingerprint refusal, no overwrite. |
| Unsupported link | Test cloud alternate link metadata or signed workbook. | Coverage blockers and disabled save; original unchanged. |
| Cancellation and UI | Analyze a large workbook, request cancel; test keyboard navigation, search, resize, horizontal grid scrolling and dialog preview. | Responsive UI while IO runs, cooperative cancellation, clear status and no unintended changes. |

## References used for implementation

- Microsoft Support: [Description of workbook link management and storage in Excel](https://support.microsoft.com/en-gb/excel/description-of-workbook-link-management-and-storage-in-excel)
- Microsoft Open Specifications: [SpreadsheetML formula grammar](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-xlsx/3d025add-118d-4413-9856-ab65712ec1b0)
- Microsoft Open Specifications: [ExternalBook alternate URLs](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-xlsx/cd7a81dc-3673-4acb-aefb-c7f02ffd9a88)
- Microsoft Learn: [WPF common dialogs](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/windows/how-to-open-common-system-dialog-box)
- Microsoft Lifecycle: [.NET support dates](https://learn.microsoft.com/lifecycle/products/microsoft-net-and-net-core)
