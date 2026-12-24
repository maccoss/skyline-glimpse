# File formats

Every file Glimpse reads and every file it writes or caches: where it is, what is in it, and what Glimpse takes
from it. How Glimpse reaches Skyline is in [skyline-tool.md](skyline-tool.md); the settings keys are in
[parameters.md](parameters.md).

## At a glance

| File | Read / written | Where |
|------|----------------|-------|
| Data file (`.raw`, `.mzML`, `.mzXML`, ...) | Read | Wherever it is |
| Skyline reports (Glimpse Files, Transitions, Peaks) | Written by Skyline, read and deleted by Glimpse | `%TEMP%\SkylineGlimpse\` |
| Skyline settings XML | Written by Skyline, read and deleted by Glimpse; or read from the `.sky` | `%TEMP%\SkylineGlimpse\settings-<pid>.xml`, or the `.sky` |
| `.sky` document | Read by the installed Skyline; settings read by Glimpse | Wherever it is |
| BiblioSpec `.blib` library | Read, read-only | Named by the document's settings, or beside the document |
| Advertised Skyline connections | Read | `%USERPROFILE%\.skyline-mcp\connection-*.json` |
| `run.hk`, the peptide-like search | Written and read | Beside the data file, else `%LOCALAPPDATA%\SkylineGlimpse\cache\` |
| `settings.json` | Written and read | `%LOCALAPPDATA%\SkylineGlimpse\` |
| `glimpse.log` | Written | `%LOCALAPPDATA%\SkylineGlimpse\` |
| `Skyline Glimpse.lnk` | Written when you ask | Start Menu, *MacCoss Lab, UW* |
| Report definitions | Added to Skyline's report list by *Open document...* | Skyline's own settings |
| Test data | Downloaded and cached (developers only) | `%LOCALAPPDATA%\SkylineGlimpse\test-data\` |

```text
%LOCALAPPDATA%\SkylineGlimpse\
├── settings.json              # Settings window (+ settings.json.unreadable when one could not be read)
├── glimpse.log                # this run's log (glimpse.old.log: the one before, once over 5 MB)
├── cache\<run>-<hash>.hk      # peptide-like searches of runs whose own folder cannot be written
└── test-data\                 # developers only: the tests' instrument files

%TEMP%\SkylineGlimpse\          # reports and settings exported by Skyline, deleted once read

<data folder>\
├── run.raw
└── run.hk                     # the peptide-like search of run.raw
```

---

## What Glimpse reads

### Data files

Glimpse reads data files with [pwiz](https://github.com/ProteoWizard/pwiz), the .NET readers of
ProteoWizard, and only `src/Glimpse.Pwiz` touches it. The build carries one vendor reader, Thermo's; the open
formats come with pwiz.

| Format | Notes |
|--------|-------|
| Thermo `.raw` | Bundled Thermo reader. Read on up to 6 threads, each with its own open copy of the file |
| mzML, mzML.gz | Read on one thread: each copy would parse the index again (a gzipped file decompresses whole to do so) |
| mzXML, mz5 | Listed by `Glimpse.Pwiz`; read on one thread |

*Open file...* offers `.raw`, `.mzML`, `.mzXML` and `.mz5`, and *All files*. Ion mobility spectra are combined,
so a TIMS frame is one spectrum. A vendor folder (Waters `.raw`, Bruker `.d`) is accepted as a path, but no
reader for it is bundled today.

**Centroiding.** With *Centroid* on (the default), each spectrum is asked for from the vendor library's
centroider when the reader has one; a spectrum it cannot centroid is read as stored. Without a centroider
(mzML), spectra are read as stored. Profile spectra are not searched for isotope envelopes or classified as
glyco or phospho MS/MS. Peaks are sorted by m/z when a reader delivers them out of order.

**What is taken from each spectrum:**

| Field | From | Units |
|-------|------|-------|
| Index | Position in the file | zero-based |
| MS level | `ms level` | 1, 2, ...; 0 when absent |
| Retention time | `scan start time` | minutes (converted from seconds or milliseconds) |
| Injection time | `ion injection time` | milliseconds (converted from s, µs, ns, min); NaN when absent, and then no ion count |
| Isolation window | first precursor's `isolation window target m/z` (else the selected ion m/z) and its lower and upper offsets | absolute m/z bounds |
| TIC, base peak | Summed and found from the peaks as read, not from the file's own TIC | intensity as recorded |
| Polarity | `positive scan`, `negative scan` | |
| Centroided | `centroid spectrum` | |
| Analyzer | The last analyzer of the scan's instrument configuration (else the run's default, else the file's only one): Orbitrap, Astral, ion trap, other | |
| Details (Properties panel) | native ID and scan number, filter string, dissociation method(s), collision energy, selected ion m/z and charge, scan window, ion mobility, and the scan's other parameters | |

**From the run:** instrument model and its manufacturer, serial number, each instrument configuration's
components, software, run ID and start time. The instrument model picks the row of the ion calibration table
(α) in [Settings](../README.md#settings).

### Skyline reports

Glimpse reads the document through three reports that Skyline exports
([skyline-tool.md](skyline-tool.md#the-reports)). Each is Parquet; an older Skyline writes CSV into the same
`.parquet` file name, and Glimpse reads either, by whether the file starts with the bytes `PAR1`. Both are
requested in the invariant culture. A Parquet cell is turned into the text the invariant CSV would hold
(numbers round-trip, booleans `True`/`False`); Glimpse reads Parquet string, double, float, int32, int64,
boolean and timestamp columns. A CSV is read as UTF-8 with `"` quoting.

