# Design and implementation plan

Goal: inspect outgoing workbook links and retarget them without formula substitution or Excel automation. The user selects a workbook, reviews references and groups, stages changes, reviews a destination-aware save plan and explicitly commits it. The source is never modified during analysis.

Approaches considered: Excel COM (native fidelity but requires Office, can trigger Excel behaviors); full spreadsheet library (unnecessary workbook round-trip and license considerations); narrowly scoped OPC ZIP/XML edits (chosen, because indexed formulas stay intact and untouched package parts can be compared byte-for-byte). Conservative refusal is preferable to speculative changes.

Implementation sequence and verification targets:
1. Core records and PathResolver: test relative, absolute, UNC, URI and folder boundary resolution.
2. PackageReader and FormulaScanner: test workbook relationship order (not file number), multiple references, string literals, names, shared formula coverage, missing relationship and unsupported cloud metadata.
3. Validator: test missing file versus existing file with missing sheet and A1 bounds.
4. SavePlanner and WorkbookSaver: test relocation, batch retarget, unchanged formulas and opaque VBA bytes, fingerprint conflict and refusal of ambiguous links; stage on destination volume and verify before replacement.
5. MVVM: grouped/searchable grid, independent file/reference states, replacement preview, status/cancel and confirmation. Shared WPF theme with neutral surfaces and explicit textual state. Manual Windows layout/keyboard and real Excel interoperability tests in README.

Choices made: English desktop UI; no third-party dependencies; UNC probes only after an explicit opt-in, URLs never fetched; rebase relative links to absolute file URIs on relocation rather than invent Excel-specific relative encodings. Unsupported/malformed external link metadata is read-only. No automatic recalculation or macro execution.
