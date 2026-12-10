# Bakery external link fix — 2026-12-10

Input inspected (not included in deliverable): `Bakery_01_Inventory.xlsx`.

The workbook uses Excel 2021 `xxl21:alternateUrls` metadata:

- `externalLink1.xml`: primary `rId1`, `absoluteUrl rId2`, `relativeUrl rId3`.
- `externalLink2.xml`: primary `rId1`, `absoluteUrl rId2`.

All are externalLinkPath relationship targets. The original code refused any package with more than one relationship per externalLink part, so both targets were marked unsupported. The mapped `U:` path was not validated unless network validation was explicitly enabled, so it appeared unresolved rather than missing.

This revision recognizes only local alternate paths that resolve to the same workbook as the primary target. Unknown relationships and unrelated/cloud metadata remain save-blocking. A staged replacement updates the primary and all recognized alternates together; relative alternates are recalculated for Save As. The UI no longer substitutes `Unsupported` for the actual file-accessibility status, and a metadata warning no longer replaces a missing-file notice.

### Verification scope

- The supplied OOXML was inspected directly using ZIP/XML readers; two relationship mappings were confirmed.
- XML/XAML parsing and archive integrity verified.
- Added Windows-only C# integration tests for recognized alternate targets and unmapped relationships.
- Windows C# build, runtime tests and Excel open/recalc verification remain outstanding because the environment does not provide the .NET SDK or Microsoft Excel.

### Operational note

To check mapped drives (`U:`), turn on **Validate network paths** and revalidate. If the drive cannot be accessed, the correct status may be `Inaccessible` rather than `Missing`. Do not infer that the referenced workbook is gone solely from a failed remote-drive probe.
