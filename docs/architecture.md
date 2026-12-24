# Architecture

How Glimpse's code is put together, for a developer joining the project: the projects and what each may
reference, how a document and a data file flow through them, which threads do what, and how the tests and
the release are built. What Glimpse shows is in the [README](../README.md); the working rules are in
[CLAUDE.md](../CLAUDE.md).

Other pages cover the parts this one only points at:

| Page | What it covers |
|---|---|
| [methods.md](methods.md) | How signal is assigned to document peptides, and the units math |
| [feature-finding.md](feature-finding.md) | Hardklor, Kronik, the charge-state summary and the MS/MS flags |
| [parameters.md](parameters.md) | Every setting and its default |
| [skyline-tool.md](skyline-tool.md) | The tool as a user sees it, and how it talks to Skyline |
| [file-formats.md](file-formats.md) | Every file Glimpse reads or writes, with its schema |

Line references (`ScanIndexBuilder.cs:117`) are to the code as of v26.3.0.

---

## 1. Projects

Eight Glimpse projects in `Glimpse.sln`, plus four vendored Skyline files and the pwiz checkout (its projects
are built through `Glimpse.Pwiz`'s references, not listed in the solution).

```mermaid
flowchart BT
    Core["Glimpse.Core<br/>net10.0, no packages"]
    Features["Glimpse.Features<br/>net10.0, Parquet.Net"]
    Library["Glimpse.Library<br/>net10.0, Microsoft.Data.Sqlite"]
    Plotting["Glimpse.Plotting<br/>net10.0, ScottPlot"]
    Pwiz["Glimpse.Pwiz<br/>net10.0"]
    Skyline["Glimpse.Skyline<br/>net10.0-windows, Parquet.Net"]
    App["Glimpse.App (SkylineGlimpse.exe)<br/>net10.0-windows10.0.19041.0, ScottPlot.WPF"]
    Tests["Glimpse.Tests<br/>net10.0-windows, xUnit"]
    PwizCheckout["pwiz checkout (master)<br/>msdata, vendor_readers/Thermo"]
    Vendored["external/SkylineTool<br/>4 files, link-compiled"]

    Features --> Core
    Library --> Core
    Plotting --> Core
    Skyline --> Core
    Pwiz --> Core
    Pwiz --> Features
    Pwiz --> PwizCheckout
    Skyline -.-> Vendored
    App --> Core
    App --> Features
    App --> Library
    App --> Plotting
    App --> Pwiz
    App --> Skyline
    Tests --> Core
    Tests --> Features
    Tests --> Library
    Tests --> Plotting
    Tests --> Pwiz
    Tests --> Skyline
```

An arrow is a `ProjectReference`; the dashed one is `<Compile Include ... Link=...>`. Package versions are in
each `.csproj`: Parquet.Net 6.1.0, Microsoft.Data.Sqlite 10.0.11, ScottPlot and ScottPlot.WPF 5.1.59, xunit
2.9.3, xunit.runner.visualstudio 3.1.4, Microsoft.NET.Test.Sdk 17.14.1, coverlet.collector 6.0.4. Every
project gives `Glimpse.Tests` its internals (`InternalsVisibleTo`).

| Project | Owns | Must not reference |
|---|---|---|
| `src/Glimpse.Core` | The reader seam's types (`IMsDataSource`, `SpectrumData`, `ScanHeader`), the scan pass (`ScanIndexBuilder`, `IScanObserver`, `ScanIndex`), the document model and its builder, chemistry and tolerances, peptide assignment (`DocumentSignalObserver`, `SpectrumAnnotator`, `SpectrumCandidates`), chromatograms and XICs, heatmaps, ion calibration and unit conversion, the MS/MS peaks kept, the log roll-over | Anything. No UI, no pwiz types, no packages (`Glimpse.Core.csproj`) |
| `src/Glimpse.Features` | Signal found without the document: the Hardklor port (`Hardklor/`), Kronik linking, `PeptideLikeObserver`, the `.hk` file and where it is kept (`HkFile`, `HkStore`), `ChargeStateSummary`, the MS/MS flags (`Msms/`) | pwiz. Isotope distributions come through `IEnvelopeModel`, which `Glimpse.Pwiz` implements (`Glimpse.Features.csproj` comment) |
| `src/Glimpse.Library` | `BlibLibrary`: BiblioSpec `.blib` metadata up front, peaks on demand, read-only SQLite connections without pooling | Anything but Core |
| `src/Glimpse.Plotting` | ScottPlot plottables (`StickPlottable`, `MultiTracePlottable`), `FigureStyle`, `PeptideColors`, `TraceColors`, `GlimpseSettings` (the saved settings) and `SettingsStore` (one window's settings and the file it shares with other Glimpse windows) | WPF, so tests can render and inspect plots (`Glimpse.Plotting.csproj` comment) |
| `src/Glimpse.Pwiz` | `PwizMsDataSource` (the one `IMsDataSource`), `VendorReaders` (registers the Thermo reader once), `PwizEnvelopeModel` (pwiz isotope tables with 13C at 1.084%, Monocle spacing) | Nothing is forbidden here; it is the only project allowed to touch pwiz types |
| `src/Glimpse.Skyline` | `SkylineConnection` (JSON pipe), `SkylineDocumentLoader` (live reports), `ParquetReport`, `SkyFileLoader` and `SkylineAppRunner` (closed `.sky` through the installed Skyline), `StandaloneShortcut` (Start Menu) | pwiz. It is the only project that compiles the vendored `external/SkylineTool` files. `Nullable` is off project-wide for them; Glimpse's own files there turn it on with `#nullable enable` |
| `src/Glimpse.App` | The WPF window (`MainWindow` and its partial files), `SettingsWindow`, `App` (log, unhandled-exception handlers), the `tool-inf` manifest | pwiz types. It uses `Glimpse.Pwiz`'s own classes (`PwizMsDataSource`, `PwizEnvelopeModel`), never `Pwiz.*` namespaces |
| `external/SkylineTool` | `SkylineJsonToolClient`, `IJsonToolService`, `JsonToolConstants`, `JsonToolModels`, copied verbatim from `pwiz_tools/Skyline/SkylineTool/` | Not edited. Re-copy from pwiz ([external/SkylineTool/README.md](../external/SkylineTool/README.md)) |
| `tests/Glimpse.Tests` | xUnit tests and their doubles | Nothing is forbidden. Three test files reach pwiz types directly (`AnalyzerTests`, `PwizParityTests`, `HardklorTests`). It does not reference `Glimpse.App`, so the window's code has no unit tests; `build/verify-tool.ps1` launches it instead |

The arrow from `Glimpse.Pwiz` to `Glimpse.Features` points that way on purpose. Features defines
`IEnvelopeModel`; Pwiz implements it with pwiz's isotope tables. Features never learns where the
distributions come from, and the Hardklor port stays free of pwiz.

---

## 2. The reader seam

Only `Glimpse.Pwiz` references pwiz types. Every other project reads data files through three types in
`Glimpse.Core.Data`:

- `IMsDataSource` (`IMsDataSource.cs`): `FilePath`, `SpectrumCount`, `Run`, `CanVendorCentroid`,
  `ReadSpectrum(index, centroid)`, `ReadRetentionTime(index)`. Implementations need not be thread-safe; a
  caller that reads on several threads opens several sources (`IMsDataSource.cs:8-9`).
- `SpectrumData`: one spectrum's header, its peak arrays in ascending m/z, and the descriptive details the
  Properties panel shows.
- `ScanHeader`: the fixed-size facts kept for every spectrum (index, MS level, retention time in minutes,
  injection time in ms, isolation window, scan window, analyzer, TIC and so on), small so that a 300,000-spectrum run costs
  a few tens of MB (`ScanHeader.cs:11-13`).

`PwizMsDataSource` opens `.raw` (Thermo), `.mzML`, `.mzXML`, `.mz5` and `.mzML.gz`
(`PwizMsDataSource.cs:43`). The Thermo reader is plugged into pwiz's format dispatcher by `VendorReaders`,
which adds it only if no other host in the process did (`VendorReaders.cs:17`).

### Where pwiz comes from

pwiz's .NET readers have no package feed, so Glimpse references a source checkout of ProteoWizard/pwiz master.
[`Pwiz.props`](../Pwiz.props) finds its root: `-p:PwizDir=...`, else the `PWIZ_DIR` environment variable, else a
`Pwiz.local.props` beside it (not checked in), else the sibling checkout `..\..\ProteoWizard\pwiz`. `Glimpse.Pwiz` stops the build with a clear error when there is none
(`Glimpse.Pwiz.csproj`, target `RequirePwiz`).

`GlimpseReaders` selects where the readers come from:

- `Bundled` (the default, today): `Glimpse.Pwiz` project-references pwiz's `pwiz/data/msdata` and
  `pwiz/data/vendor_readers/Thermo` projects, and the tool zip carries them.
- `Skyline` (future): once Skyline ships on .NET 10 with these readers and every vendor reader, reference the same
  assemblies `Private=false` and load them from the running Skyline's folder. This is why the seam matters:
  the switch touches one project. The `Skyline` branch is not written yet; only the `Bundled` `ItemGroup`
  exists.

### The vendor license flag

The Thermo SDK is license-gated. Without `IAgreeToVendorLicenses=true`, pwiz compiles the Thermo reader
to a stub that recognizes a `.raw` and refuses to read it. [`Directory.Build.rsp`](../Directory.Build.rsp) passes
`-p:IAgreeToVendorLicenses=true` to every build as a global property, so it reaches the pwiz projects.
It does not reach the restore that `dotnet build` and `dotnet test` run first, so CI sets the
`IAgreeToVendorLicenses` environment variable as well (`ci.yml`, `release.yml`), and a fresh checkout needs
one `dotnet restore Glimpse.sln`.

[`Directory.Build.props`](../Directory.Build.props) holds what every project shares: the version (CalVer,
`26.3.0`), `Nullable` and `ImplicitUsings` on, `LangVersion latest`, `EnableWindowsTargeting`, and the
warning not to set `InvariantGlobalization`.

---

## 3. Data flow

Two inputs meet in the scan pass: the document (from Skyline) and the data file (through the reader seam).

```mermaid
flowchart TD
    subgraph Doc["Document"]
        Live["Running Skyline<br/>JSON pipe: SkylineConnection"]
        Closed["Closed .sky<br/>SkyFileLoader + SkylineAppRunner"]
        Reports["Reports as Parquet<br/>Glimpse Files, Glimpse Transitions, Glimpse Peaks"]
        Settings["Document settings XML"]
        Builder["DocumentModelBuilder"]
        Model["DocumentModel + DocumentSettings<br/>+ BlibLibrary"]
        Live --> Reports
        Closed --> Reports
        Live --> Settings
        Closed --> Settings
        Reports --> Builder --> Model
        Settings --> Model
    end

    subgraph Pass["One pass over the data file"]
        File["Data file<br/>PwizMsDataSource, 1 to 6 copies"]
        Build["ScanIndexBuilder.Build"]
        Index["ScanIndex<br/>every ScanHeader"]
        Heat["IntensityHeatmapAccumulator<br/>MS1 and MS2 intensity maps"]
        Top["MsmsPeaksObserver<br/>MS/MS peaks near oxonium ions and losses"]
        DocObs["DocumentSignalObserver<br/>assigned signal, XICs, claims, 4 heatmap grids"]
        PL["PeptideLikeObserver<br/>Hardklor on worker threads"]
        File --> Build --> Index
        Build --> Heat
        Build --> Top
        Build --> DocObs
        Build --> PL
    end

    Model --> DocObs

    subgraph After["After the pass"]
        Kronik["Kronik linking<br/>PeptideLikeSignal"]
        Hk[".hk file<br/>HkStore save or read"]
        Msms["MsmsClassifier<br/>MsmsFlags"]
        Charge["ChargeStateSummary"]
        Xic["XicTraces, RunChromatogram"]
        Spec["One spectrum on demand<br/>SpectrumAnnotator, PeptideLikeEnvelopes"]
    end

    PL --> Kronik --> Hk
    Hk -.->|"saved search, instead of PL"| Kronik
    Top --> Msms
    Kronik --> Msms
    Kronik --> Charge
    DocObs --> Charge
    DocObs --> Xic
    Index --> Xic
    Model --> Spec
    Kronik --> Spec

    Plots["Glimpse.Plotting plottables<br/>drawn in Glimpse.App's WpfPlot controls"]
    Heat --> Plots
    Xic --> Plots
    Msms --> Plots
    Charge --> Plots
    Spec --> Plots
```

### The document

From a running Skyline, `MainWindow.LoadDocumentAsync` reads the document in three steps, each shown as it
arrives (`MainWindow.Document.cs:48`):

1. The *Glimpse Files* report: replicate, file name and path of every result file. `ResolvePaths` falls back to
   a file of the same name next to the document when Skyline's path is not on disk.
2. The *Glimpse Transitions* report (proteins, peptides, precursors, transitions), the document settings
   (`GetDocumentSettings` over the pipe, else the saved `.sky`, else Skyline's defaults), and the first
   BiblioSpec library found on disk. `DocumentModelBuilder.Build` turns the report into a `DocumentModel`.
3. The replicate Skyline is showing is opened.

Integrated peaks come later, one file at a time: *Glimpse Peaks*, filtered to the file's replicate, is
fetched when that file is opened (`EnsurePeaksAsync`, `MainWindow.Document.cs:164`) and merged into the model
by `DocumentModelBuilder.ApplyPeaks`. All 17 replicates' peaks in one report took 28 s; one file's took 3.6 s
(`SkylineDocumentLoader.cs:19-24`). Each file's fetch runs once and is shared by every caller (`_peakLoads`).

Every report is a `ReportDefinition` sent over the pipe with culture `"invariant"`, written as `.parquet` to
`%TEMP%\SkylineGlimpse`, read by `SkylineDocumentLoader.ReadReport` (Parquet, or CSV from a Skyline too old
to write Parquet, told apart by the `PAR1` magic bytes) and deleted. No report selects a locator column;
`SkylineLocators` builds locators from the name columns ([CLAUDE.md, Reports](../CLAUDE.md#rules)).

A closed `.sky` goes through `SkyFileLoader`: one start of the installed Skyline with no window, driven by a
`--batch-commands` file that opens the document, adds the three reports from a `.skyr`, and exports each
(`SkyFileLoader.cs:84-90`). Its peak report covers every replicate at once. The settings are parsed from the
`.sky` itself. The `.skyr` property paths must give the same column names as the live reports, so the same
`DocumentModelBuilder` reads both. Connection details are in [skyline-tool.md](skyline-tool.md).

### The data file: one pass

Opening a file runs `LoadedRun.Load` (`MainWindow.xaml.cs:604`), which makes the observers and calls
`ScanIndexBuilder.Build` once. Every spectrum is read with its peaks, its header is stored in the
`ScanIndex`, and the spectrum is handed to each observer. Four classes implement `IScanObserver`:

| Observer | Attached when | Produces |
|---|---|---|
| `IntensityHeatmapAccumulator` (Core) | Always | `IntensityHeatmaps`: MS1 peaks binned 1 Th, MS2 TIC painted across each isolation window, up to 2,000 RT columns, ions kept per analyzer so each can be divided by its own α later (`IntensityHeatmapAccumulator.cs:39`) |
| `MsmsPeaksObserver` (Core) | Always | `MsmsPeaks`: every peak of each MS/MS spectrum within 0.06 m/z (0.6 for an ion trap) of an oxonium ion or of a precursor's H3PO4 loss, however weak, with its rank among all the spectrum's peaks (up to 255), the selected ion and charge, and whether the dissociation was electron-driven (`MsmsPeaks.cs:159`). About 9 bytes a peak |
| `DocumentSignalObserver` (Core) | The document has precursors and peaks in this file | `DocumentSignals`: per spectrum the assigned intensity and the number of precursors in their peak; per precursor its MS1 and MS2 XICs over the integrated peak plus 1 min, and the peaks it claimed (with their m/z); the MS1 and MS2 assigned-fraction and peptides-per-spectrum grids |
| `PeptideLikeObserver` (Features) | No usable `.hk` file for this run and these settings | Hardklor envelopes of every centroided MS1 scan and every DIA MS2 scan, found on worker threads while the file is read; `Completion` gives the `PeptideLikeSignal` after Kronik linking |

`ScanIndexBuilder` also reports progress about every 1% of the run, and a preview `ScanIndex` of the spectra
read so far 25 times a pass (`ScanIndexBuilder.cs:50, 88`), so the TIC is drawn while the file is read.

The CLAUDE.md rule follows from the cost: on an Astral run the vendor reader takes about 400 µs a spectrum and
the observers about 60 (`ScanIndexBuilder.cs:13-14`). Anything that needs every spectrum's peaks is another
observer, never another walk over the file.

There is one sanctioned second pass. When a file's document signals are missing or stale (the file was opened
before the document loaded, its peaks arrived late, the document changed, or the *Document peptides* isotope
setting changed), `RunDocumentPassAsync` calls `ScanIndexBuilder.Build` again with only a
`DocumentSignalObserver`, on its own readers (`MainWindow.Document.cs:221`, `MainWindow.xaml.cs:686`).
`OpenFileAsync` waits for the document and the file's peaks before it reads (`MainWindow.xaml.cs:237-256`) so
that, in the usual case, this pass is not needed.

### After the pass

Nothing below reads the file again.

- **Kronik linking.** `PeptideLikeObserver.End` returns at once; a background task waits for the Hardklor
  workers, then links each series (MS1, then each DIA window) with `Kronik.Link` into persistent features
  (`PeptideLikeObserver.cs:123-148`). `AwaitPeptideLikeAsync` (`MainWindow.xaml.cs:430`) waits on
  `Completion` and stores the result as `LoadedRun.PeptideLike`.
- **The `.hk` file.** A finished search is saved by `HkStore.Save` beside the raw file, else in the cache. When
  a usable one exists at open, no `PeptideLikeObserver` runs; `HkFile.TryRead` reads it after the pass instead.
  A signal read back keeps each scan's totals but not each envelope's peaks (`PeptideLikeSignal.HasPeaks`).
- **MS/MS classification.** `MsmsClassifier.Classify` works from `MsmsPeaks`, the headers, the Glyco and
  phospho settings, the document's MS/MS tolerance and the peptide-like features (the precursors whose
  phosphate loss is looked for). DDA spectra are judged alone by GlyCounter's rules; DIA spectra by persistence,
  with Kronik linking each window's fragments and its precursors' losses, and the oxonium-ion fragments clustered
  by co-elution, into retention-time regions (`MsmsFlags.Regions`). It runs once after the pass and again when
  any of those change.
- **Charge summary.** `ChargeStateSummary.Build` counts the MS1 features by charge, split by whether the
  document claimed the base peak of the feature's apex, from `PeptideLikeSignal` and `DocumentSignals`.
- **Chromatograms and XICs.** `RunChromatogram.Build` makes the TIC and base peak from the `ScanIndex` headers
  alone. `XicTraces.Build` makes XICs from the XICs and claims in `DocumentSignals`.
- **One spectrum.** Clicking reads that one spectrum (`LoadedRun.ReadSpectrum`), finds its candidate precursors
  (`SpectrumCandidates`), labels it (`SpectrumAnnotator.Annotate`, with the library), and finds its
  peptide-like envelopes again with Hardklor (`PeptideLikeEnvelopes.Persistent`, about a millisecond). That is
  how a search read from a `.hk` gets its envelopes' peaks back.
- **Plotting.** `Glimpse.Plotting` draws: `StickPlottable` for spectra, `MultiTracePlottable` for any number of
  XICs in one SkiaSharp pass, `FigureStyle` and `PeptideColors` for one look everywhere. `Glimpse.App` hosts them
  in ScottPlot.WPF `WpfPlot` controls.

The algorithms behind these steps are in [methods.md](methods.md) and [feature-finding.md](feature-finding.md).

---

## 4. Threads

### Reader threads

`LoadedRun.ReaderThreads` is the logical processor count divided by 4, between 1 and 6
(`MainWindow.xaml.cs:650-652`). The pass uses the first open copy of the file plus `ReaderThreads - 1` more,
opened side by side with `Parallel.For` (`MainWindow.xaml.cs:659-680`). A copy that will not open is skipped
and logged; the pass then reads on fewer threads. Only a Thermo `.raw` gets extra copies
(`PwizMsDataSource.SupportsParallelReaders`, `PwizMsDataSource.cs:51-52`): each copy of an mzML would parse
its index again. A file with fewer spectra than readers is read on one thread (`ScanIndexBuilder.cs:67`).

With n readers, reader t reads spectra t, t + n, t + 2n, ... into its own bounded queue of 32
(`ScanIndexBuilder.cs:91, 117`). Each reader is a `LongRunning` task with its own open file.

### Observers: one thread, in order

The thread that called `Build` takes spectrum i from queue i mod n (`ScanIndexBuilder.cs:143`), so it sees
every spectrum in file order, one at a time, and runs every observer on it. In the app that thread is the
`Task.Run` in `OpenFileAsync` (`MainWindow.xaml.cs:291`), not the UI thread. The contract
(`IScanObserver.cs`):

- `Begin(count, rtFirst, rtLast)` once, before the first spectrum.
- `Observe(spectrum)` for each spectrum, in file order, on one thread. An observer needs no locks, and may rely
  on the order: `DocumentSignalObserver` sweeps its active precursors forward in retention time.
- `End()` once after the last spectrum, and not at all when the pass is cancelled.

There is nothing to merge: each observer accumulates its own state from one ordered stream. Reads run ahead,
observers do not. The only state written from several threads is `PeptideLikeObserver`'s, below.

Failures: the first reader to fail records its exception, cancels the others and the observer loop, and that
exception is the one rethrown (`ScanIndexBuilder.cs:123-128, 145-151`). An observer that throws stops the
readers before `Build` returns: the `finally` at `ScanIndexBuilder.cs:155-168` cancels and waits for them.
`ScanIndexTests` covers both, along with cancellation and in-order delivery from several readers.

### Hardklor worker threads

`PeptideLikeObserver` starts `max(1, logical processors / 2)` workers in `Begin`
(`PeptideLikeObserver.cs:65, 78`). `Observe` puts each spectrum to search into a bounded queue of 256
(`PeptideLikeObserver.cs:39`); the pass waits only when that queue is full. Each worker writes its scan's
envelopes into a `ConcurrentDictionary` keyed by spectrum index. A spectrum the finder throws on counts as
having no envelopes (counted with `Interlocked`), so a dead worker can never leave the queue full and the pass
waiting forever.

Deciding what to search happens on the observer thread, in order: a DIA window seen for the first time is held
until it comes back, and after 1,000 distinct windows the run is DDA and MS2 scans are dropped
(`PeptideLikeObserver.cs:37`). Ion trap and profile scans are not searched.

`HardklorFinder.Find` is safe on several threads: scratch arrays are `[ThreadStatic]`
(`HardklorFinder.cs:27`), and the model library fills in lazily without locks. `AnalyzerEnvelopeFinder` keeps
one `HardklorFinder` per analyzer kind in a `ConcurrentDictionary`. `PwizEnvelopeModel` caches distributions
per formula and is thread-safe.

On a 32-thread machine a pass therefore runs 6 reader threads, 1 observer thread and 16 Hardklor workers.

### The UI thread

Everything in `MainWindow` runs on the WPF dispatcher thread except what it hands to `Task.Run`:

| Off the UI thread | Where |
|---|---|
| The scan pass and the document pass | `OpenFileAsync`, `RunDocumentPassAsync` |
| Every Skyline request (version, reports, peaks, selection poll and push) | `MainWindow.xaml.cs`, `MainWindow.Document.cs`, `MainWindow.TreeSelection.cs` |
| Reading a `.sky` with the installed Skyline | `OpenSkyFileAsync` |
| Reading and saving a `.hk` file | `AwaitPeptideLikeAsync`, `SaveSearchAsync` |
| MS/MS classification, the charge summary | `ClassifyMsmsAsync`, `RefreshChargeStates` |
| XICs for more than 200 peptides | `BuildXicsInBackground` (`MainWindow.Chromatogram.cs:176`) |
| Reading, annotating and envelope-finding one spectrum | `ShowSpectrumAsync` |

Drawing, the tree, and the status bar stay on the UI thread. `Progress<T>` objects are made there, so pass
progress and previews arrive there.

The run keeps one reader open for spectra after the pass. It is not thread-safe, so `LoadedRun.ReadSpectrum`
and `Dispose` take a lock (`MainWindow.xaml.cs:705, 712`). The document pass opens its own readers so clicks are
not blocked while it runs.

### Cancellation

- `_loadCts`: a new file, or *Cancel*, cancels the file being opened. The token reaches `ScanIndexBuilder`
  (checked every 256 spectra on one reader, through the queues on several) and the `PeptideLikeObserver`,
  which `LoadedRun.Dispose` also stops.
- `_documentPassCts`: a new document pass, or a new file, cancels the running one.
- `_skyCts`: cancels a `.sky` being read; `SkylineAppRunner` then stops the Skyline it started.
- Skyline requests: `SkylineConnection.Send` runs each request on its own task and abandons it after the
  timeout, 2 minutes by default and 15 minutes for a report (`SkylineConnection.cs:49`,
  `SkylineDocumentLoader.cs:205`).

### Guards for async recomputation

Several things recompute in the background when their inputs change. Each makes sure a late answer never
overwrites a newer one, and skips work whose inputs have not changed:

| What | Guard |
|---|---|
| The spectrum on screen | `_spectrumRequest` counter, plus `ReferenceEquals(run, _run)`: a newer click or another file drops the result (`MainWindow.Spectrum.cs:156, 197`) |
| MS/MS flags | `MsmsInputs` record (settings, tolerance, peptide-like signal): `ClassifyMsmsAsync` returns at once when it equals the run's last inputs; `_msmsRequest` drops superseded results (`MainWindow.Msms.cs:48-75`) |
| Charge summary | `_chargeKey` tuple (signal, document signals, units, calibration, highest charge): reused when unchanged; `_chargeRequest` drops superseded results (`MainWindow.ChargeStates.cs:51-72`) |
| XICs | `XicBuildCache`: requests compare the run, signals and selection by reference and the options by value; a background build is kept only if it is still the one wanted (`XicRequest.cs`) |
| Document signals | `DocumentSignalsGate`: a generation number bumped whenever the document or the isotope setting changes. Signals measured against an older generation are dropped and the file is measured again (`MainWindow.xaml.cs:284, 297`; `MainWindow.Document.cs:226, 242`) |
| Selection sync | `SelectionSyncGate`: a poll that started before a push finished is dropped, and the first answer after a push is recognized as Glimpse's own selection coming back (`TreeSelectionState.cs:216`) |
| Peaks per file | `_peakLoads`: one fetch per file, shared; a failed fetch is forgotten so a later one retries |
| The peptide-like search | `_run != run` after each await in `AwaitPeptideLikeAsync` |

### Talking to Skyline

Skyline's tool service answers one request at a time. `SkylineConnection` queues Glimpse's own requests behind
a `SemaphoreSlim(1, 1)` (`SkylineConnection.cs:85`): `Call` waits its turn; `TryCall` returns at once when a
request is in progress, which is what the selection poll uses. Every request opens a new pipe in message mode,
connecting within 5 s. The JSON API has no push events, so Glimpse polls Skyline's selection every 600 ms,
skipping a beat when the window is minimized, *Follow Skyline* is off, or a push is in flight
(`MainWindow.Document.cs:331-385`).

---

## 5. The app

### MainWindow, by file

`MainWindow` is one class in nine files:

| File | Job |
|---|---|
| `MainWindow.xaml.cs` | Startup, connecting to Skyline (retried every 5 s for up to 10 min while it is busy), opening a file (`OpenFileAsync`), the settings dialog and what each change triggers, awaiting and saving the peptide-like search, the arrow keys, and the `LoadedRun` class |
| `MainWindow.Document.cs` | Loading the document in three steps, fetching each file's peaks, the document pass, selection polling, navigating Skyline, and the default XIC mode (per peptide) |
| `MainWindow.Chromatogram.cs` | Scan filters, the TIC, base peak, Assigned, Peptide-like and flag traces, the preview while a file is read, XICs (built at once up to 200 peptides, in the background above) |
| `MainWindow.Heatmap.cs` | The intensity, peptides-per-spectrum and assigned-fraction heatmaps; each intensity grid's saturation level is worked out once and cached |
| `MainWindow.ChargeStates.cs` | The Charge states tab |
| `MainWindow.Msms.cs` | Classifying the MS/MS spectra, the Glyco and -H3PO4 checkboxes and scan filters |
| `MainWindow.Spectrum.cs` | Reading and annotating one spectrum, the legend, focus, labels, stepping, and the Properties panel |
| `MainWindow.TreeSelection.cs` | Multi-selection in the document tree, and pushing it to Skyline (up to 1,000 elements, `MainWindow.TreeSelection.cs:169`) |
| `MainWindow.Standalone.cs` | Running without Skyline: what is grayed and why, the Start Menu shortcut, *Open document...* for a closed `.sky` |

Beside it: `App.xaml.cs` (launch arguments, the log, handlers for unhandled exceptions on the UI thread, other
threads and unobserved tasks), `SettingsWindow` (tabs Plots, Chromatogram, Spectrum, Ion
calibration, Document peptides, Peptide-like, Glyco and phospho), `ColorPicker` (Windows' color dialog), `Plotting/PlotClicks.cs` (a click that is not a drag, reset, intensity
from zero, and display scaling, shared by the four plots), `Plotting/WpfBrushes.cs` and `PropertyRow.cs`.

### LoadedRun

`LoadedRun` is a private class nested in `MainWindow` (`MainWindow.xaml.cs:554`), one per open file. It holds
what the pass produced and what is worked out later:

| Member | Set by |
|---|---|
| `Index` (`ScanIndex`), `Heatmaps`, `MsmsPeaks`, `Centroid` | The pass |
| `Signals` (`DocumentSignals`) | The pass, or a later document pass; set to null when stale |
| `PeptideLikeSearch` (the observer still finishing), `SavedSearch` (a `.hk` path), `SearchStamp`, `EnvelopeFinder`, `SearchMaxCharge` | `Load`, from the search settings at open |
| `PeptideLike` (`PeptideLikeSignal`) | `AwaitPeptideLikeAsync`, when the search or the `.hk` read finishes |
| `MsmsFlags`, `MsmsInputs` | `ClassifyMsmsAsync` |
| `Reader` (private) | The open `PwizMsDataSource` kept for spectra, used under a lock |

### What a change costs

| Change | What happens |
|---|---|
| Plot sizes, the Chromatogram and Spectrum tabs, ion calibration, peptide-like MS1 charge | Redraw (`ApplyFigureSettings`); the charge summary is recounted if its key changed |
| Units (intensity or ions), scan filter, XIC mode and level, heatmap level | Redraw (`OnViewOptionChanged`); XICs rebuilt from `DocumentSignals` when the request changed |
| Label source, *Labels* | The current spectrum is read and annotated again |
| Glyco and phospho settings, the document's MS/MS tolerance, the peptide-like search finishing | MS/MS flags and regions reclassified from the kept peaks |
| *Document peptides* (extend MS1 isotopes), a new document | `DocumentSignalsGate.InputsChanged`, then a document pass over the open file |
| Hardklor or Kronik settings | Glimpse asks whether to read the file again now; otherwise they apply to the next file opened (`MainWindow.xaml.cs:89-98`) |
| *Centroid* | Applies when a file is opened |

### Starting up

`App.OnStartup` rolls the log over and records the arguments. `MainWindow.OnLoaded` then:

1. Makes a `SkylineConnection` from the arguments (`SkylineConnection.FromArguments`). A first argument that is
   not a file on disk is `$(SkylineConnection)`; the pipe name is derived with
   `JsonToolConstants.GetJsonPipeName`. With no arguments at all, Glimpse looks in `~/.skyline-mcp/` for the
   most recently advertised Skyline (`connection-*.json`) and, if there is one, tries it once. A file argument
   means standalone.
2. Re-points an existing Start Menu shortcut at this build (Skyline moves its tools on every update).
3. Connects and loads the document, or opens the data file or `.sky` named on the command line.

---

## 6. Caches and persistence

| What | Where | Notes |
|---|---|---|
| Peptide-like search | `run.hk` beside the raw file, else `%LOCALAPPDATA%\SkylineGlimpse\cache\<name>-<16 hex of SHA-256 of the path>.hk` (`HkStore.cs:21-30`) | Parquet, format version 2 (`HkFile.cs:28`). Used only when its stamp matches: the raw file's size and write time, the spectrum count, and the search settings as text (isotope model, Hardklor settings per analyzer, Kronik, the DIA rule, centroiding). An unreadable one is deleted. Schema in [file-formats.md](file-formats.md) |
| Settings | `%LOCALAPPDATA%\SkylineGlimpse\settings.json` (`GlimpseSettings.DefaultPath`) | Written to `settings.json.tmp` and moved into place. `SettingsStore` merges the settings changed in one window into the file as it is then, so open windows do not undo each other's. An unreadable file is copied to `settings.json.unreadable` and the defaults are used. Every value is clamped into range on load (`GlimpseSettings.Validated`). See [parameters.md](parameters.md) |
| Log | `%LOCALAPPDATA%\SkylineGlimpse\glimpse.log`, or `%TEMP%\glimpse.log` | Appended under a lock, never throws. At start, a log over 5,000,000 bytes becomes `glimpse.old.log`, replacing the previous one (`LogFile.cs:7`). `build/verify-tool.ps1` reads it |
| Skyline reports | `%TEMP%\SkylineGlimpse\<kind>-<pid>-<guid>.parquet`; a `sky-<pid>-<guid>` folder for a `.sky` | Deleted after reading |
| Skyline's report list | The user's Skyline settings | Reading a `.sky` adds *Glimpse Files*, *Glimpse Transitions* and *Glimpse Peaks* (`--report-add`). The document is never saved |
| Start Menu shortcut | Start Menu > MacCoss Lab, UW > Skyline Glimpse | Created only when the user clicks *Add to Start Menu* |

In memory only: the last XICs built, each heatmap's saturation level, `PeptideLikeSignal`'s per-scan sums for
each lowest MS1 charge, and each file's peak fetch.

---

## 7. Testing

### The tests

One xUnit project, `tests/Glimpse.Tests`: 41 test files and 383 `[Fact]` and `[Theory]` methods as of v26.3.0.
Run them with `dotnet test Glimpse.sln`.

Doubles:

- [`Fakes.cs`](../tests/Glimpse.Tests/Fakes.cs): `FakeSource`, an in-memory run served through
  `IMsDataSource`; `Docs`, small documents; `FakeLibrary`; `PatternEnvelopeFinder`, which finds an envelope
  wherever a spectrum has a given m/z. With these, assignment, heatmaps and the scan pass are tested without an
  instrument file.
- `FakeSkylineServer` in
  [`SkylineConnectionTests.cs`](../tests/Glimpse.Tests/SkylineConnectionTests.cs): a named-pipe server that
  speaks Skyline's real protocol (one request per connection, message mode, JSON-RPC 2.0), so the client and the
  loaders are tested over the wire.
- Some test files keep small doubles of their own, for example `ScanIndexTests`' slow and failing readers.

### Test data

[`TestData.cs`](../tests/Glimpse.Tests/TestData.cs) finds each instrument file in order: the local pwiz
checkout, then the cache (`%LOCALAPPDATA%\SkylineGlimpse\test-data` or `GLIMPSE_TEST_DATA`), then a download
into the cache that must match a recorded size and SHA-256. A download goes to a `.part` file that a later run
resumes.

- pwiz's small Thermo files (`BSA-FT-HCD.raw`, `BSA-FT-ETD.raw`, `small.RAW` and its mzML) come from GitHub at
  the pinned commit `PwizCommit`, the same commit CI checks pwiz out at (`small.RAW`, no longer on master, from
  `SmallRawCommit`).
- A 1.5 GB Stellar HeLa DIA mzML comes from Panorama (`MacCoss/DIA-Search-Test-Data`) through curl, which reads
  the user's netrc itself (`-n`). Its test, in `StellarDiaTests.cs`, carries
  `[Trait("Category", TestData.PanoramaData)]` and returns early when the file is unavailable. CI filters it out.
- `GLIMPSE_BIG_RAW` (with `GLIMPSE_BIG_RAW_MAX`) times a pass over a run of your own; `GLIMPSE_TEST_SKY` reads a
  real `.sky` with the installed Skyline.

### Hardklor parity

`HardklorTests.DecidesExactlyAsHardklorExe` runs the port on the 14 MS1 scans of `small.RAW` with Hardklor's own
isotope spacing and requires exactly Hardklor.exe's 1,014 envelopes, on the same base peaks and charges
(`HardklorTests.cs:572-582`). The reference output, made once with Skyline's Hardklor.exe 2.3.6, is in
[`TestFiles/Hardklor`](../tests/Glimpse.Tests/TestFiles/Hardklor/README.md); the tests never run Hardklor.exe.
`AgreesWithHardklorExe` checks the agreement with Glimpse's own isotope model and pins its output. A
difference from Hardklor.exe belongs in `PwizEnvelopeModel`, never in the algorithm.

### Coverage and mutation testing

- [`build/coverage.ps1`](../build/coverage.ps1) runs the tests with coverlet and prints line coverage per project
  and per class, leaving out `external/SkylineTool`. `-MinimumPercent 90` fails the run when a gated project is
  below 90%; by default every Glimpse project the tests load is gated (Core, Features, Library, Plotting, Pwiz,
  Skyline). `Glimpse.App` is not loaded by the tests, so it is not measured.
- [`build/mutation.ps1`](../build/mutation.ps1) runs Stryker.NET 5.1.0 (`dotnet-tools.json`) on Core, Library,
  Plotting and Skyline by default (`-Projects` picks others), skipping the Panorama test and the vendored client.
  Reports go to `build/mutation/<name>/reports/mutation-report.html`, where the name is the project's without
  `Glimpse.`, in lower case (`build/mutation/core/...`). Settings are in
  [`stryker-config.json`](../tests/Glimpse.Tests/stryker-config.json).

### CI, release and packaging

| Script or workflow | What it does |
|---|---|
| [`ci.yml`](../.github/workflows/ci.yml) | On a push or pull request to `main` (or run by hand), on `windows-latest`: checks out pwiz at the pinned commit, runs `coverage.ps1 -MinimumPercent 90 -Filter "Category!=PanoramaData"`, packages, launch-verifies, uploads `SkylineGlimpse.zip` |
| [`release.yml`](../.github/workflows/release.yml) | On a `v*` tag: checks the tag against both version sources, tests (`tests/Glimpse.Tests`, no coverage gate), packages, launch-verifies, then publishes a GitHub Release with the zip and `release-notes/RELEASE_NOTES_v{version}.md` as its body |
| [`checkout-pwiz`](../.github/actions/checkout-pwiz/action.yml) | Sparse, blob-filtered checkout of pwiz master at one pinned commit; exports `PWIZ_DIR`. Shared by both workflows so a release builds what CI tested |
| [`build/package-and-verify.ps1`](../build/package-and-verify.ps1) | The local ship gate: version check, `dotnet test Glimpse.sln` (the Panorama test included), package, launch-verify |
| [`build/package.proj`](../build/package.proj) | `dotnet publish` of the app, framework-dependent, win-x64, zipped with its `tool-inf` into `publish/SkylineGlimpse.zip` |
| [`build/verify-tool.ps1`](../build/verify-tool.ps1) | Extracts the zip, checks the manifest, the logo (exactly one image in `tool-inf`) and the Thermo DLLs are there, starts the exe with a dummy connection, and fails on any `UNHANDLED` line in the log or no `MainWindow loaded` within 60 s |

CI and release test `tests/Glimpse.Tests`, the project `Glimpse.sln` runs too.

The Skyline manifest is `src/Glimpse.App/tool-inf`: `info.properties` (name, version, identifier, description),
`SkylineGlimpse.properties` (menu title *Glimpse...*, `Command=SkylineGlimpse.exe`,
`Arguments=$(SkylineConnection)`) and `Glimpse.png`, the tool's logo. The version in `info.properties` must
equal `Directory.Build.props`; `VersionTests`, `package-and-verify.ps1` and `release.yml` each check it. The
release steps are in [CLAUDE.md, Releases](../CLAUDE.md#releases).

---

## 8. Conventions that shape the code

Briefly; the rules themselves are in [CLAUDE.md](../CLAUDE.md#rules).

- **Units.** Retention times in minutes, injection times in milliseconds, everywhere, including `ScanHeader`.
- **Ion counts.** `intensity * injectionTimeMs / 1000 / α`, Skyline's `LcPeakIonMetrics` convention, with α
  from the analyzer's row in the ion calibration table (1 when there is none). Always through
  `IntensityConversion.Convert(value, header, units, calibration)`. A scan without an injection time has no ion
  count (NaN). The math is in [methods.md](methods.md).
- **Culture.** `InvariantGlobalization` stays off (WPF and the Thermo SDK need real cultures). Every parse and
  format passes `CultureInfo.InvariantCulture`, and reports are requested with culture `"invariant"`.
- **Vendored code.** `external/SkylineTool` is copied verbatim from pwiz and never edited.
- **Ported code** names its origin in a comment: the Hardklor port (`HardklorFinder.cs`,
  `HardklorModelLibrary.cs`), `SkylineAppRunner` and `StandaloneShortcut` (from Skyline-PRISM), `ParquetReport`
  (Skyline-PRISM's `ParquetColumnIo`), `OxoniumIons` (GlyCounter), `GlycanYIons` (Orion).
- **Tests.** Every logic change comes with a test that fails without it, asserting literal values; mutation
  testing checks the tests can tell a wrong answer.
