# The Skyline external tool

Glimpse ships as a Skyline external tool: a Windows window that reads the open Skyline document and the data
file of the replicate Skyline is showing. Installation is in the [README](../README.md#install-in-skyline);
the features are in the README's [What you can look at](../README.md#what-you-can-look-at), and the
calculations behind them in [methods.md](methods.md). This page says how the window is laid out, how Glimpse
reaches Skyline, and what happens while a file is read.

It also runs **standalone**, from the Start Menu or as `SkylineGlimpse.exe <data file or .sky>`. Everything
below works then too, except what needs a document (unless you open a `.sky`) and Follow Skyline.

> Every file Glimpse reads or writes, with its location and columns, is in [file-formats.md](file-formats.md).
> The projects, threads and data flow inside are in [architecture.md](architecture.md).

## The window

| Part | What it is for |
|------|----------------|
| **Toolbar** | *Open file...* (a data file), *Open document...* (a closed `.sky`), *File* (the document's result files and files opened here), *Centroid* (vendor centroiding, applied when a file is opened, on by default), *Units* (Intensity or Ions), *Properties* (show or hide the right panel), *Settings...*, *Add to Start Menu* |
| **Skyline document** (left, 260 px) | The document's proteins, peptides and precursors, and *Follow Skyline*. Below the tree, the selected peptides |
| **Chromatogram** tab | TIC, base peak, Assigned, Peptide-like, the Glyco and -H3PO4 points, and XICs of the selected peptides |
| **Heatmap** tab | m/z by retention time, MS1 or MS2: Intensity, Assigned fraction, or Peptides per spectrum |
| **Charge states** tab | The run's persistent peptide-like MS1 features by charge: Features or Total signal, assigned and not |
| **Spectrum** (below the tabs) | The spectrum clicked, its labels, and a legend of the peptides in it with the share of signal each explains |
| **Properties** (right, 320 px) | File, acquisition, spectrum statistics, focused peptide and library match |
| **Status bar** | What Glimpse is doing, the Skyline connection, a progress bar and *Cancel* while a file is opened |

Clicking a chromatogram, heatmap cell or XIC trace opens that spectrum. The left and right arrow keys step to
the previous or next scan of the kind chosen in *Scans*. Double-clicking a tree row, a selected peptide or a
legend row selects that element in Skyline's Targets view.

*Settings...* has five tabs: Plots, Ion calibration, Document peptides, Peptide-like, Glyco and phospho. The
keys and their ranges are in [parameters.md](parameters.md). Changing the Hardklor or Kronik settings asks
whether to read the open file again (the search runs during the read); changing *Document peptides* measures
the open file's document signals again.

---

## How Glimpse reaches Skyline

Two mechanisms, chosen by how Glimpse was started.

| Started from | Mechanism | Report format |
|---|---|---|
| **Tools > Glimpse...** in Skyline | Live JSON-RPC over a named pipe to the Skyline that launched it | Parquet (CSV from an older Skyline) |
| ***Open document...***, or a `.sky` on the command line | The installed Skyline run with no window, the way `SkylineRunner.exe` does | Parquet |

### The pipe

Skyline starts Glimpse with one argument, `$(SkylineConnection)` (`tool-inf/SkylineGlimpse.properties`).
Glimpse turns it into the JSON pipe name with `JsonToolConstants.GetJsonPipeName`, which gives
`SkylineMcpJson-` followed by the connection name with its hyphens removed. Three rules, each of which
otherwise fails with "0x00 is invalid start of value":

- The pipe name comes from `GetJsonPipeName`, not from `$(SkylineConnection)` as it is.
- Every request opens a **new** pipe. Skyline closes the pipe after each answer.
- The pipe is set to **message** read mode. The vendored client (`external/SkylineTool`) reads until
  `IsMessageComplete`, which only a message-mode pipe reports.

Skyline answers one request at a time, so Glimpse queues its own requests one behind the other. Each waits up
to 5 s for the pipe to connect and up to 2 minutes for an answer; a report export may take up to 15 minutes. A
request Skyline never answers is abandoned and its pipe closed, so the next one can go ahead.

When Skyline is busy at startup (a long report, an import, another tool), Glimpse tries again 5 s after each
failed attempt, for up to 10 minutes, and says "Waiting for Skyline (it is busy)...". You can open a data file meanwhile.

A Skyline with no JSON-RPC interface - every Skyline release so far, and older Skyline-daily builds - is not
busy, and is not waited for. It still launches the tool and passes it a connection, but listens only on its
legacy tool-service pipe, never on the JSON one. Before the first request, Glimpse looks in the pipe list
(`JsonRpcAvailability`): the JSON pipe is normally there at once, and if after 3 s only the legacy pipe is,
Glimpse reads the launching Skyline's executable (its parent process) and says which Skyline it was started
from - for a Skyline release, that Skyline-daily is needed for now and installs beside it; for an old
Skyline-daily, to restart or update it - and carries on standalone. If neither pipe is there, the Skyline
that launched Glimpse has closed, and the document panel says so instead of waiting for it. The check is on the
pipe, not the version number, so a Skyline release that has the interface connects without Glimpse knowing its
version.

The requests Glimpse makes:

| Request | When |
|---|---|
| `GetVersion`, `GetDocumentPath` | At connection |
| `ExportReportFromDefinition` | The three reports below |
| `GetDocumentSettings` | Once per document: tolerances, isolation scheme, libraries |
| `GetReplicateName` | Once, to open the replicate Skyline is showing |
| `GetSelection` | Every 600 ms, while Follow Skyline is on |
| `SetSelectedElement` | When you select in Glimpse, or double-click a row |

### Following the selection

The JSON API has no events, so Glimpse **polls** Skyline's selection every 600 ms. A poll is skipped while
Follow Skyline is off, while the window is minimized or hidden, and while one of Glimpse's own requests holds
Skyline (it would only wait behind it). A poll that fails is logged once, until polling works again.

Follow Skyline works both ways:

- **Select in Skyline:** Glimpse selects the same proteins, peptides or precursors, expands the tree and
  scrolls to the first.
- **Select in Glimpse:** Glimpse sends the selection's locators to Skyline's Targets view. Until Skyline has
  answered, poll answers are dropped, so an earlier poll cannot bring back Skyline's old selection.

> **One limit:** a selection of more than 1,000 tree elements is not sent to Skyline at all (selecting
> thousands of nodes there is slow); the log says so. Ctrl+A on a document of more than 1,000 proteins
> selects every protein in Glimpse and leaves Skyline's selection as it was.

### The reports

Glimpse asks for three reports, as inline definitions, each exported by Skyline to a temporary file in
`%TEMP%\SkylineGlimpse` and deleted once read. Each is requested with `"invariant"` culture, so numbers have a
`.` decimal separator and the column names are Skyline's invariant ones. All three set `PivotReplicate` off:
left on, Skyline puts every replicate's values on every row.

| Report | Rows | When |
|---|---|---|
| **Glimpse Files** | One per result file: replicate, file name, path | First, so a file can be opened at once (0.1 s on a 17-replicate document) |
| **Glimpse Transitions** | One per transition: protein, peptide, precursor m/z and charge, fragment ion, product m/z | Second (3.5 s for 620,000 transitions) |
| **Glimpse Peaks** | One per precursor in one replicate: apex, start and end time, q value, dot products | Per file, when the file is opened, filtered to its replicate |

The columns are in [file-formats.md](file-formats.md#skyline-reports).

- **Column names follow Skyline's UI mode.** Skyline accepts a column name only as its current mode names it,
  and puts itself in mixed mode when it opens a document with both peptides and molecules. So Glimpse asks for
  the mode (`GetUiMode`) before each report and asks for `MoleculeListName` rather than `ProteinName` outside
  proteomic mode. If Skyline refuses a column anyway, because the mode was changed in between, Glimpse asks
  again and retries once. In proteomic mode Skyline hides molecule names, so a molecule is shown under its
  precursor m/z, and the log suggests switching Skyline to mixed mode. A mode changed after the targets load
  renames them in the peak report; each peak is then found by its precursor m/z.

- **Parquet, not CSV.** The transition report takes Skyline 3.5 s as Parquet (5 MB) against 11.9 s as CSV
  (76 MB). The file is named `.parquet`; a Skyline too old to write Parquet writes CSV into it, and Glimpse
  reads either, by whether the file starts with `PAR1`.
- **No locator columns.** ProteinLocator, PeptideLocator and PrecursorLocator cost Skyline about 0.5 ms a row:
  on a 69,000-precursor document they took a report from 0.5 s to 36 s. Glimpse builds the same locators from
  the name columns (`SkylineLocators`, ported from Skyline's `ElementLocators`). Skyline adds an index when
  one protein holds two peptides of the same name; Glimpse does not tell those apart.
- **Peaks per file.** All 17 replicates' peaks in one report took 28 s, so Glimpse asks for one replicate when
  its file is opened. The peak report has no file column (asking for one makes Skyline build it at transition
  level, over 250 times larger), so its rows are tied to the file through the replicate.

> When a replicate holds several files, the peak report has a row per file and no way to say which is
> which. A precursor given two different peaks is left without a peak in that file, and the log counts them.

### Which file opens

After the targets are read, Glimpse asks Skyline which replicate it is showing and opens that replicate's file,
or else the first result file found on disk. A result file's path is Skyline's own (with any `|sample` or
`?options` suffix removed) when that exists, else a file of the same name beside the document. Files not
found are listed in *File*, grayed.

The library is the first BiblioSpec `.blib` among the document's libraries found on disk, by the path in the
settings, then by its name beside the document, then a `.blib` named after the document.

Opening a file waits for the document's targets, then for Skyline's peaks in that file (3.6 s on a
69,000-precursor document), and only then reads the file, so the document's signals are measured in the same
pass instead of a second one. A file already open when a document arrives or changes is measured by a second
pass over it.

---

## A closed .sky

*Open document...* reads a `.sky` that no Skyline has open, with the installed Skyline run in the background.
Skyline reads the document, so targets, m/z values and peaks are exactly what the Tools menu path gets.

- Glimpse looks for `Skyline-daily.appref-ms`, then `Skyline.appref-ms`, in the Start Menu folder
  *MacCoss Lab, UW* or in a folder named after the application. With neither, it says so and stops.
- It starts the ClickOnce shortcut with one argument, `CMD-<guid>`. Skyline connects back on the pipe
  `SkylineInputPipe-<guid>` to read its arguments and writes its output to `SkylineOutputPipe-<guid>`.
  There is no exit code: a line starting `Error:` is how Skyline reports a failure.
- One Skyline start exports all three reports, from a `--batch-commands` file: the first line opens the
  document (`--in`) and adds the report definitions (`--report-add`, overwriting reports of the same name);
  each line exports one report with `--report-invariant` to a `.parquet` file.
- The report definitions are a `.skyr` file written by Glimpse (`Glimpse Files`, `Glimpse Transitions`,
  `Glimpse Peaks`). Unlike the live path, the peak report covers every replicate at once and names each row's
  file.
- The document's settings (tolerances, isolation scheme, libraries) are read from the `.sky` XML itself.
- The document is **never saved**.

> `--report-add` adds the three report definitions to your Skyline report list. That list is a Skyline
> program setting, not part of the document, so they show up in every document's Export Report dialog.

Skyline is waited for up to 90 s to start (a cold ClickOnce start checks for updates). A `.sky` read is
stopped by closing Glimpse: the Skyline that connected to this command's pipe is killed, and only that one,
and only if its process is named Skyline or Skyline-daily. Stopped before Skyline connects, nothing is
killed; that Skyline exits by itself.

Opening a `.sky` while Glimpse follows a running Skyline asks first, then stops following it. A `.sky` that
cannot be read leaves the previous document on screen. Glimpse then opens the document's first result file
found on disk, or, when a file is already open, measures that file against the new document.

---

## Standalone

A Skyline tool zip has no install step, so Glimpse makes its own Start Menu shortcut when you click **Add to
Start Menu**: `Skyline Glimpse.lnk` in *Start > MacCoss Lab, UW* (the folder Skyline uses), pointing at the
running `SkylineGlimpse.exe`. Skyline keeps its tools inside its ClickOnce folder, which moves with every
Skyline update. Each time Glimpse starts, it points an existing shortcut at the running executable if it
points anywhere else, so starting Glimpse once from the Tools menu after an update repairs the shortcut. It
never creates one you did not ask for. The button reads *In Start Menu* once the shortcut exists.

What Glimpse does with its arguments:

| Arguments | Result |
|---|---|
| `$(SkylineConnection)` (from the Tools menu) | Connects to that Skyline |
| A data file or `.sky` that exists | Standalone; opens it (a `.sky` with the installed Skyline) |
| None | Connects to the newest Skyline advertised in `%USERPROFILE%\.skyline-mcp\connection-*.json`, if any; standalone otherwise |

An advertised Skyline may have closed since it wrote its file, so Glimpse tries it once and does not wait.

Without a document these are grayed, and their tooltip says why: *Assigned*, the XIC mode and level, *Scale
XICs separately*, *Integrated only*, the label source, *Ion types*, *Charges*, *m/z* and *Duplicates*.
*Follow Skyline* is grayed whenever Glimpse is not connected to a Skyline (standalone, or once it has read a
`.sky`). The TIC, base peak, heatmaps, spectra,
Peptide-like, Glyco, -H3PO4 and Charge states work on a data file alone.

---

## Reading a run

Everything that needs every spectrum's peaks rides on **one pass** over the file. What rides along:

| Rider | Gives |
|---|---|
| Heatmap accumulator | The MS1 and MS2 heatmaps |
| MS/MS peaks | The peaks of each MS/MS spectrum near the oxonium ions and the H3PO4 losses, however weak, for the Glyco and -H3PO4 flags |
| Document signals (with a document that has peaks in this file) | XICs, Assigned signal, assigned fraction, peptides per spectrum |
| Peptide-like search (unless a saved `run.hk` matches) | Hardklor envelopes on worker threads, linked by Kronik after the pass |

- **Several readers.** For a Thermo `.raw` file Glimpse opens more copies of the file and reads on one
  thread each: one per four logical processors, at least 1 and at most 6. The vendor reader, not the disk,
  limits a pass. mzML and other files are read on one thread.
- **The TIC is drawn while the file is read,** about 25 times over the pass, so the run takes shape within seconds.
- **The peptide-like search finishes after the pass.** *Peptide-like (finding...)* means it is still running;
  *(reading...)* means a saved `run.hk` is being read instead. It is saved when it finishes
  ([file-formats.md](file-formats.md#runhk)).
- **The reader seam.** Only `src/Glimpse.Pwiz` touches pwiz. Everything else sees `IMsDataSource`,
  `SpectrumData` and `ScanHeader`. Today the readers are bundled (`GlimpseReaders=Bundled` in `Pwiz.props`);
  `GlimpseReaders=Skyline` is the planned switch to the readers in Skyline's own installation.
- **Formats.** Thermo `.raw` through the bundled Thermo reader, and the open formats pwiz reads.
  `Glimpse.Pwiz` lists `.raw`, `.mzML`, `.mzXML`, `.mz5` and `.mzML.gz`; *Open file...* offers the first four
  and *All files*. See [file-formats.md](file-formats.md#data-files).

The threads, queues and observers in detail are in [architecture.md](architecture.md).

---

## Stopping

- **Cancel** in the status bar stops the file being opened. During the pass it stops the read: a pass on one
  reader checks every 256 spectra; on several, at every spectrum. A file still waiting for the document or for
  Skyline's peaks is given up, unread, when that wait ends.
- **Picking another file** cancels the one being opened, its peptide-like search and any second document
  pass, and opens the new one. A file given up while it waited for the document never asks Skyline for its
  peaks.
- **Closing the window** cancels the file being opened and a `.sky` being read.

Nothing half-written is left: `run.hk` and `settings.json` are written to a `.tmp` file and renamed.

> **One limit:** a report Skyline is already exporting cannot be recalled. That work belongs to Skyline's
> process, so Skyline finishes it and Glimpse stops waiting for it (after 15 minutes at most). While it runs,
> Skyline cannot answer Glimpse's other requests, and selection polls are skipped.

---

## Environment variables and the log

Glimpse reads **no environment variables** at run time. Its folders follow Windows: `%LOCALAPPDATA%` for
settings, log and cache, `%TEMP%` for reports, `%USERPROFILE%\.skyline-mcp` for advertised Skylines. Some are
read by the build and the tests:

| Variable | Read by | Effect |
|----------|---------|--------|
| `PWIZ_DIR` | Build (`Pwiz.props`) | The root of the pwiz (master) checkout, instead of `..\..\ProteoWizard\pwiz` |
| `IAgreeToVendorLicenses` | Build (pwiz) | `true` builds the license-gated Thermo reader (without it, a stub that cannot read a `.raw`). `Directory.Build.rsp` passes it to every build, but not to the restore that `dotnet build` and `dotnet test` run first; CI sets it as an environment variable |
| `GLIMPSE_TEST_DATA` | Tests | The test-data cache folder, instead of `%LOCALAPPDATA%\SkylineGlimpse\test-data` |
| `GLIMPSE_BIG_RAW`, `GLIMPSE_BIG_RAW_MAX` | Tests | Time a pass over a run of your own (optionally its first N spectra) |
| `GLIMPSE_TEST_SKY` | Tests | Read this `.sky` with the installed Skyline, as *Open document...* does |

**The log** is `%LOCALAPPDATA%\SkylineGlimpse\glimpse.log` (`%TEMP%\glimpse.log` when that folder cannot be
made). Every start writes `==== Glimpse <version> started ====` and its arguments; then come each report's
time, each pass's time, where the search was saved, Skyline connection failures and every unhandled error.
At startup a log over 5,000,000 bytes becomes `glimpse.old.log`, replacing the previous one. It is the first
place to look when something is slower or emptier than expected. See [file-formats.md](file-formats.md#glimpselog).
