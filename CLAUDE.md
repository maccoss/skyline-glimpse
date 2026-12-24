# Skyline Glimpse - working rules

A Skyline External Tool (.NET 10, WPF, ScottPlot 5) for browsing raw data with document-aware peptide
signal assignment. See README.md for the feature list and layout.

## Rules

- **Reader seam.** Only `src/Glimpse.Pwiz` may reference pwiz types. Everything else uses
  `Glimpse.Core.Data.IMsDataSource` / `SpectrumData` / `ScanHeader`. This keeps the future switch to
  Skyline's own installed readers (`GlimpseReaders=Skyline` in `Pwiz.props`) to one project.
- **Skyline connection** (`Glimpse.Skyline.SkylineConnection`): derive the JSON pipe name from
  `$(SkylineConnection)` with `JsonToolConstants.GetJsonPipeName`, open a NEW pipe per call, set
  `PipeTransmissionMode.Message`. Breaking any of the three gives "0x00 is invalid start of value".
  The JSON API has no push events: follow the Skyline selection by polling.
- **A Skyline release has no JSON-RPC interface (only Skyline-daily does, so far) but still launches
  Glimpse with `args[0]`**, listening only on the legacy pipe - and a connect to a missing pipe times out
  exactly like one to a busy pipe. `JsonRpcAvailability.Probe` tells them apart from the pipe list before the
  busy-retry loop, and `SkylineHost.Launching` reads the parent process for the message (the legacy protocol
  is BinaryFormatter, gone from .NET 9+). Gate on the pipe, never on a version number.
- **Reports.** Never select the ProteinLocator/PeptideLocator/PrecursorLocator columns: they cost Skyline about
  0.5 ms a row (36 s on a 69,000-precursor document). Build locators with `SkylineLocators` from the name
  columns. Export reports as `.parquet` (3.5 s against 12 s for CSV) and read them with
  `SkylineDocumentLoader.ReadReport`, which falls back to CSV for an older Skyline.
  A closed .sky (Open document...) is read by `SkyFileLoader` driving the installed Skyline headlessly; its
  `.skyr` property paths must give the same column names as `DocumentModelBuilder`'s JSON report columns.
- **Live report column names depend on Skyline's UI mode**, and a name the mode does not use is refused with
  "Unknown column" (Skyline's `ColumnResolver` indexes captions in the main window's mode and skips hidden
  columns). The list is `ProteinName` only in proteomic mode, `MoleculeListName` otherwise; `MoleculeName` is
  hidden in proteomic mode; small molecule mode hides `ProteinAccession`, `ProteinGene` and every peptide
  sequence column. Skyline switches itself to mixed mode when it opens a document with both peptides and
  molecules, which is how `ProteinName` once broke every mixed document. Never add a live report column
  without checking it in all three modes: build the list with `DocumentModelBuilder.TransitionColumnsFor` /
  `PeakColumnsFor` and export through `SkylineDocumentLoader.ExportInMode`, which asks `GetUiMode` per report
  and retries once in the other naming when a column is refused. The mode can change between the transition and
  peak reports, which then name a target differently, so a peak whose names find nothing is matched by list,
  charge, label and precursor m/z (`ReadPeaks`' fallback; a shared m/z matches nothing). Keep `PrecursorMz` in
  the peak report wherever names can disagree, and in the `.skyr` (`Mz`).
- **Culture.** Never set `InvariantGlobalization=true` (WPF and the Thermo SDK need real cultures).
  Pass `CultureInfo.InvariantCulture` explicitly whenever parsing or formatting data, and request
  reports with culture `"invariant"`.
- **Units.** Retention times are minutes, injection times milliseconds. Ion counts are
  `intensity * injectionTimeMs / 1000 / α` (Skyline's `LcPeakIonMetrics` convention, divided by the α of
  the scan's analyzer from `IonCalibration` when the instrument has one, else not divided). Convert with
  `IntensityConversion.Convert(value, header, units, calibration)`, never by hand. A scan without an
  injection time has no ion count (NaN), never a guessed one.
- **One pass.** Anything that needs every spectrum's peaks is an `IScanObserver` riding on
  `ScanIndexBuilder.Build`, not a second walk over the file.
- **Vendored code.** `external/SkylineTool/*` is copied verbatim from pwiz; re-copy, don't edit.
  Code ported from Skyline-PRISM keeps a comment naming its origin.
- Packaging: `pwsh build/package-and-verify.ps1`. Close a running Glimpse before reinstalling the zip.
  `tool-inf/docs/index.html` is the Tool Store's Documentation page (skyline.ms republishes `tool-inf/docs/` on
  every upload); `verify-tool.ps1` fails when a file it refers to is not in the zip.

## Releases

Skyline-PRISM's scheme: CalVer `YY.feature.patch` (`26.1.0`), bumped only at release time, tag `v{version}`.
Notes follow `release-notes/README.md`: append to `RELEASE_NOTES_next.md` as changes land.

1. Rename `RELEASE_NOTES_next.md` to `RELEASE_NOTES_v{version}.md`, fix its heading, drop empty sections,
   start a fresh `RELEASE_NOTES_next.md`.
2. Set the version in BOTH `Directory.Build.props` `<Version>` and `src/Glimpse.App/tool-inf/info.properties`
   `Version =`. `VersionTests` and `package-and-verify.ps1` fail when they differ.
3. `pwsh build/package-and-verify.ps1` (tests, zip, launch check). This runs the raw-file tests, which CI skips.
4. Commit, squash-merge, tag `v{version}` and push the tag. `release.yml` checks the version against the tag,
   tests, packages and launch-verifies the zip, and publishes the GitHub Release with
   `RELEASE_NOTES_v{version}.md` as its body.

## Testing

- Every change to logic comes with a test that fails without the change. Run `dotnet test Glimpse.sln`.
- Coverage: `pwsh build/coverage.ps1` (Glimpse-owned code, vendored client excluded). Keep every project the
  tests reference (all but App) above 90% of lines; CI fails below that.
- **Coverage is not enough.** `pwsh build/mutation.ps1` runs Stryker.NET, which plants small bugs and
  reports any no test caught. Run it on the projects you touched before calling a change done, read the
  survivors in `build/mutation/<project>/reports/mutation-report.html` (`<project>` lower case without
  `Glimpse.`, e.g. `core`), and either add a test that
  kills each meaningful survivor or note why it is equivalent (cannot change behavior).
- Assert literal expected values, never the code's own constants (comparing an array with itself
  proves nothing - mutation testing found exactly that once).