Glimpse finds each column by its invariant name, or by its display name (`Protein Name`, `Precursor Mz`, ...).
On the live path the reports are inline definitions; for a closed `.sky` they are a `.skyr` file
([below](#report-definitions-added-to-skyline)) whose property paths give the same invariant names.

On the live path the names Skyline accepts depend on its UI mode, and the tables below give them as proteomic
mode names them. In mixed and small molecule mode the list column is `MoleculeListName` instead of
`ProteinName`, and `MoleculeName` is added to both reports (proteomic mode hides it). Small molecule mode also
hides `ProteinAccession`, `ProteinGene` and the three peptide sequence columns, so every target is read as a
molecule there. Glimpse asks Skyline for its mode before each report.

A target that is not a peptide (a small molecule, or a feature known only by its m/z) has the sequence `#N/A`
and no modified sequence. It is named by its `MoleculeName`, or by its precursor m/z to four decimals when it
has none or the mode hides it; for a document with such targets the peak report also carries `MoleculeName`
(outside proteomic mode) and `PrecursorMz`, so each peak finds its target by the same name.

The user can change the mode between the two reports, and then they name a target differently: proteomic mode
hides a molecule's name, and small molecule mode hides a peptide's sequence and names it `pep_<sequence>`. A
peak whose names find no target is matched by list, charge, label and precursor m/z instead, provided no other
precursor of that list shares all four (two peptides of one composition in one protein can); a peak no target
can be told apart by is left out rather than given to the wrong one. Small molecule mode, which leaves the
peak report no sequence column at all, always asks for `PrecursorMz`.

**Glimpse Files** (row source: replicates, one row per result file)

| Column | `.skyr` property path | Use |
|--------|-----------------------|-----|
| `ReplicateName` | `Name` | The replicate, for the file list and to filter the peak report |
| `FileName` | `Files!*.FileName` | The document's name for the file; peaks are keyed by it |
| `FilePath` | `Files!*.FilePath` | Where Skyline last saw it; a `\|sample` or `?options` suffix is removed |

**Glimpse Transitions** (row source: transitions)

| Column | `.skyr` property path | Use |
|--------|-----------------------|-----|
| `ProteinName` | `Precursor.Peptide.Protein.Name` | Required. Tree, and the protein locator |
| `ProteinAccession` | `Precursor.Peptide.Protein.Accession` | Tooltip, Properties |
| `ProteinGene` | `Precursor.Peptide.Protein.Gene` | Properties |
| `PeptideSequence` | `Precursor.Peptide.Sequence` | Library and fragment matching. `#N/A` for a target that is not a peptide |
| `PeptideModifiedSequenceMonoisotopicMasses` | `Precursor.Peptide.ModifiedSequence.MonoisotopicMasses` | The peptide (`PEPTIDEC[+57.021464]K`) and its locator |
| `ModifiedSequenceMonoisotopicMasses` | `Precursor.ModifiedSequence.MonoisotopicMasses` | The precursor's sequence (a heavy label differs) |
| `PrecursorCharge` | `Precursor.Charge` | Required |
| `PrecursorMz` | `Precursor.Mz` | Required |
| `IsotopeLabelType` | `Precursor.IsotopeLabelType` | `light` when empty |
| `FragmentIon` | `FragmentIon` | Ion name: `y7`, `b4`, `precursor`, `precursor [M+1]` |
| `ProductCharge` | `ProductCharge` | |
| `ProductMz` | `ProductMz` | Required. A row without a finite value adds no transition |

**Glimpse Peaks** (row source: precursors; one row per precursor per replicate)

| Column | `.skyr` property path | Use |
|--------|-----------------------|-----|
| `ProteinName` | `Peptide.Protein.Name` | With the next three, names the precursor (its locator) |
| `PeptideModifiedSequenceMonoisotopicMasses` | `Peptide.ModifiedSequence.MonoisotopicMasses` | |
| `PrecursorCharge` | `Charge` | |
| `PrecursorMz` | `Mz` | Names a target known only by its m/z, and finds one named in another mode. Live: only for a document with targets that are not peptides, or in small molecule mode |
| `IsotopeLabelType` | `IsotopeLabelType` | |
| `ReplicateName` | `Results!*.Value.PeptideResult.ResultFile.Replicate.Name` | The replicate |
| `FileName` | `Results!*.Value.PeptideResult.ResultFile.FileName` | `.skyr` only: the closed-`.sky` report covers every replicate and names each row's file |
| `BestRetentionTime` | `Results!*.Value.BestRetentionTime` | The apex, minutes |
| `MinStartTime` | `Results!*.Value.MinStartTime` | Integration start, minutes |
| `MaxEndTime` | `Results!*.Value.MaxEndTime` | Integration end, minutes |
| `DetectionQValue` | `Results!*.Value.DetectionQValue` | Properties panel |
| `LibraryDotProduct` | `Results!*.Value.LibraryDotProduct` | Properties panel |
| `IsotopeDotProduct` | `Results!*.Value.IsotopeDotProduct` | Properties panel |
| `MoleculeName` | `Peptide.MoleculeName` | Names a target that is not a peptide. Live: only for a document with such targets, outside proteomic mode |

No report asks for ProteinLocator, PeptideLocator or PrecursorLocator: Glimpse builds them from the name
columns (`MoleculeGroup:/<protein>`, `Molecule:/<protein>/<peptide>`,
`Precursor:/<protein>/<peptide>/<label><charge>`, with `+`, `++` ... `++++`, then `, +5`). A report that does
carry a locator column is used as is.

### Skyline settings XML

The document's settings come from the live Skyline (`GetDocumentSettings`, written to
`%TEMP%\SkylineGlimpse\settings-<pid>.xml` and deleted once read), else from the saved `.sky` itself, else
Skyline's defaults. For a closed `.sky` they are read from the `.sky`. Glimpse reads:

| Element | Attributes | Use (default when absent) |
|---------|-----------|-----|
| `transition_full_scan` | `acquisition_method`; `precursor_mass_analyzer`, `precursor_res`, `precursor_res_mz`; `product_mass_analyzer`, `product_res`, `product_res_mz`; `selective_extraction` | MS1 and MS2 extraction tolerance (10 ppm each) |
| `isolation_scheme` (inside it) | `precursor_filter`, or `precursor_filter_margin`, or `precursor_left_filter` and `precursor_right_filter`; `special_handling`; each `isolation_window`'s `start`, `end`, `target` | Which MS2 scans a precursor is extracted from |
| `transition_libraries` | `ion_match_tolerance`, `ion_match_tolerance_unit` | Library ion matching (0.05 m/z) |
| `transition_filter` | `fragment_types`, `product_charges` | Ion types and charges to label (y, b; 1, 2) |
| `peptide_libraries` children | `file_name_hint`, else `file_path` | The `.blib` to open |

### Skyline documents (.sky)

Glimpse does not parse a `.sky`'s targets or results. *Open document...* has the installed Skyline-daily (or
Skyline) open it with no window and export the three reports above
([skyline-tool.md](skyline-tool.md#a-closed-sky)); Glimpse reads only the settings XML above from the file
itself. The document is never saved.

### BiblioSpec libraries (.blib)

A `.blib` is SQLite. Glimpse opens it read-only, with connection pooling off so no handle is left locking the
library against Skyline. Opening reads only the spectrum metadata; a spectrum's peaks are read the first time
Glimpse asks for it, and kept.

| Table | Columns read |
|-------|--------------|
| `RefSpectra` | `id`, `peptideSeq`, `peptideModSeq`, `precursorCharge`, `precursorMZ`, `retentionTime`, `copies`, `fileID`, `score`, `scoreType`, `SpecIDinFile`, `numPeaks` |
| `RefSpectraPeaks` | `peakMZ`, `peakIntensity`, by `RefSpectraID` |
| `SpectrumSourceFiles` (when present) | `id`, `fileName`, `idFileName` |
| `ScoreTypes` (when present) | `id`, `scoreType` |

- **Matching.** An entry is keyed by its modified sequence (`peptideModSeq`, else `peptideSeq`) and charge,
  with modification masses compared to 0.01 Da: Skyline writes `C[+57.021464]`, BiblioSpec `C[+57.02146]`. In a
  redundant library the first entry of a peptide and charge is kept.
- **Peak blobs.** `peakMZ` is little-endian float64 and `peakIntensity` float32, `numPeaks` of each. BiblioSpec
  zlib-compresses an array only when that makes it smaller, and says so by length alone: a blob shorter than
  `numPeaks` x 8 (or x 4) bytes is inflated. One that is shorter but not zlib is read as stored.
- Intensities are scaled to the most intense peak (1.0), and peaks are sorted by m/z.

### Advertised Skyline connections

Started with no arguments, Glimpse looks in `%USERPROFILE%\.skyline-mcp\` for `connection-*.json` files, takes
the newest by write time whose JSON has a `pipe_name`, and tries that Skyline once
([skyline-tool.md](skyline-tool.md#standalone)).

---

## What Glimpse writes

### run.hk

The peptide-like search of one run: every isotope envelope Hardklor found, and the persistent feature Kronik
linked it into ([feature-finding.md](feature-finding.md)). Reopening the file reads it instead of searching
again.

**Where.** Beside the data file, with its extension changed: `run.raw` gives `run.hk` (a vendor folder
`run.d\` gives `run.hk` beside it). When that folder cannot be written (a read-only share), it goes to
`%LOCALAPPDATA%\SkylineGlimpse\cache\<run>-<hash>.hk`, where `<hash>` is the first 16 hex digits of the
SHA-256 of the run's full path in upper case, so two runs of the same name in different folders do not
collide. Glimpse looks beside the run first, then in the cache.

**When it is written.** When the search finishes after a pass, unless no scan could be searched (a run read
entirely in an ion trap). It is written to `run.hk.tmp` and renamed, so a reader never sees half a file.

**When it is used.** Only when its metadata matches the run and the current settings exactly. Glimpse checks
this from the file's footer before the pass, so a matching file means no search during the read:

| Fingerprint | Changes when |
|-------------|--------------|
| `glimpse.hk.format` = `2` | Glimpse changes the file layout |
| `glimpse.raw.size` | The data file's size in bytes changes (a folder: the total of the files in it) |
| `glimpse.raw.modified` | Its last write time (UTC, round-trip format) changes (a folder: the newest file's) |
| `glimpse.spectra` | Its spectrum count changes |
| `glimpse.settings` | The isotope model, Hardklor's settings for each analyzer, Kronik's tolerance, missed scans and fewest scans, the 1,000-window DIA rule, or the *Centroid* checkbox changes |

A file that does not match is ignored and replaced by the next search. A file that matches but cannot be read
is deleted, and the run is searched the next time it is opened. Changing *Settings > Peptide-like > MS1:
count only multiply charged envelopes* does not make a file stale: both MS1 totals are stored.

**Layout.** Parquet, Zstd at its fastest level, one row group, one row per isotope envelope, rows in scan
order. Columns:

| Column | Parquet type | Description |
|--------|--------------|-------------|
| `scan` | int32 | Zero-based spectrum index in the file (not the vendor scan number) |
| `ms_level` | int32 | 1 for MS1, 2 for MS2 |
| `rt` | float | Retention time of the scan, minutes |
| `series` | int32 | 0 for MS1; 1, 2, ... for each DIA isolation window (envelopes are linked within one series) |
| `mono_mass` | double | Neutral monoisotopic mass, Da |
| `charge` | int32 | Charge state |
| `intensity` | float | The envelope's intensity as Hardklor reports it (its model distribution scaled to the observed peaks), as recorded (ions/s for Orbitrap and Astral) |
| `base_peak_mz` | double | m/z of the envelope's most intense isotope peak |
| `correlation` | float | Match between the observed peaks and the model distribution, 0 to 1 |
| `low_mz` | double | Lowest m/z of the envelope |
| `high_mz` | double | Highest m/z of the envelope |
| `feature` | int32 | The persistent feature the envelope belongs to, numbered from 0 across all series (MS1 first); -1 for none |
| `scan_peptide_like` | double | The scan's peptide-like signal: its peaks in persistent envelopes summed, each peak once. The same on every row of a scan |
| `scan_peptide_like_2plus` | double | The same, counting only envelopes of charge 2 or more in an MS1 scan (MS2 counts every charge) |

All values are as recorded, not ions: Glimpse converts with each scan's injection time and α when it shows
them. A feature's rows are its envelopes, one per scan it was found in; its seed (apex) is its most intense
envelope. An envelope's monoisotopic m/z is `(mono_mass + charge x 1.00727646688) / charge`. The envelopes'
peaks are not stored: Glimpse finds them again in a spectrum on screen in about a millisecond.

> A scan that was searched but has no envelope has no row. The full list of searched scans is in the
> metadata, below. Scans not searched: ion trap scans, profile scans, MS2 scans of a DDA run, and an isolation
> window seen only once.

**Other metadata.**

| Key | Value |
|-----|-------|
| `glimpse.dda` | `true` when the run is DDA (more than 1,000 distinct isolation windows): MS2 was not searched |
| `glimpse.series` | JSON array of arrays: the scan indices searched in each series, MS1 first |

#### Reading run.hk

The extension is `.hk`, but it is an ordinary Parquet file.

**Python (pandas / pyarrow)**

```python
import json
import pandas as pd
import pyarrow.parquet as pq

env = pd.read_parquet("run.hk")

# The run's metadata (keys and values are bytes)
meta = pq.read_metadata("run.hk").metadata
series = json.loads(meta[b"glimpse.series"])     # searched scans: series[0] is MS1
print(meta[b"glimpse.settings"].decode())

# Peptide-like signal per MS1 scan with an envelope (the other scans in series[0] have 0)
ms1 = env[env.series == 0].groupby("scan").agg(rt=("rt", "first"), signal=("scan_peptide_like", "first"))

# Persistent MS1 features: each one's seed (most intense envelope)
feat = env[(env.series == 0) & (env.feature >= 0)]
seeds = feat.loc[feat.groupby("feature").intensity.idxmax()]
print(seeds.charge.value_counts().sort_index())   # features by charge state
```

**R (arrow)**

```r
library(arrow)
library(dplyr)

env <- read_parquet("run.hk")
meta <- read_parquet("run.hk", as_data_frame = FALSE)$metadata
series <- jsonlite::fromJSON(meta[["glimpse.series"]], simplifyVector = FALSE)

seeds <- env |>
  filter(series == 0, feature >= 0) |>
  group_by(feature) |>
  slice_max(intensity, n = 1, with_ties = FALSE) |>
  ungroup()
count(seeds, charge)
```

**DuckDB (SQL)**

```sql
-- Features by charge state, from each MS1 feature's most intense envelope
SELECT charge, count(*) AS features, sum(intensity) AS apex_intensity
FROM (
    SELECT feature, arg_max(charge, intensity) AS charge, max(intensity) AS intensity
    FROM read_parquet('run.hk')
    WHERE series = 0 AND feature >= 0
    GROUP BY feature
)
GROUP BY charge ORDER BY charge;

-- Peptide-like signal per MS1 scan
SELECT DISTINCT scan, rt, scan_peptide_like
FROM read_parquet('run.hk') WHERE series = 0 ORDER BY scan;

-- The fingerprint and series lists
SELECT decode(key) AS key, decode(value) AS value FROM parquet_kv_metadata('run.hk');
```

### settings.json

`%LOCALAPPDATA%\SkylineGlimpse\settings.json`, written by *Settings...* when you click OK, read when Glimpse starts. Indented JSON with the property names as in the code (`HardklorMaxCharge`, `IonCalibration`, ...),
enums as text (`"Orbitrap"`), colors as `"#RRGGBB"`. Each key and its range is in [parameters.md](parameters.md).

- Missing file: the defaults. Missing keys: their defaults. Values out of range are brought into range;
  calibration rows without an instrument name or with an α that is not positive are dropped; a trace color that
  is not `#RRGGBB` takes its default.
- A file that cannot be read is copied to `settings.json.unreadable` (so the next save does not lose it),
  Glimpse says why, and uses the defaults.
- It is written to `settings.json.tmp` and renamed. Only the settings changed in the window go into the file as it
  is then, so what another open Glimpse window saved is kept.

### glimpse.log

`%LOCALAPPDATA%\SkylineGlimpse\glimpse.log`, or `%TEMP%\glimpse.log` when that folder cannot be made. Plain
text, one entry per event (an exception's stack trace runs on over several lines), each starting with the
local time (`14:03:27.512`). Every start appends
`==== Glimpse <version> started ====` and the arguments. When Glimpse starts and the log is over 5,000,000
bytes, it becomes `glimpse.old.log`, replacing the one before; there are never more than two. Unhandled
errors are logged as `UNHANDLED (<where>): <exception>`; the launch check (`build/verify-tool.ps1`) reads the
log for them.

### Start Menu shortcut

`Skyline Glimpse.lnk` in `%APPDATA%\Microsoft\Windows\Start Menu\Programs\MacCoss Lab, UW\`, created only when
you click *Add to Start Menu*. It points at `SkylineGlimpse.exe` in the folder Glimpse is running from, with
that folder as its working directory and the exe's icon. Each time Glimpse starts it re-points an existing
shortcut at the running exe, since Skyline moves its tools on every update
([skyline-tool.md](skyline-tool.md#standalone)). Delete the file to remove it.

### Report definitions added to Skyline

*Open document...* runs Skyline with `--report-add` and `--report-conflict-resolution=overwrite`, which adds
**Glimpse Files**, **Glimpse Transitions** and **Glimpse Peaks** to your Skyline report list. That list is a
Skyline setting, not part of any document; reopening a `.sky` overwrites the three with Glimpse's current
definitions. Remove them from Skyline's list of reports if you do not want them. On the live path the same
names are sent as inline definitions with each export.

### Temporary files

| File | Written by | Removed |
|------|-----------|---------|
| `%TEMP%\SkylineGlimpse\{files,transitions,peaks}-<pid>-<guid>.parquet` | Skyline, for the live path | As soon as Glimpse has read it |
| `%TEMP%\SkylineGlimpse\settings-<pid>.xml` | Skyline (`GetDocumentSettings`) | As soon as Glimpse has read it |
| `%TEMP%\SkylineGlimpse\sky-<pid>-<guid>\` with `Glimpse.skyr`, `glimpse.batch`, `files.parquet`, `transitions.parquet`, `peaks.parquet` | Glimpse and the headless Skyline, for a closed `.sky` | The whole folder, once the reports are read or the read fails |
| `run.hk.tmp`, `settings.json.tmp` | Glimpse | Renamed over the real file |

> A file left behind when Glimpse is killed mid-read stays in `%TEMP%\SkylineGlimpse`: nothing sweeps the
> folder at startup. Its contents are safe to delete when no Glimpse is running.

### Test data (developers only)

The tests read a few instrument files that are not in the repository. `tests/Glimpse.Tests/TestData.cs` finds
each in the local pwiz checkout, else in `%LOCALAPPDATA%\SkylineGlimpse\test-data` (or `GLIMPSE_TEST_DATA`),
else downloads it there once and checks its size and SHA-256. The installed tool never touches this folder.
See the README's [Test data](../README.md#test-data).
