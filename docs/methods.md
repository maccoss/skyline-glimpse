# Glimpse Methods Documentation

This page describes the computational methods in Skyline Glimpse: how it converts intensities to ions,
which parts of the Skyline document it reads, how it decides which peaks in a spectrum belong to which
document peptide, and how it builds its chromatograms, XICs, heatmaps and annotated spectra. It is meant as a
reference for manuscript methods sections and as technical documentation for users. Every number on this
page is the value in the code.

Other pages cover the rest:

- [`feature-finding.md`](feature-finding.md): the Hardklor and Kronik search (peptide-like signal), the
  charge-state summary, and the glycopeptide and phosphate-loss MS/MS flags.
- [`parameters.md`](parameters.md): every setting and its default.
- [`skyline-tool.md`](skyline-tool.md): the Skyline connection, reading the data file, and threads.
- [`file-formats.md`](file-formats.md): every file Glimpse reads or writes.

## Table of Contents

1. [Units](#units)
2. [Intensity Units and Ion Counts](#intensity-units-and-ion-counts)
3. [The Document Model](#the-document-model)
4. [Extraction Tolerances](#extraction-tolerances)
5. [Isolation Windows and the Isolation Scheme](#isolation-windows-and-the-isolation-scheme)
6. [Document Signal Assignment](#document-signal-assignment)
7. [Chromatograms and XICs](#chromatograms-and-xics)
8. [Heatmaps](#heatmaps)
9. [Spectrum Annotation](#spectrum-annotation)
10. [Library Match](#library-match)
11. [References](#references)

---

## Units

| Quantity | Unit | Source |
| -------- | ---- | ------ |
| Retention time | minutes | the scan start time of each spectrum |
| Injection time | milliseconds | the ion injection time of each spectrum; NaN when the file does not give one |
| m/z | Th (m/z) | as read |
| Tolerances | ppm, m/z or a resolving power | from the document's settings (see [Extraction Tolerances](#extraction-tolerances)) |
| Intensity | as recorded | ions/s for Orbitrap and Astral data |

Spectra are read in a single pass and seen in file order. Every computation that needs the peaks of every
spectrum (the intensity heatmaps, the document signals below) observes that same pass instead of reading the
file again; the document signals take a second pass only when the document's peaks for the file arrive after
it was read (see [Document Signal Assignment](#document-signal-assignment)). When vendor centroiding is on
(the *Centroid* box, on by default) and the reader can centroid, peaks are the vendor's centroids; a scan the
vendor library cannot centroid is read as stored. How the pass is read is in [`skyline-tool.md`](skyline-tool.md).

Each spectrum keeps a small header:

- **TIC**: the sum of the intensities of all its peaks, as read.
- **Base peak**: its most intense peak (m/z and intensity).
- **Isolation window** (MS2 and higher): lower bound = target - lower offset, upper bound = target + upper
  offset. The target is the isolation window target m/z, or the selected ion m/z when the file has no target.
  A window contains m/z values from its lower bound (inclusive) to its upper bound (exclusive), as in Skyline.
- **Analyzer**: the last mass analyzer of the scan's instrument configuration (the run's default
  configuration when the scan names none, else the file's only configuration). An `orbitrap` term is Orbitrap,
  `Astral` is Astral, any kind of `ion trap` is Ion trap, any other analyzer is Other; with no configuration or
  no analyzer term it is Unknown. A quadrupole that only isolates comes before the
  analyzer that measures, so it is never the one chosen.

---

## Intensity Units and Ion Counts

Glimpse shows intensities in one of two units: **Intensity** (as recorded) or **Ions**.

### Ion counts

An Orbitrap or Astral reports an ion arrival rate. Hsu et al. (2025, eq 2) relate it to the number of ions:

$$
I = \frac{\alpha N}{t}
$$

Where $I$ is the recorded intensity, $N$ the number of ions, $t$ the injection time and $\alpha$ a fixed
property of the analyzer (signal per ion). Glimpse converts each value with its own scan's injection time and
analyzer:

$$
N = \frac{I \cdot t_{ms}}{1000 \cdot \alpha}
$$

With $\alpha = 1$ this is Skyline's `LcPeakIonMetrics` convention, `intensity x injection time / 1000`.
Glimpse uses $\alpha = 1$ when the calibration table has no value for the scan's analyzer on this instrument,
or when the file does not name its instrument model.

Rules:

- **No injection time, no ion count.** A scan whose injection time is missing, NaN or not above zero has an ion
  count of NaN. Its point drops out of a chromatogram or XIC instead of being drawn with a guessed weight. A
  spectrum without an injection time is drawn in recorded intensity.
- **Convert last.** Sums (an XIC point, a scan's assigned signal) are formed in recorded intensity and then
  converted with that scan's injection time and α. Chromatograms, XICs and spectra convert through one
  function, `IntensityConversion.Convert`.
- **Per analyzer in heatmaps.** A heatmap cell can hold scans from more than one analyzer. The heatmap keeps
  $I \cdot t / 1000$ separately for each analyzer and divides each share by its own α (see
  [Heatmaps](#heatmaps)).

### The α table

The table starts with the values measured by Hsu et al. (2025, Table 1). The paper's prototype Astral Zoom is
listed as the commercial Orbitrap Astral Zoom, and its "Orbitrap Fusion" as the Orbitrap Fusion Lumos.

| Instrument | Astral | Orbitrap | Ion trap |
| ---------- | ------ | -------- | -------- |
| Orbitrap Astral Zoom | 1.31 | 10.30 | |
| Orbitrap Astral | 1.53 | 10.62 | |
| Orbitrap Exploris 480 | | 10.95 | |
| Orbitrap Ascend | | 9.40 | 0.98 |
| Orbitrap Fusion Lumos | | 15.44 | 1.09 |
| Stellar | | | 0.97 |

The instrument name is matched to the model the data file reports, ignoring case and leading or trailing
spaces. Only α values that are finite and above zero count. When two rows give the same instrument and
analyzer, the first is used. The table can be edited (see [`parameters.md`](parameters.md)).

---

## The Document Model

Glimpse reads the Skyline document as three reports, all with replicates not pivoted. How they are exported
(Parquet, culture, the closed-`.sky` path) is in [`skyline-tool.md`](skyline-tool.md). The algorithms on this
page use only the following.

### Transition report

One row per transition, no results:

| Column | Used for |
| ------ | -------- |
| `ProteinName`, `ProteinAccession`, `ProteinGene` | the protein |
| `PeptideSequence`, `PeptideModifiedSequenceMonoisotopicMasses` | the peptide (for example `PEPC[+57.021464]TIDE`) |
| `ModifiedSequenceMonoisotopicMasses` | the precursor's sequence, isotope label modifications included; parsed into masses for fragment m/z and the library lookup |
| `PrecursorCharge`, `PrecursorMz`, `IsotopeLabelType` | the precursor; label type `light` when empty |
| `FragmentIon`, `ProductCharge`, `ProductMz` | the transition |

A transition whose `FragmentIon` starts with `precursor` (`precursor`, `precursor [M+1]`, ...) is an MS1
isotope transition. Every other transition is an MS2 fragment transition. A row without a finite product m/z
adds no transition.

### Peak report

One row per precursor per replicate. From a running Skyline it is fetched for one data file when that file is
opened, filtered to its replicate; for a closed `.sky` it covers every replicate at once and also names each
row's file (`FileName`):

| Column | Used for |
| ------ | -------- |
| `ProteinName`, `PeptideModifiedSequenceMonoisotopicMasses`, `PrecursorCharge`, `IsotopeLabelType` | which precursor the row belongs to |
| `ReplicateName` | which file |
| `BestRetentionTime` | the apex (shown) |
| `MinStartTime`, `MaxEndTime` | the integrated peak: its start and end, in minutes |
| `DetectionQValue`, `LibraryDotProduct`, `IsotopeDotProduct` | shown for the focused peptide |

An integrated peak has boundaries when both times are finite and the end is not before the start. Every
algorithm below uses only precursors with boundaries in the open file. From a running Skyline, a replicate
that holds several data files gives a precursor one row per file with no column saying which file is which; when those rows differ,
the precursor gets no peak in that file rather than an arbitrary one.

### Result file report

`ReplicateName`, `FileName`, `FilePath`: the document's data files and their replicates.

### Document settings

Read from the live document's settings XML, or from the saved `.sky` file when that fails (always, for a
closed `.sky`):

| Setting (XML) | Glimpse field | Default when absent |
| ------------- | ------------- | ------------------- |
| `transition_full_scan` precursor analyzer, resolution, resolution m/z, selective extraction | MS1 extraction tolerance | 10 ppm |
| `transition_full_scan` product analyzer, resolution, resolution m/z, selective extraction | MS2 extraction tolerance | 10 ppm |
| `transition_full_scan/isolation_scheme` | DIA isolation scheme | none |
| `transition_libraries` `ion_match_tolerance` and its unit | library ion match tolerance | 0.05 m/z |
| `peptide_libraries` file names | the spectral library | none |

### One molecule, several proteins

A peptide listed under several proteins appears in the document once per protein. Glimpse treats the copies
as one molecule wherever it measures signal: in the spectrum, the copies are one candidate (same modified
sequence, charge and label type, first copy kept); in the document pass, copies with the same integrated peak
are measured once and share one XIC. Copies Skyline integrated differently are kept apart there.

---

## Extraction Tolerances

An extraction window is centered on the target m/z $m$. Its full width follows Skyline's
`TransitionFullScan.GetFilterWindow`, by way of Skyline-PRISM's `ProductMassTolerance`. With $R$ the resolution
setting, $m_R$ the m/z at which a resolving power is specified, and $r = 1$ with selective extraction, else
$r = 2$:

| Analyzer setting | Full width at $m$ | Meaning |
| ---------------- | ----------------- | ------- |
| `centroided` | $m \cdot 2R / 10^6$ | $\pm R$ ppm |
| `qit` | $R \cdot r$ | a fixed width in m/z |
| `tof` | $m \cdot r / R$ | resolving power $R$ |
| `orbitrap` | $m^{3/2} \cdot r / (R \sqrt{m_R})$ | resolving power $R$ at $m_R$ |
| `ft_icr` | $m^2 \cdot r / (R \, m_R)$ | resolving power $R$ at $m_R$ |

The window is $[m - w/2, \; m + w/2]$, both ends included. A setting with no analyzer or no usable resolution (missing,
not above zero, or an Orbitrap or FT-ICR setting without $m_R$) falls back to the 10 ppm default. The library ion match tolerance is
$\pm$ its value in ppm when its unit is ppm, else $\pm$ its value in m/z.

Which tolerance applies where:

| Where | MS1 | MS2 |
| ----- | --- | --- |
| Document pass (assigned signal, XICs, heatmaps) | MS1 extraction tolerance | MS2 extraction tolerance |
| Spectrum, *Document transitions* | MS1 extraction tolerance | MS2 extraction tolerance |
| Spectrum, *Library ions* or *All ions* | MS1 extraction tolerance | library ion match tolerance |
| Library dot product | | library ion match tolerance |

---

## Isolation Windows and the Isolation Scheme

An MS2 scan's precursors are the document precursors whose m/z lies in the range Skyline extracts from that
scan. Glimpse ports this from Skyline (`SpectrumFilter.CalcDiaIsolationValues` and
`IsolationScheme.GetIsolationWindow`). With $c$ the scan's isolation target (the window's center when the file
has none) and $W$ its full width:

| Document's isolation scheme | Precursor m/z range extracted from the scan |
| --------------------------- | ------------------------------------------- |
| none (DDA, or no scheme) | the scan's own isolation window |
| special handling `All Ions` or `MSe` | every m/z |
| special handling `Overlap`, `Overlap Multiplexed` or `Fast Overlap` | the scan's own isolation window (Glimpse does not demultiplex) |
| a precursor filter width $f$ | $[c - w/2, \; c + w/2)$ with $w = \min(f, W)$ |
| left and right filters $f_L$, $f_R$ | $[c + f_R - w, \; c + f_R)$ with $w = \min(f_L + f_R, W)$ |
| prespecified windows | the scheme window for this scan (below); nothing when none matches |
| results only, with margin $g$ | $[c - (W - 2g)/2, \; c + (W - 2g)/2)$ |

The scheme window for a scan: when the scheme's windows name targets, the window whose target is within
0.055 m/z of the scan's target (Skyline's default instrument m/z match tolerance); otherwise the window that
contains the scan's target with its center nearest it. A precursor in a window's margin (outside its start
and end) is not extracted from that window, so where margins are what make two acquired windows overlap, a
precursor in the overlap is extracted from one of them only.

Ranges include the low end and exclude the high end.

---

## Document Signal Assignment

`DocumentSignalObserver` rides on the pass over a data file and measures, for that file, everything that
depends on the document: the signal document peptides claim in each spectrum, each precursor's MS1 and MS2
XIC, and the document heatmaps. It runs on the first pass when the document is already loaded, else on a
second pass; changing the document or the MS1 isotope setting measures the file again.

### What a precursor claims

A precursor takes part only in a file where it has an integrated peak with boundaries $[t_{start}, t_{end}]$
and a finite m/z.

| | MS1 scans | MS2 scans |
| - | --------- | --------- |
| Targets | its MS1 isotope transitions; M, M+1 and M+2 when it has none | its fragment transitions (every non-precursor transition) |
| Target m/z | Skyline's product m/z for each isotope transition; for M+k without transitions, $m_{prec} + k \cdot 1.00335483778 / z$ | Skyline's product m/z |
| Window | MS1 extraction tolerance around each target | MS2 extraction tolerance around each target |
| Scans | every MS1 scan | MS2 scans whose extracted precursor range contains $m_{prec}$ |
| XIC points | scans from $t_{start} - 1$ to $t_{end} + 1$ min | the same |
| Claims | scans from $t_{start}$ to $t_{end}$ (inclusive) | the same |

In each scan, the precursor's XIC point is the sum, over its windows, of the intensities of **every** peak
inside the window (a peak inside two of its windows is added twice to the XIC point, but claimed once). Inside its integrated peak it also **claims** each of those peaks. The XIC extends 1 minute past the
integrated peak on each side so the peak can be seen in context; signal there is not claimed.

A precursor with no fragment transitions has no MS2 XIC, and one with no MS1 windows has no MS1 XIC.

### Each peak counted once

A spectrum's **assigned signal** is the sum of the intensities of the peaks at least one precursor claimed,
each peak once however many precursors claim it:

$$
A_s = \sum_{i \in \text{claimed}(s)} I_{s,i}
$$

This is Skyline-PRISM's ion-accounting rule. Two precursors whose windows catch the same peak, or a peptide
listed under two proteins, never count that peak twice, so $A_s \le \text{TIC}_s$. Each precursor also
records which peaks it claimed (scan, position in the scan, intensity and m/z), so a trace summed over any
selection of precursors can apply the same rule (see [Chromatograms and XICs](#chromatograms-and-xics)).

The status line reports the run's assigned fraction per MS level, $\sum_s A_s / \sum_s \text{TIC}_s$ over the
MS1 scans and over the MS2 scans.

### MS1 isotopes past the document's

Skyline extracts the MS1 isotopes its *Isotope peaks included* setting names (typically M to M+2). With the
MS1 isotope extension on (off by default, see [`parameters.md`](parameters.md)), a precursor also claims the
isotopes after the document's last one while their signal is there:

1. The precursor's neutral monoisotopic mass is $M = (m_{prec} - \text{sign}(z) \cdot 1.00727646688) \cdot |z|$.
2. Hardklor's averagine of that mass, with Glimpse's isotope model (pwiz isotope tables, 13C at 1.084%, peaks
   spaced 1.00286864 Da, Monocle's averagine spacing; see [`feature-finding.md`](feature-finding.md)), gives the isotopes M+k expected at 1% or more of the most
   abundant isotope (Hardklor's cutoff).
3. The candidates are those with $k$ above the document's last isotope, at
   $m_{prec} + \Delta m_k / |z|$, where $\Delta m_k$ is the model's mass shift of M+k.
4. In each MS1 scan, nothing is added unless the document's last isotope has a peak within the MS1 tolerance.
   Then the candidates are taken in order, each claimed while it has a peak within tolerance, stopping at the
   first that has none.

The extra isotopes add to the precursor's MS1 XIC and to the assigned signal, and color their peaks in the
spectrum. Only the monoisotopic peak is labeled.

### Peptides per spectrum

For each MS2 scan, the number of precursor molecules whose m/z is in the scan's extracted range and whose
integrated peak contains the scan's retention time. Copies of a peptide with the same integrated peak count
once.

---

## Chromatograms and XICs

### Whole-run traces

| Trace | Value per scan |
| ----- | -------------- |
| TIC | the scan's TIC |
| Base peak | the intensity of the scan's most intense peak |
| Assigned | the scan's assigned signal $A_s$ |

Each is drawn over the scans of one filter: MS1, MS2 (all windows), all scans, or the MS2 scans of one
isolation window (windows matched to 0.001 m/z; a run with more than 500 distinct windows does not list them
one by one). In Ions, each point is converted with its scan's injection time and α, and a scan without an
injection time is left out. The Assigned trace uses the same scans as the TIC, so the gap between the two is
unassigned signal.

### Per-precursor XICs

The document pass gives each precursor two XICs (MS1 isotopes and MS2 fragments), one point per scan as
described above, in recorded intensity. The chromatogram shows one of the two (*MS2 fragments* or *MS1
precursor*) for the selected peptides. An MS2 XIC takes its points from every isolation window the precursor
is extracted from.

### XIC modes

| Mode | Traces |
| ---- | ------ |
| Per peptide | one trace per precursor (each charge state and label type), named as the spectrum names it, with its protein: `WYNLAIGSTC[+57]PWLK 2+ (protein)` |
| Per protein | one trace per protein, summing all of its selected peptides' precursors |
| Summed | one trace summing every selected peptide's precursors |

A peptide listed under several proteins is one trace in *Per peptide* and *Summed* (the first copy is kept).
In *Per protein* each protein keeps its own copy, so each protein's trace is whole. Within any trace, copies of
the same precursor (modified sequence, charge, label type) count once.

Until a mode is picked, a selection of any size gets *Per peptide*.

### Combining precursors

**Inside the integration boundaries** (the default; Settings, Chromatogram). Each precursor contributes only its claimed peaks, from scans between its
own integration boundaries. A trace that combines several precursors takes the union of their claims: each
claimed peak (identified by scan and position in the scan) is added once. Scans inside a precursor's
integrated peak where it claimed nothing are zero, so the trace returns to baseline between peaks.

The union is formed separately for each series of scans: the MS1 scans, or the scans of one isolation window
(window bounds rounded to 0.001 m/z). Series come from different scans at different times in the cycle (a
peptide's 2+ and 3+ in two windows), so they are added on a common time grid rather than scan by scan, which
would alternate between one window's value and the other's.

**With the minute around each peak.** Each distinct precursor's whole XIC (its integrated peak plus 1 minute on each side)
is summed on the time grid. Copies of a shared peptide no longer add up, but two precursors whose windows
catch the same peak can.

### Points and the time grid

A trace's points are converted to the chosen units scan by scan. When two points fall at the same or a
decreasing retention time (overlapping isolation windows give two points per cycle at nearly the same time),
the second is added to the first, so the trace stays monotonic in time.

Traces sampled at different times are summed on a common grid:

1. **Step.** Half the median spacing of the MS1 scans (sampled every $\max(1, \lfloor n_{MS1}/500 \rfloor)$th
   gap). Without at least 3 MS1 scans or a positive median: the run's span / 4000, or 0.01 min.
2. **Grid.** From the earliest to the latest time of any trace, $n = \max(2, \text{round}((t_1 - t_0)/\text{step}) + 1)$
   points, the step adjusted so a whole number of steps spans the range exactly.
3. **Sum.** Each trace is linearly interpolated onto the grid points inside its own time range and is zero
   outside it, so short peak-window XICs add up without inventing signal between them. A one-point trace adds
   to its nearest grid point.

### Colors

Each peptide has one color in the XICs, the spectrum and the legend (see [Spectrum Annotation](#spectrum-annotation)).
In *Per peptide*, a peptide's first precursor takes the peptide's color and each further precursor is mixed
toward white by $\min(0.6, \; 0.3 \cdot \text{rank})$, so a peptide's 2+ and 3+ are told apart and still read as
one peptide.

### Time axis

While the TIC, base peak, assigned or another whole-run trace is drawn, the time axis spans the whole run,
first scan to last. XICs drawn alone, for a selection of at most 50 traces, are zoomed to their span, padded on
each side by 10% of the span or 0.2 min, whichever is larger, within the run.

---

## Heatmaps

Heatmaps are m/z (rows) by retention time (columns). The intensity heatmaps are built on the file's pass, the
document heatmaps on the document pass, with the same grid:

| Property | Value |
| -------- | ----- |
| Row height | 1 m/z; row $r = \lfloor m/z \rfloor$ |
| Columns | $\min(2000, \text{number of spectra})$ |
| Column width | $(t_{last} - t_{first}) \cdot 1.000001 / \text{columns}$ (a hair wider, so the last scan lands in the last column) |
| m/z limit | peaks above 6000 m/z, and MS2 windows reaching above it, are ignored (intensity heatmaps) |

A cell with no data is NaN and drawn transparent. When two observed cells in the same row are at most 3 times
the grid's typical gap apart (the median distance between consecutive observed cells in a row, sampled over
about 64 rows), the empty cells between them take the value of the left one. This fills the columns narrower
than an acquisition cycle.

### Intensity

- **MS1.** Each MS1 scan's peaks are summed into their m/z rows. A cell is the mean of that sum over the MS1
  scans in its column. A column with MS1 scans but no peak in a row is a real zero; a column with no MS1 scan
  is NaN.
- **MS2.** Each MS2 scan adds its TIC to every row its isolation window covers (from
  $\lfloor \text{lower} \rfloor$ to $\lfloor \text{upper} - 10^{-9} \rfloor$). A cell is the mean over the scans
  that touched it, so a DIA scheme draws as bands, DDA as short ticks at each precursor, and overlapping windows
  average.
- **Ions.** The same means are kept for $I \cdot t / 1000$, separately for each analyzer, over the scans with
  an injection time. The ion heatmap is the sum of the analyzers' shares, each divided by its α.

### Assigned fraction

- **MS1.** Per cell, the mean claimed signal in that m/z row over the column's MS1 scans divided by the mean
  total signal in that row (0 where the total is 0). Both means are over the same scans, so this is the
  fraction of the row's signal in that column that document peptides claim.
- **MS2.** Per scan, $A_s / \text{TIC}_s$ (0 when the TIC is 0), painted across the rows of the scan's
  isolation window; a cell is the mean over the scans that touched it.

### Peptides per spectrum

MS2 only (choosing it moves the level to MS2). Each MS2 scan's [peptide count](#peptides-per-spectrum) is
painted across the rows of its isolation window; a cell is the mean over the scans that touched it.

### Color scales

| Value | Colormap | Scale |
| ----- | -------- | ----- |
| Intensity, linear (default) | Viridis | 0 to the 95th percentile of the cells with signal; brighter cells saturate |
| Intensity, log | Viridis | $\log_{10}(1 + \max(0, v))$, full range |
| Assigned fraction | Turbo | linear, full range |
| Peptides per spectrum | Turbo | linear, full range |

The 95th percentile is taken over the cells that are finite and above zero, by nearest rank: the
$\lceil 0.95 \, n \rceil$-th smallest of the $n$ values. Without it a handful of very intense peaks would set the
top of the scale and leave everything else dark. Only intensity offers a log scale: the assigned fraction runs
from 0 to 1 and the peptide counts from a few to a few tens.

---

## Spectrum Annotation

A spectrum is annotated on its own when it is shown, with `SpectrumCandidates` and `SpectrumAnnotator`. The
annotation uses the same document, tolerances and isolation scheme as the document pass, but it matches ions
differently (see [Annotation and assigned signal compared](#annotation-and-assigned-signal-compared)).

### Candidates

The precursors in a spectrum are those with an integrated peak in this file that contains the scan's
retention time (boundaries included, not widened) and, for MS2, whose m/z is in the range extracted from the
scan ([Isolation Windows](#isolation-windows-and-the-isolation-scheme)). Copies of one molecule (modified
sequence, charge, label type) are one candidate, the first copy kept. A peptide picked by clicking its XIC is
always a candidate in the spectra that follow, in MS2 when the scan's isolation window contains its m/z, even
outside its integrated peak.

### Ions looked for

| Spectrum | Label source | Ions | Tolerance |
| -------- | ------------ | ---- | --------- |
| MS1 | any | the precursor's MS1 isotopes (as in the document pass), then the [extension](#ms1-isotopes-past-the-documents) when on | MS1 extraction |
| MS2 | Document transitions | the precursor's fragment transitions at Skyline's m/z | MS2 extraction |
| MS2 | All ions (default) | every fragment of the selected types and charges, plus the precursor | library ion match |
| MS2 | Library ions | the *All ions* fragments that have a library peak within tolerance, plus the precursor | library ion match |

Details:

- **Types and charges.** Types a, b, c, x, y, z, z• and z'; charges 1+ to 4+. The default is b and y at 1+ and
  2+. A fragment charge above the precursor's charge is skipped, as Skyline does. Fragments of every length
  from 1 to $n - 1$ residues are generated.
- **The precursor** (on by default) is looked for at the precursor's m/z, labeled `p` followed by one `+` per
  charge.
- **Reconciliation.** For *All ions* and *Library ions* the modified sequence is parsed into masses. When it
  cannot be (a modification written as a name rather than a mass, an unknown residue), or when the parsed
  sequence's precursor m/z differs from Skyline's by more than 10 ppm, the precursor falls back to its document
  transitions and is marked as not reconciled. *Library ions* also falls back to the document transitions when
  the precursor has no library spectrum. A fallback looks for the document's fragment transitions only (no
  precursor ion), still at the library ion match tolerance.

### Fragment masses

From the modified sequence's residue masses (modifications included; an N-terminal modification is folded
into the first residue), with $P_k$ the sum of the first $k$ residues and $S_k$ the sum of the last $k$:

| Ion | Neutral mass |
| --- | ------------ |
| a | $P_k - \text{CO}$ |
| b | $P_k$ |
| c | $P_k + \text{NH}_3$ |
| x | $S_k + \text{H}_2\text{O} + \text{CO} - 2\text{H}$ |
| y | $S_k + \text{H}_2\text{O}$ |
| z | $S_k + \text{H}_2\text{O} - \text{NH}_3$ |
| z• | $S_k + \text{H}_2\text{O} - \text{NH}_3 + \text{H}$ |
| z' | $S_k + \text{H}_2\text{O} - \text{NH}_3 + 2\text{H}$ |

$$
m/z = \frac{M_{neutral} + z \cdot m_p}{z}
$$

Precursor m/z is $(\sum \text{residues} + \text{H}_2\text{O} + z \cdot m_p)/z$. The masses, the values Skyline and
pwiz use:

| Constant | Value (Da) |
| -------- | ---------- |
| Proton $m_p$ | 1.00727646688 |
| H | 1.00782503207 |
| H2O | 18.0105646863 |
| NH3 | 17.02654910101 |
| CO | 27.99491461956 |
| Isotope spacing (13C - 12C) | 1.00335483778 |

Residue masses are the standard monoisotopic values for the 20 amino acids plus U (150.95363555) and O
(237.14772677).

### Matching

For each ion, the tolerance window around its m/z is searched and the **most intense** peak in it is the match
(one peak per ion). The match records its error in ppm, $(m_{obs} - m_{theo}) / m_{theo} \cdot 10^6$. A peak
can match ions of several precursors and several ions of one precursor.

Per precursor:

| Quantity | Definition |
| -------- | ---------- |
| Ions | ions looked for (the extension's isotopes count as they are looked for) |
| Matched | ions that matched a peak |
| Explained signal | sum of the intensities of the distinct peaks it matched (a shared peak counts for each owner) |
| Unshared signal | of that, the peaks no other precursor matched |

Per spectrum, each peak counted once:

$$
\text{assigned fraction} = \frac{\sum_{i \text{ matched}} I_i}{\sum_i I_i}
$$

Precursors are listed by explained signal, highest first, then those that matched nothing.

### Labels

| Spectrum | Label |
| -------- | ----- |
| MS2 | the ion's name: `y7`, `b4++`, `z•5`, `p++`; a document transition is labeled with Skyline's fragment ion name plus one `+` per charge above 1 (so a neutral loss or custom ion keeps Skyline's name) |
| MS1 | only the monoisotopic peak, with the peptide and charge: `AGYVLHR 2+`, with the label type when it is not light (`ACK heavy 2+`). The other isotopes are colored but not labeled |

Modification masses in labels are rounded to the nearest dalton (`C[+57]`). A peak with more than one match
shows its first label followed by `*`; with every ion of a shared peak shown (Settings, Spectrum), every distinct label joined by `/`.

### Colors

| Peak | Color |
| ---- | ----- |
| matched by one precursor | its peptide's color |
| matched by more than one precursor (none focused; a peptide's 2+ and 3+ count as two) | navy (#26348a) |
| matched, while another peptide is focused | its color (or navy) 70% of the way to white |
| unassigned | grey (#9a9a9a) |
| peptide-like envelope no document peptide explains | black (see [`feature-finding.md`](feature-finding.md)) |

Peptide colors come from a 16-color palette: Tableau 10 without its grey and its pink, then eight darker hues.
No peptide is drawn grey or black, nor pink or magenta (the default color of a glycopeptide's oxonium and glycan Y ions),
nor a pale tint, so a label in its color reads on white. A selection of up to 16 peptides takes the palette in
selection order, so its peptides never share a color. Other peptides take the palette entry given by the FNV-1a
hash of `protein name/modified sequence` modulo 16, which does not change from run to run.

### Legend

One row per precursor in the spectrum:

```
<modified sequence> <charge>+  <explained signal / spectrum signal>  (<matched>/<ions>)
```

Its tooltip adds the protein, the unshared share and the library dot product. The header gives the number of
peptides, the spectrum's assigned fraction (each peak once) and the number of assigned peaks. Because a shared
peak counts toward each of its owners, the rows' shares can add up to more than the header's fraction.

### Annotation and assigned signal compared

The spectrum's assigned fraction and the Assigned trace at the same scan measure related but different
things:

| | Document pass (Assigned trace, XICs, heatmaps) | Spectrum annotation |
| - | --------------------------------------------- | ------------------- |
| MS2 ions | the document's fragment transitions | depends on the label source; *All ions* by default |
| MS2 tolerance | MS2 extraction tolerance | MS2 extraction tolerance for *Document transitions*, else the library ion match tolerance |
| Peaks per ion | every peak in the window | the most intense peak in the window |
| Precursor ion in MS2 | not looked for | looked for (on by default) |

With *Document transitions*, no peptide picked from an XIC, and centroided data where each window holds at most
one peak, the two agree.

---

## Library Match

### Library

Glimpse opens the document's first BiblioSpec library (`.blib`) found on disk: each `.blib` file name in the
document settings, as given when it is a full path, then the same name in the document's folder; failing those, a `.blib` named after
the document. Only the library metadata is read on opening. A spectrum's peaks are read the first time it is
needed and kept.

Entries are matched to precursors on a key of sequence plus each modified position's mass delta rounded to
0.01 Da, and the charge. Skyline writes `C[+57.021464]` and BiblioSpec `C[+57.02146]`, so masses are compared to
0.01 Da. The precursor's own modified sequence is used, isotope labels included, so a heavy precursor finds the
heavy spectrum. When a library holds several entries for one key, the first is kept. Library intensities are
divided by the most intense peak (most intense = 1) and the peaks sorted by m/z.

### Dot product

For an MS2 spectrum whose precursor has a library spectrum with peaks, Glimpse computes a normalized dot
product of square-root intensities against the spectrum on screen. For each library peak $i$, $e_i$ is the
square root of its intensity and $o_i$ the square root of the intensity of the most intense spectrum peak within
the library ion match tolerance of its m/z (0 when there is none):

$$
\text{dotp} = \frac{\sum_i o_i e_i}{\sqrt{\sum_i o_i^2 \cdot \sum_i e_i^2}}
$$

The sum runs over every library peak, not only the ions labeled. It is undefined (not shown) when either sum of
squares is 0. It appears in the legend's tooltip and as *dotp vs this spectrum* in the Properties panel, next to
the library dot product Skyline reports for the integrated peak (*Library dotp (Skyline)*, from the peak report).

---

## References

1. MacLean B, Tomazela DM, Shulman N, Chambers M, Finney GL, Frewen B, Kern R, Tabb DL, Liebler DC, MacCoss MJ
   (2010). Skyline: an open source document editor for creating and analyzing targeted proteomics experiments.
   *Bioinformatics* 26(7):966-968.

2. Schilling B, Rardin MJ, MacLean BX, Zawadzka AM, Frewen BE, Cusack MP, Sorensen DJ, Bereman MS, Jing E,
   Wu CC, Verdin E, Kahn CR, MacCoss MJ, Gibson BW (2012). Platform-independent and label-free quantitation of
   proteomic data using MS1 extracted ion chromatograms in Skyline: application to protein acetylation and
   phosphorylation. *Molecular & Cellular Proteomics* 11(5):202-214.

3. Egertson JD, MacLean B, Johnson R, Xuan Y, MacCoss MJ (2015). Multiplexed peptide analysis using
   data-independent acquisition and Skyline. *Nature Protocols* 10(6):887-903.

4. Hsu C, Shulman N, Stewart HI, et al. (2025). Evaluation of a prototype Orbitrap Astral Zoom mass
   spectrometer for quantitative proteomics—beyond identification lists. *Journal of Proteome Research* 24(11):5742-5754.
   doi:10.1021/acs.jproteome.5c00593. (Ion calibration α: eq 2 and Table 1.)

5. Frewen BE, Merrihew GE, Wu CC, Noble WS, MacCoss MJ (2006). Analysis of peptide MS/MS spectra from
   large-scale proteomics experiments using spectrum libraries. *Analytical Chemistry* 78(16):5678-5684.
   (BiblioSpec.)

6. Chambers MC, Maclean B, Burke R, et al. (2012). A cross-platform toolkit for mass spectrometry and
   proteomics. *Nature Biotechnology* 30(10):918-920. (ProteoWizard.)

7. Hoopmann MR, Finney GL, MacCoss MJ (2007). High-speed data reduction, feature detection, and MS/MS spectrum
   quality assessment of shotgun proteomics data sets using high-resolution mass spectrometry. *Analytical
   Chemistry* 79(15):5620-5632. (Hardklor; its averagine model and 1% isotope cutoff are used by the MS1
   isotope extension.)

8. Senko MW, Beu SC, McLafferty FW (1995). Determination of monoisotopic masses and ion populations for large
   biomolecules from resolved isotopic distributions. *Journal of the American Society for Mass Spectrometry*
   6(4):229-233. (Averagine.)

9. Skyline-PRISM: [github.com/maccoss/skyline-prism](https://github.com/maccoss/skyline-prism). The
   ion-accounting rule (each peak counted once), the `ProductMassTolerance` transcription of Skyline's
   extraction windows, and the Turbo colormap for sparse heatmap values.

10. Smith N, van der Walt S (2015). A better default colormap for matplotlib (Viridis). SciPy 2015.

11. Mikhailov A (2019). Turbo, an improved rainbow colormap for visualization. Google AI Blog.