- CI (`.github/workflows/ci.yml`) pins pwiz (ProteoWizard master) in `.github/actions/checkout-pwiz`. Bump that
  commit deliberately, to the one you tested against locally, and `PwizCommit` in `TestData.cs` with it.
- The Hardklor port (`src/Glimpse.Features/Hardklor`) must keep `HardklorTests.DecidesExactlyAsHardklorExe`
  passing: with Hardklor's own isotope spacing it finds exactly Hardklor.exe's envelopes. Differences from
  Hardklor.exe belong in the isotope model (`PwizEnvelopeModel`), never in the algorithm.
- Test doubles live in `tests/Glimpse.Tests/Fakes.cs` (in-memory run, documents, library) and
  `SkylineConnectionTests.cs` (`FakeSkylineServer`, which speaks Skyline's real pipe protocol).

## Test data

- `tests/Glimpse.Tests/TestData.cs` finds every instrument file: the local pwiz checkout, else the cache
  (`%LOCALAPPDATA%\SkylineGlimpse\test-data`, or `GLIMPSE_TEST_DATA`), else a download checked against a
  recorded size and SHA-256. pwiz's small Thermo files come from GitHub at the pinned commit; larger runs
  from Panorama (`MacCoss/DIA-Search-Test-Data`) through curl and the user's netrc. Never read, print or
  store the netrc or a key: curl `-n` reads it.
- A test that downloads from Panorama carries `[Trait("Category", TestData.PanoramaData)]`, returns early
  when the file is unavailable, and is filtered out in CI (no credentials there).
- `GLIMPSE_BIG_RAW` (+ optional `GLIMPSE_BIG_RAW_MAX`) times a pass over a real run.
- `GLIMPSE_GLYCO_RAW` (+ optional `GLIMPSE_GLYCO_ALL=1`) runs `OxoniumDecoyScanTests`: glyco regions with
  GlyCounter's oxonium ions against decoy sets shifted -5, -3, +3 and +5 Da. Judge any change to the glyco rule
  with it: on the HeLa Stellar and SEA-AD Astral runs (no enrichment) the real ions do no better than the decoys.
- `GLIMPSE_TEST_SKY` reads a real .sky with the installed Skyline (`SkyFileLoader`, the Open document path).
