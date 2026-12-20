# Feature finding: the signal Glimpse finds without the document

This page explains how Glimpse finds peptide-like signal in a run with no help from the Skyline document:
isotope envelopes in each spectrum (a C# port of Hardklor), envelopes linked across scans into persistent
features (Kronik), the Peptide-like trace and spectrum labels built from them, the charge-state summary, and
the glycopeptide and phosphate-loss flags on MS/MS spectra. Every number here comes from the code; the source
file and line are given so each one can be checked.

Implementation: `src/Glimpse.Features` (the Hardklor port in `Hardklor/`, `Kronik.cs`, `PeptideLikeObserver.cs`,
`ChargeStateSummary.cs`, the `.hk` cache in `HkFile.cs` and `HkStore.cs`, the MS/MS flags in `Msms/`), the isotope
model in `src/Glimpse.Pwiz/PwizEnvelopeModel.cs`, and the scan pass it rides on in `src/Glimpse.Core/Scans`.

Other pages: [methods.md](methods.md) (how document peptides claim signal, units and ion counts),
[parameters.md](parameters.md) (every setting), [skyline-tool.md](skyline-tool.md) (running inside Skyline),
[file-formats.md](file-formats.md#runhk) (the `.hk` column schema).

---

## 1. Peptide-like signal: what it measures and why

A run's signal falls into three nested parts, drawn as three traces on the Chromatogram tab:

| Trace | What it sums, per scan | Needs the document |
|---|---|---|
| **TIC** | Every peak. | No |
| **Peptide-like** | The peaks of isotope envelopes that persist across scans: signal that looks like peptides. | No |
| **Assigned** | The peaks document peptides claim inside their integrated peaks (see [methods.md](methods.md)). | Yes |

The gap between Peptide-like and Assigned is signal that looks like peptides but that no document peptide
explains. The gap between the TIC and Peptide-like is signal there is little chance to identify (singly charged
contaminants, noise, unresolved ions).

A peak is peptide-like when it belongs to an isotope envelope that:

1. matches the isotope distribution of an averagine peptide of its mass and charge (Hardklor, Section 2), and
2. is found again, at the same charge and mass, in nearby scans of the same series (Kronik, Section 4).

The search runs during the one pass over the file (Section 2.6). After the pass it links the envelopes and draws
the trace (Section 5). The result is saved as a `.hk` file beside the raw file, so the next open skips the
search (Section 6).

---

## 2. Isotope envelopes in one spectrum: the Hardklor port

`HardklorFinder` (`Hardklor/HardklorFinder.cs`) is a port of Hardklor's Version2 algorithm with the Quick charge
algorithm, the configuration Skyline runs for its own feature detection. It ports `QuickHardklor`, `QuickCharge`,
`MatchSubSpectrum`, `PeakMatcher`, `PeakMatcherB`, `CheckForPeak`, `RefineHits`, `LinReg` and `BinarySearch` from
Skyline's fork (`pwiz_tools/Skyline/Executables/Hardklor/Hardklor/CHardklor2.cpp`) (`HardklorFinder.cs:8-13`).
File reading, output, centroiding, `averagine_mod` variants and the Version1 algorithms are left out.

### 2.1 Settings and defaults

The defaults in `HardklorSettings` (`Hardklor/HardklorSettings.cs:23-73`) are the configuration Skyline's
`HardklorSearchEngine.cs` writes:

| Setting | Hardklor key | Default | Source |
|---|---|---|---|
| Analyzer (peak-width model) | `instrument` | Orbitrap | `HardklorSettings.cs:43` |
| Resolution at m/z 400 | `resolution` | 60,000 | `HardklorSettings.cs:49` |
| Lowest charge | `charge_min` | 1 | `HardklorSettings.cs:52` |
| Highest charge | `charge_max` | 7 | `HardklorSettings.cs:55` |
| Correlation threshold | `correlation` | 0.98769 (from idotp 0.9) | `HardklorSettings.cs:61` |
| Envelopes kept within 0.5 m/z | `depth` | 2 | `HardklorSettings.cs:64` |
| Highest model m/z | `molecule_max_mz` | 5000 | `HardklorSettings.cs:67` |
| Report the distribution area | `distribution_area` | on | `HardklorSettings.cs:73` |

Skyline sets a minimum isotope dot product (idotp, a normalized contrast angle); Hardklor wants a cosine
correlation. The conversion is Skyline's: `correlation = cos((1 - idotp) * pi / 2)` (`HardklorSettings.cs:79-80`).
An idotp of 0.9 gives 0.98769; 0.85 gives 0.97237.

Glimpse's own defaults (Settings, Peptide-like; `src/Glimpse.Plotting/GlimpseSettings.cs`) differ from Skyline's in
one place: the minimum idotp is **0.85**, not 0.9 (`GlimpseSettings.cs:125`). The highest charge is 7
(`:111`, range 1-10, `:158`) and the depth 2 (`:117`, range 1-10). The idotp is clamped to 0.5-0.99 (`:163`).
The app applies these three to `HardklorSettings.Default` (`src/Glimpse.App/MainWindow.xaml.cs:392-397`).

Skyline's other Hardklor keys have no effect on Version2 and have no setting: `signal_to_noise`, `sn_window`,
`static_sn`, `sensitivity`, `mz_window` and `max_features` are read only by Version1; smoothing, boxcar averaging
and `mz_min`/`mz_max` are off (`HardklorSettings.cs:28-33`).

### 2.2 Peak width per analyzer

Hardklor's peak width (FWHM) depends on the analyzer (`HardklorSettings.cs:85-91`, `CHardklor2::CalcFWHM`):

| Instrument | FWHM at m/z *x* | At m/z 400 with the setting below |
|---|---|---|
| Orbitrap | *x*^1.5 / (20 × R) | 0.0067 (R = 60,000) |
| TOF | *x* / R | 0.0050 (R = 80,000) |
| QIT | R / 5000 | |
| FT-ICR | *x*² / (400 × R) | |

One run can mix analyzers (an Orbitrap Astral records MS1 in the Orbitrap, MS2 in the Astral).
`AnalyzerEnvelopeFinder` (`AnalyzerEnvelopeFinder.cs:43-48`) picks the peak width per scan:

- **Orbitrap, or any analyzer Glimpse does not know:** Orbitrap model, 60,000 at m/z 400 (Skyline's).
- **Astral:** TOF model, a constant 80,000.
- **Ion trap:** not searched. An ion trap (a Stellar, a Tribrid's linear ion trap) cannot resolve the isotopes of
  multiply charged ions.

Analyzers with the same settings share one finder and its model library (`AnalyzerEnvelopeFinder.cs:58`). The
user's charge, depth and correlation settings apply to both; only the instrument and resolution are replaced.

### 2.3 The algorithm, step by step

`Find` takes one centroided spectrum (m/z ascending) and returns its envelopes in order of base peak m/z. The
steps below are `Run.Execute` (`HardklorFinder.cs:480-729`).

**Step 1: Set up.** The intensities are copied as `float`, three times: a working copy that envelopes are
subtracted from, the original, and a scratch copy for re-solving overlaps (`:470-477`). The lowest intensity of
at least 1 becomes the stop point, "to avoid overfitting partial noise peaks" (`:491-496`). Every peak above 0
goes on a max-heap (`:498-499`).

**Step 2: Take the most intense remaining peak.** Pop the heap until an entry is current and below the last peak
taken (`:513-524`). Stop when it falls below the stop point (`:525`). The C++ scans every peak for the maximum;
the heap gives the same answer (largest intensity below the last one, lowest index on ties, `:1052`) without the
scan (`HardklorFinder.cs:17-18`).

**Step 3: Guess its charges (QuickCharge, `:116-156`).** Look right of the peak, up to 1.1 m/z away, at peaks with
at least a quarter of its intensity. For each, 1/Δm/z rounded to the nearest whole number is a charge when the
fractional part of 1/Δm/z is not between 0.2 and 0.8 and the charge lies in the charge range. If nothing on the right gives a charge, the peak gets none. Otherwise the
left side adds its charges too. Charges are tried in ascending order.

**Step 4: Fit a model at each charge.** The model is the library envelope for that charge and the peak's 5 m/z bin
(Section 3.2). The model's three most abundant isotopes are aligned in turn to the observed peak (`:546-575`). For
each alignment:

- The match window is the model's m/z range ± 0.1 (`:586-587`).
- **CheckForPeak** (`:735-794`): the observed peak nearest the model's base peak must lie within one FWHM and
  must not already be the base peak of an envelope found earlier. Otherwise skip this alignment.
- **PeakMatcher** (`:205-301`), tolerance FWHM / 2: each model isotope takes the nearest observed peak within
  the tolerance. An expected isotope above 50% of the model's base peak with no match counts as an observed zero
  (`:254`), and matching stops there once the model's base peak (100%) has been reached (`:218`, `:259`). A matched peak below 0.1 counts as zero
  (`:269`). The correlation is the cosine between model and observed intensities (`LinReg`, `:97-109`), and 0 with
  fewer than 2 matched peaks (`:284`). While the correlation is below 0.90 and more than 2 peaks match, trailing
  isotopes below 50% are dropped, and the drop is kept when it raises the correlation (`:288-298`).

**Step 5: Re-solve an overlap.** When an isotope above 50% lands on the base peak of an earlier envelope
(`:265-268`), that earlier envelope is solved again on its own peaks with this model's share subtracted
(`MatchSubSpectrum`, `:808-897`, which aligns the model's base peak and its two neighbors and stops at the first
missing isotope, `PeakMatcherB`, `:308-382`). If the re-solved envelope's correlation plus 0.025 beats its old one
(`:631`), this model is matched again against a copy of the spectrum whose peaks in the earlier envelope's range
hold their original intensity plus what the re-solve left of them (`:633-648`). The re-solved pair is kept when
that raises this model's correlation (`:649-655`), and, if this fit is accepted, the earlier envelope's charge,
mass, intensity, area and correlation are replaced (`:682-691`).

**Step 6: Pick the best fit.** A fit counts only when its correlation is above the threshold. It replaces the best
fit so far when its correlation plus `0.025 × (matches - best matches) / best matches` beats the best fit's
correlation (`:660-661`; nothing is added while there is no best fit). More matched isotopes earn a bonus and fewer
a penalty, so a longer envelope can beat a slightly better short one.

**Step 7: Accept it and subtract it.** The best fit becomes an envelope (`:680-721`):

- Monoisotopic mass: the model's monoisotopic mass plus the alignment shift times the charge (`:666`).
- Intensity: the base peak's current intensity (`:702`).
- The base peak is masked, so no later envelope can claim it as its own base peak (`:710`).
- Each matched peak loses the model's share (model abundance × base peak intensity). A peak the model explains
  more than half of is removed (`:715-718`). Changed peaks go back on the heap.

Whether or not a fit was accepted, the next peak must be below this one (`:723`). Go to Step 2.

**Step 8: Refine (RefineHits, `:921-969`).** Envelopes are sorted by base peak (a stable sort; Hardklor's `qsort`
is not, `:901`). Around each envelope's base peak, ± 0.5 m/z, at most `depth` envelopes are kept, the most intense
by original base peak intensity. This removes false hits on the jagged tails of large peaks.

**Step 9: Report.** Each envelope gives its monoisotopic mass, charge, intensity, base peak m/z, correlation,
m/z range, and the indices of the peaks it matched (`:980-1002`, `IsotopeEnvelope.cs:16-24`). With
`distribution_area` on, the intensity is the base peak intensity times the model's summed relative abundance
(`:997`): the model distribution scaled to the observed peaks.

The port departs from the C++ only where the C++ reads out of bounds or exits (`HardklorFinder.cs:14-16`): a peak
above `molecule_max_mz` is skipped instead of stopping the program, an overlap with no matching earlier envelope
is ignored, and an alignment that shifts past either end of a model is skipped.

### 2.4 The parity guarantee

`HardklorTests.DecidesExactlyAsHardklorExe` (`tests/Glimpse.Tests/HardklorTests.cs:571-582`) runs the port on the
14 MS1 scans of pwiz's `small.RAW` (LTQ-FT, vendor-centroided), at FT-ICR 100,000, with Hardklor's own isotope
peak masses (Mercury's spacing) and the same abundances Hardklor.exe was given. It must find exactly
Hardklor.exe's 1,014 envelopes, in the same scans, with the same charges and base peaks (to Hardklor's 4
decimals). The reference output was made once with Skyline's Hardklor.exe v2.3.6
(`tests/Glimpse.Tests/TestFiles/Hardklor/README.md`); the tests never run it.

The test must keep passing. Any difference from Hardklor.exe belongs in the isotope model (Section 3), never in
the algorithm.

### 2.5 Which scans are searched

`PeptideLikeObserver.Observe` (`PeptideLikeObserver.cs:81-121`) decides:

- **Ion trap scans:** skipped (`:86`).
- **Profile scans:** skipped (`:88`). Hardklor works on centroided peaks. Glimpse asks the vendor reader to
  centroid profile spectra by default (the *Centroid* box, checked, `src/Glimpse.App/MainWindow.xaml:30`), so a
  Thermo profile scan arrives centroided; a scan the reader cannot centroid stays out.
- **MS1 scans:** searched (`:90-94`).
- **MS2 scans of a DIA run:** searched, grouped by isolation window, keyed to 0.01 m/z (`:213-214`). A window seen
  for the first time is held until it comes back (`:112-118`): a window seen once cannot persist.
- **MS2 scans of a DDA run:** skipped. When a 1,001st distinct isolation window appears
  (`MaxDiaWindows = 1000`, `:37`, `:100-107`), the run is DDA, a window per precursor. The MS2 scans held or
  searched so far are dropped from linking.

### 2.6 Threading: riding on the one pass

Reading the file is the expensive part, so everything that needs every spectrum's peaks is an `IScanObserver` on
`ScanIndexBuilder.Build` (`src/Glimpse.Core/Scans/IScanObserver.cs`). For a Thermo `.raw` file the pass reads on
several threads, each with its own open copy of the file (one reader per four logical processors, 1 to 6,
`src/Glimpse.App/MainWindow.xaml.cs:650-652`, `:661`; `src/Glimpse.Pwiz/PwizMsDataSource.cs:51-52`); other formats
are read on one thread. The pass hands every spectrum to the observers on one thread, in file
order (`ScanIndexBuilder.cs:11-15`, `:97-169`).

`PeptideLikeObserver` does not search on that thread. `Observe` puts each spectrum to search on a bounded queue
of 256 (`PeptideLikeObserver.cs:39`, `:75`), and worker tasks, half the logical processors by default (`:65`),
take spectra off it and run Hardklor (`:171-188`). The pass waits only when the queue is full. `End` returns at
once; `Completion` finishes when the last spectrum is searched and the envelopes are linked (`:123-148`).

The finder is shared by all workers:

- Each thread has its own scratch arrays (`[ThreadStatic]`, `HardklorFinder.cs:27-28`, `:57`).
- The model library fills in lazily without locks: each entry is built once and published with
  `Interlocked.CompareExchange` (`HardklorModelLibrary.cs:109-122`). Two threads may build the same entry; one wins
  and both get the same values.
- The isotope model caches its distributions in a `ConcurrentDictionary` (`PwizEnvelopeModel.cs:47`, `:63-64`).
- Results go into a `ConcurrentDictionary` keyed by spectrum index (`PeptideLikeObserver.cs:46`, `:180`), so the
  order workers finish in does not matter.

A spectrum the finder throws on counts as having no envelopes and is counted in `FailedScans` (`:182-186`). A dead
worker would let the bounded queue fill and stall the pass forever.

---

## 3. The isotope model

### 3.1 Averagine

Hardklor models a peptide of mass *M* by its averagine composition (`HardklorModelLibrary.cs:8-35`, ported from
`CAveragine::calcAveragine`): *M* / 111.2137 averagine units, each 4.9558 C, 1.3571 N, 1.4716 O and 0.0390 S,
rounded to whole atoms. Hydrogens make up the remaining mass at 1 Da each, as Hardklor does (the averagine's
7.8241 H per unit is not used).

### 3.2 The model library

`HardklorModelLibrary` (`HardklorModelLibrary.cs:77-148`, ported from `CModelLibrary`) holds one model envelope
per charge and 5 m/z bin, up to `molecule_max_mz` (1,001 bins at 5000). Each is the averagine distribution of the
molecule whose m/z at that charge is the bin's lower edge (`:129`), with Hardklor's proton mass 1.007276466
(`:80`). Isotopes below 1% of the most abundant are dropped (`:83`, Mercury's cutoff). Bin 0 is empty, as in
Hardklor. Entries are built on first use (Section 2.6), not all at start.

### 3.3 Isotope distributions: `PwizEnvelopeModel`

Hardklor computes distributions with Mercury. Glimpse uses pwiz's isotope tables instead
(`src/Glimpse.Pwiz/PwizEnvelopeModel.cs`; it lives in `Glimpse.Pwiz` because only that project may reference pwiz
types). Two choices differ from pwiz's defaults:

- **13C at 1.084%** (12C 98.916%), Dwight Matthews' value, as used by IDCalc, Hardklor and Skyline (`:25`). It is
  closer to the 13C abundance of proteins than the IUPAC/NIST 1.07% in pwiz's element table.
- **Isotope peaks spaced by 1.00286864 Da** (`:28`), Monocle's averagine spacing (`Mass.AVERAGINE_DIFF`, Rad et
  al. 2021). Each isotope *k* sits at monoisotopic mass + *k* × 1.00286864 (`:96`). Against observed isotope peaks it
  fits within 0.5 ppm out to M+4 on LTQ-FT data and within about 1 ppm on Orbitrap Astral Zoom MS1, as well as or
  better than each cluster's abundance-weighted mean mass (which drifts short at M+2 and beyond, where 34S pulls
  it down) and Mercury's spacing of about 1.0021 Da (`:16-20`).

Each element's distribution is summed into one peak per nominal mass shift, the elements are convolved, and
abundances are made relative to the most abundant peak (`:66-99`). Fine-structure terms below 1e-9 are dropped
(`:36`). The tables hold up to 5,000 C, 8,000 H, 1,500 N, 1,500 O and 50 S (`:39-42`); a 35 kDa averagine has
about 1,550 C.

The model's description, `pwiz isotope tables, 13C 0.01084, spacing 1.00286864`, is part of every `.hk` file's
stamp (`:31-32`): changing the model makes saved searches stale.

The same distributions serve the MS1 isotope extension of document peptides (Settings, Document peptides), through
`AveragineIsotopeModel` (`AveragineIsotopeModel.cs`), with a 1% cutoff
(`src/Glimpse.Core/Assignment/Ms1Isotopes.cs:60`). See [methods.md](methods.md).

### 3.4 Agreement with Hardklor.exe

`HardklorTests.AgreesWithHardklorExe` (`HardklorTests.cs:584-673`) compares the port, with `PwizEnvelopeModel`,
against Hardklor.exe on the same 14 `small.RAW` scans. An envelope matches when it is in the same scan, at the same
charge, within 10 ppm of mass.

| Configuration | Hardklor.exe | Glimpse | Hardklor.exe's found | Glimpse's matched |
|---|---|---|---|---|
| Skyline's (Orbitrap, 60,000, idotp 0.9) | 1,043 | 1,049 | 97.8% | 97.3% |
| FT-ICR 100,000, Hardklor.exe given `PwizEnvelopeModel`'s exact abundances | | | 97.8% | 98.6% |

(`HardklorTests.cs:584-597`.) In the second row the intensities are identical. The differences left are the
spacing: a few envelopes near the matching tolerance or the correlation threshold fall on the other side of it,
and each difference changes what is left of the spectrum for the next envelope. With Hardklor's own spacing they
vanish (Section 2.4). Matched masses agree to a fraction of a ppm: the median offset must lie within ± 0.2 ppm and
the 5th and 95th percentiles within 0.5 ppm (`:661-663`).

---

## 4. Linking envelopes across scans: Kronik

One spectrum's envelope can be noise that happens to look like an isotope pattern. A peptide elutes over several
scans. `Kronik.Link` (`Kronik.cs`) keeps only envelopes found again in nearby scans. It is ported from Kronik as
BullseyeSharp implements it (`pwiz_tools/BullseyeSharp/src/CKronik2.cs`, `processHK`) (`Kronik.cs:40-48`).

### 4.1 Series

Envelopes are linked within a series, a list of scans in time order (`PeptideLikeObserver.cs:190-210`):

- **Series 0:** every searched MS1 scan.
- **Series 1, 2, ...:** each DIA isolation window that was seen more than once (`:130`), on its own.

A feature never spans two series. MS2 envelopes are fragments of whatever the window isolated; linking them within
the window keeps fragments of one precursor together.

### 4.2 Settings

| Setting | Kronik's default (`KronikSettings`, `Kronik.cs:7`) | Glimpse's default (`GlimpseSettings.cs`) | Range |
|---|---|---|---|
| Mass tolerance | 10 ppm | 10 ppm (`:128`) | 0.1-100 ppm (`:165`) |
| Missed scans in a row (gap) | 1 | 1 (`:131`) | 0-5 (`:158`) |
| Fewest scans (seed included) | 3 | **2** (`:134`) | 1-20 (`:158`) |

With Glimpse's defaults an envelope found in scans *t* and *t*+2, with *t*+1 missed, persists.

### 4.3 The algorithm

`Kronik.Link` (`Kronik.cs:59-145`):

1. **Index each scan by mass.** Each scan's envelopes are sorted by monoisotopic mass (`:69-81`), so a lookup is
   a binary search, not a scan of every envelope (Kronik walks them in intensity order; the result is the same).
2. **Order the seeds.** Every envelope of the series, most intense first; ties go to the earlier scan, then the
   earlier envelope (`:84-95`), as Kronik's `findMax` picks them.
3. **Grow each seed.** For each seed not yet used:
   - The tolerance is the seed's mass × ppm / 10^6 (`:104`). It stays centered on the seed; it does not drift with
     the envelopes linked.
   - Walk backward, then forward, scan by scan (`:110-129`). In each scan, take the most intense unused envelope of
     the seed's charge with |mass - seed mass| strictly below the tolerance (`:155-172`; ties to the lower index).
     A scan with none adds 1 to the gap; a scan with one resets it to 0. A direction stops once the gap exceeds the
     gap tolerance (`:113`).
4. **Keep or reject.** The seed is used up either way (`:131`). With fewer than the fewest scans found (seed
   included, `:132`), the feature is rejected and only the seed is used up, so its neighbors can still seed or join
   other features. Otherwise every envelope found is used up and joins the feature (`:134-140`).

A kept feature records the seed's mass and charge, the seed's position (its apex, the most intense scan), the first
and last positions, the number of scans it was found in (missed scans not counted) and the summed intensity of its
envelopes (`:28-29`, `:142`). The sum adds the envelopes in scan order in double precision (`:150-151`); Kronik also
adds interpolated values for missed scans, and this does not.

### 4.4 Options the MS/MS flags use

`Link` takes two optional arguments the peptide-like search does not pass:

- `scanWindows`: the m/z range each scan covers (SIM, boxcar). A scan whose range misses the feature is skipped
  without counting as a gap (`:115-117`), Kronik's SIM/boxcar skip. No caller passes it yet.
- `tolerance`: a function giving the largest difference (Da) for a seed of a given mass, in place of the ppm
  tolerance (`:104`). The MS/MS flags use it to link fragment peaks and precursor losses with the tolerance they are
  matched with (Sections 8.3 and 8.5).

---

## 5. The Peptide-like trace and spectrum labels

### 5.1 The trace

`PeptideLikeSignal.IntensityByScan` (`PeptideLikeObserver.cs:361-375`) gives, per scan, the summed intensity of the
scan's peaks that belong to persistent envelopes (those with a feature, `:406`). A peak shared by two envelopes
counts once (`:401-412`). A scan that was not searched gets NaN and is left out of the trace
(`src/Glimpse.App/MainWindow.Chromatogram.cs:260-278`). Points are converted to the chosen units with
`IntensityConversion.Convert`, like every other trace (see [methods.md](methods.md)).

**MS1 restricted to multiply charged.** Settings, Peptide-like, can restrict MS1 to envelopes of charge 2 or more
(`PeptideLikeMs1MinCharge`, default 1, clamped to 1-2, `GlimpseSettings.cs:95`, `:226`). Most persistent 1+
envelopes are contaminants. MS2 envelopes always count at every charge: fragments are mostly 1+ (`:358-359`,
`:372`).

### 5.2 Spectrum labels

The search keeps each envelope's peaks only for the session; a `.hk` file keeps none. To label a spectrum,
`PeptideLikeEnvelopes.Persistent` (`PeptideLikeEnvelopes.cs:19-36`) runs Hardklor on it again (about a millisecond,
`:12`). Hardklor is deterministic, so it finds the same envelopes in the same order. Each is checked against the
envelope the search linked: same count, and each with exactly the same charge, mass and intensity (`:25-32`).
If anything differs (a spectrum read another way, another finder), the spectrum gets no peptide-like labels rather
than wrong ones. The envelopes kept are those in a persistent feature, at or above the MS1 charge limit (`:33-35`).

The spectrum view then draws the envelopes no document peptide explains: those whose base peak (the matched peak
nearest the base peak m/z, `PeptideLikeEnvelopes.cs:47-48`) has no document annotation
(`src/Glimpse.App/MainWindow.Spectrum.cs:365-372`). Their peaks are black where no peptide colors them, and the
base peak is labeled with the envelope's monoisotopic m/z and charge, `542.29 2+` (`MainWindow.Spectrum.cs:248-258`).
The monoisotopic m/z is (*M* + *z* × 1.00727646688) / *z* (`PeptideLikeEnvelopes.cs:39`). The label has 2
decimals by default, up to 6 (`GlimpseSettings.cs:105`, `:108`). A label is drawn only when no peptide is focused.
*Peptide-like* above the spectrum (checked by default) turns them off.

---

## 6. The `.hk` cache

A finished search is saved as a Parquet file, one row per envelope, so reopening the run reads it instead of
searching again (`HkFile.cs`, `HkStore.cs`). The columns are listed in [file-formats.md](file-formats.md#runhk).

- **Where:** beside the raw file (`run.raw` becomes `run.hk`, `HkFile.cs:53`). When that folder cannot be written,
  `%LOCALAPPDATA%\SkylineGlimpse\cache\<run>-<hash>.hk`, where the hash is the first 16 hex digits of the SHA-256 of
  the upper-cased full path, so two runs of the same name differ (`HkStore.cs:21-26`, `:33-48`).
- **When it is used:** its footer must match the run as it is now: format version 2 (`HkFile.cs:28`), the raw file's
  size and last write time (for a vendor folder, the total size and newest time of the files in it, `:42-49`), the
  spectrum count, and the search settings text (`:218-226`). The settings text holds the isotope model description,
  Hardklor's settings for each analyzer, Kronik's settings, the 1,000-window DIA rule and whether vendor centroiding
  was requested (`HkStore.cs:62-79`). A file that does not match, or cannot be read, is ignored and replaced; it
  never stops the raw file from opening (`HkFile.cs:187-189`, `:205-207`). Only the footer is read to decide, so the
  decision is made before the pass.
- **How it is written:** Zstd at its fastest level, through a temporary file, so a reader never sees half of one
  (`HkFile.cs:134-172`). Parquet.Net's default Zstd level took 268 s for an Astral run's 17 million envelopes
  (`:138-140`).
- **What reading gives back:** every envelope with its feature, and each scan's peptide-like totals for MS1 charge
  1+ and 2+ only (`:281-282`). Features are rebuilt from their envelopes; the seed is the most intense, ties to the
  earliest scan (`:297-320`). Envelope peaks are not kept (Section 5.2).

---

## 7. Charge states

`ChargeStateSummary.Build` (`ChargeStateSummary.cs:75-138`) counts the run's persistent features by charge state,
and sums their signal, each split into assigned and unassigned.

**Which features.** Only MS1 features (series 0, `:80`, `:110`). DIA window features are fragment ions, mostly 1+,
linked within each window; their charge states say nothing about the run's peptides. 1+ features count even when
the Peptide-like trace is restricted to multiply charged envelopes. Bins run from 1+ to the higher of the search's
highest charge and the highest charge found (`:102`, `:134-136`), so empty bins still show.

**Assigned.** A feature is assigned when the document claims the base peak of its seed envelope (its apex) in the
seed's scan (`:114-115`): the peak is one of a precursor's MS1 isotope transitions (or, with the MS1 isotope
extension on, one of the isotopes past them, `src/Glimpse.Core/Assignment/DocumentSignalObserver.cs:207-229`), inside the document's
extraction tolerance and Skyline's integrated peak. These are the claims the Assigned trace counts (see
[methods.md](methods.md)). It is the spectrum view's test (Section 5.2) applied at one scan per feature. A feature
whose apex lies outside Skyline's integration boundaries is unassigned, even when the peptide claims its tails. The
peak is matched by its m/z, which the document pass records with each claim (`:141-160`), compared as `float`. So a
search read back from a `.hk` file, which keeps no peak positions, is assigned the same way. With no document every
feature is unassigned.

**Count or total signal.** The count is the number of features. The signal of a feature is the sum, over the scans
it was found in, of its envelope's Hardklor intensity (the model distribution scaled to the observed peaks), each
scan converted with its own header (`:85-99`): in ions, with its own injection time and analyzer α. In ions, a
feature with a scan that has no injection time gets NaN. It is still counted, its signal is left out of the sums,
and `FeaturesWithoutSignal` says how many (`:116-121`).

---

## 8. Glycopeptide and phosphate-loss MS/MS flags

These flags classify MS/MS spectra by their fragments, and in DIA find the retention-time **regions** where a
glycopeptide or a phosphopeptide elutes. Peaks come from the same pass; the classification runs after it, and
again, without reading the file, whenever its settings, the document's MS/MS tolerance or the peptide-like search
change (`src/Glimpse.App/MainWindow.Msms.cs:51-66`).

The two acquisitions are judged differently. GlyCounter's rules were written for DDA, where a spectrum holds one
precursor and its oxonium ions are among its most intense peaks. A DIA spectrum holds 20 to 100 peptides, so a
glycopeptide's ions can be 1% of another peptide's fragments: ranks and shares of the TIC say nothing about it.
DIA spectra are judged instead by **persistence**: the ions must be in neighboring spectra of the same window,
rising and falling together (**co-elution**), and a loss must be the same precursor's in a run of spectra.

### 8.1 The peaks kept

`MsmsPeaksObserver` (`src/Glimpse.Core/Scans/MsmsPeaks.cs:159-247`) keeps, for every centroided MS/MS spectrum,
**every** peak with signal near a target, however weak (`MsmsPeakTargets.Ranges`, `:40-62`):

- the 60 oxonium ions, ± 0.06 m/z (± 0.6 for an ion trap, `:31-37`), whichever ions Settings look for
  (`MsmsClassifier.PeakTargets`, `src/Glimpse.Features/Msms/MsmsClassifier.cs:192-193`);
- the loss bands: the isolation window shifted down by H3PO4 / *z* for *z* = 2 and 3, widened by the same
  half-width, where any precursor in the window would show its loss;
- the selected ion's loss at each of those charges (DDA).

Each kept peak stores its m/z, intensity and rank among **all** the spectrum's peaks (1 = most intense; equal
intensities by m/z, `:233-235`), about 9 bytes a peak. Ranks stop at 255 (`MaxRank`, `:111`): the 255th peak and
every one below it rank 255. The spectrum's selected ion and charge (DDA) and whether it was dissociated by
electrons are kept too. ETD, ECD and EThcD count as electron dissociation (`:206-210`).

Profile spectra are left out (`:190`): their samples would be the flanks of a few strong peaks. Ion trap MS/MS
spectra are kept and classified (unlike the envelope search).

A tolerance wider than the half-width kept (0.06 m/z is 294 ppm at HexNAc's 204 and 46 ppm at 1,300) cannot find a
peak that was not kept.

### 8.2 Tolerance

A peak matches an ion within the document's MS/MS (product) tolerance when a document with precursors is open
and that tolerance is usable (`MainWindow.Msms.cs:44-46`). Without one, each spectrum's analyzer sets it:
GlyCounter's 15 ppm, or ± 0.5 m/z for an ion trap (unit resolution) (`MsmsClassifier.cs:184-185`).

### 8.3 Fragment persistence

As Kronik links MS1 envelopes, a fragment peak counts only when it persists (`MsmsClassifier.Persistence`,
`MsmsClassifier.cs:263-319`):

- The MS/MS spectra are grouped into series by isolation window, to 0.01 m/z as the envelope search groups them,
  and by analyzer (`:266-280`). A spectrum with no isolation window falls in one series per analyzer.
- Each series' kept peaks are linked with the same `Kronik.Link` (Section 4): each peak is an "envelope" of mass =
  its m/z and charge 1. The tolerance function gives half the width of the matching window at that m/z (`:302`),
  so the ppm setting is not used (`FragmentLinking`, `:56`).
- Defaults: a peak must be linked in at least 2 spectra (`FragmentMinScans`, `:38`), with 1 missed spectrum in a
  row allowed (`FragmentGapTolerance`, `:41`): 2 of 3 in a row. Settings: 1-20 spectra, 0-5 missed. With 1
  spectrum, every peak counts. The same two settings govern the DIA calls (Sections 8.4 and 8.5).
- **Judged alone:** a series with one spectrum, and every spectrum of a run with more than 1,000 series (DDA,
  `:285-299`), is judged alone: all its kept peaks persist, GlyCounter's rules apply, and no region is formed.

### 8.4 Glycopeptides

The ions and GlyCounter's rules come from GlyCounter (Riley Research Group, University of Washington,
[riley-research/GlyCounter](https://github.com/riley-research/GlyCounter), MIT License).

**The ions** (`Msms/OxoniumIons.cs`). All 60 positive-mode oxonium ions GlyCounter lists
(`DefaultIonChecklistValues.cs`), in six groups: HexNAc and its fragments (7), Hex and its fragments (5),
mannose-6-phosphate (2), sialic acids (14), fucosylated ions (6) and oligosaccharides (26). GlyCounter's lysine and
arginine immonium ions are left out: they are not oxonium ions (`:9-10`). By default Glimpse looks for GlyCounter's
17 common ions, its "Check Common Ions" selection (`:44-54`): HexNAc 204.0867 and its fragments 126.055, 138.055,
144.0655, 168.0655 and 186.0761; Hex 163.0601; NeuAc 292.1027 and NeuAc-H2O 274.0921; NeuGc 308.0976 and
NeuGc-H2O 290.0870; LeX/A 512.1974; HexNAc-Hex 366.1395 and its sialylated forms 657.2349 and 673.2297;
HexNAc2-Hex3 893.3245; and Man-P 243.0264. Settings can switch to all 60.

**Each spectrum** (`MsmsClassifier.Glyco`, `MsmsClassifier.cs:340-388`):

1. Find each ion's peak: the most intense **persistent** kept peak inside the tolerance window
   (`FindPersistent`, `:322-333`). Two ions that match one peak (819.2877 and 819.2908 at 15 ppm) count that peak
   once, for both its signal and its rank (`:372`).
2. **Ions needed** (`GlyCounterRequiredIons`, `:199-206`, from GlyCounter's `CalculateRequiredIons`), from the
   number of ions looked for, and whether Hex (163.0601, `OxoniumIons.cs:57`) was found:

   | Ions looked for | Without Hex | With Hex |
   |---|---|---|
   | fewer than 6 | 4 | 4 |
   | 6 to 15 | half (rounded down) | 5 when half is above 5, else half |
   | more than 15 (17 common, or all 60) | 8 | 5 |

   Only the ions inside the spectrum's scan range are looked for (`ScanHeader.ScanRangeContains`, from the scan
   window the reader reports; every ion when it reports none): an ion the instrument did not measure can never be
   found. Astral and Stellar MS/MS scans start at 200 m/z, below which a scan cannot go without losing its high
   end, so 11 of the 17 common ions are looked for there (5 needed), and Hex, at 163, never gives its credit. An
   mzXML file has no scan window; pwiz takes each scan's lowest and highest peak instead.

   For electron dissociation the number is halved, rounded down (`:382`): 4, or 2 with Hex. A number set in
   Settings (1-60; 0 means GlyCounter's rule) replaces the rule and is not halved. Oligomannose gives less oxonium
   signal: hence the Hex credit.

**Judged alone (DDA): GlyCounter's call** (`:345`, `:384-386`). An ion counts toward the number needed only when
its peak is among the 25 most intense (`OxoniumPeakDepth`, `:25`; settings 1-25). ETD, ECD and EThcD spectra
search twice as deep, 50. Hex counts for its credit only within that depth too. And the summed intensity of the
matched peaks over the spectrum's TIC must reach 20% (`MinOxoniumFraction`, `:22`), or 5% for electron
dissociation; Hex adds 0.05 to the fraction (15% for HCD with Hex). The spectrum is a likely glycopeptide when
it meets both.

**In DIA: co-elution** (`CoElutingGlyco`, `:401-501`). Every persistent ion counts, whatever its rank or share
of the TIC, and no spectrum is flagged on its own. The ions of one glycopeptide are fragments of one precursor:
they rise and fall together. Persistence alone does not show that. In a dense DIA window, other peptides'
fragments near an oxonium ion's m/z persist too, as those peptides elute: on a HeLa run (Stellar, ion trap, 4 m/z
windows, ± 0.5 m/z), 95,046 of 97,500 spectra had a persistent peak at some oxonium ion. So the window's oxonium
ions are clustered by co-elution, from the fragment features Kronik found (Section 8.3):

1. Each fragment feature within the tolerance of an oxonium ion is a candidate, with the ions it matches.
   Candidates are taken as seeds, strongest first (by the feature's most intense spectrum).
2. A candidate joins a seed's cluster when its most intense spectrum is within 1 spectrum of the seed's
   (`CoElutionApexTolerance`, `:47`; `:454`), and its profile correlates with the seed's by at least 0.8
   (Pearson, over both features' spectra, absent counting as 0; `MinCoElution`, `:53`; `Correlation`, `:541`):
   the shape, not the signal. Two flat profiles correlate 1.
3. The cluster's ions are counted as the most ions its peaks can stand for, each peak for one ion
   (`DistinctIons`, `:509`): two peaks near HexNAc are one ion. GlyCounter's number applies, lowered by Hex
   found in the cluster.
4. The spectra where enough of the cluster's ions are present together are likely glycopeptides, when there are
   at least `FragmentMinScans` of them (2). They make a **glycopeptide region**: its first and last spectra, its
   apex (the most ion signal) and its count. The cluster's features are used up; a seed that fails uses
   up nothing.
5. **One region for each elution** (`SplitAtValleys`). In an enriched sample one window's oxonium ions persist
   through many glycopeptides in a row, and link into one cluster minutes long. So the cluster's summed ion signal
   over its flagged spectra is cut at each lowest point between two maxima that is at most half the lower one
   (`RegionValleyFraction`, 0.5), the valley starting the later region; no cut leaves a region of fewer than
   `FragmentMinScans` spectra. Every flagged spectrum stays flagged: only the regions change.

On that HeLa run, linking spectra that each had enough persistent ions flagged 84,860 spectra; co-elution
flags 503 in 87 regions. Its MS/MS scans run from 200 to 1500 m/z, so 5 of the 11 ions inside them are needed;
when all 17 were counted (8 needed), it flagged 10, in 5 regions in the run's last 12 seconds. Version 26.3.0 (the
50 most intense peaks, the TIC fraction) flagged 0.

**Chance clusters.** At ± 0.5 m/z (ion trap) these regions are what chance gives: with every ion shifted by the
same -5, -3, +3 or +5 Da (decoy ions no glycan gives, though peptide fragments hit them as often), the classifier
finds 76 to 110 regions on that run, against 87 with the real ions. A clean HexNAc ladder is still worth a look,
but on unit-resolution DIA a region is a place to look, not evidence of a glycopeptide. On an Astral run of human
brain (no enrichment, 15 ppm), neither the real nor the decoy ions give a region. `OxoniumDecoyScanTests` runs
this comparison on any file named by `GLIMPSE_GLYCO_RAW`, with GlyCounter's number and with 3 to 6 ions needed.

### 8.5 Phosphate loss

`MsmsClassifier.PhosphoLosses` (`MsmsClassifier.cs:566-615`) looks for a peak at a precursor's m/z less H3PO4 /
*z* (97.97689557287 Da, `src/Glimpse.Core/Chemistry/ModifiedSequence.cs:22`): -48.99 m/z at 2+, -32.66 at 3+.
Only charges 2 and 3 are tried (`PhosphoCharges`, `:31`). The precursors come from three places:

- **selected:** the ion the instrument selected, with its charge (DDA) (`:606`).
- **MS1:** the persistent peptide-like envelopes inside the spectrum's isolation window in the last MS1 scan before
  it (`:611`). Only that scan: an older MS1 scan is never used, and when that scan was not searched there is no
  MS1 precursor.
- **MS2:** persistent envelopes inside the window in the spectrum itself, the precursor left unfragmented
  (`:612`). These exist only for DIA (Section 2.5).

The envelope sources need an isolation window and a finished peptide-like search; the precursor m/z is
(*M* + *z* × proton) / *z* (`:599`). For each precursor the loss peak is the most intense persistent kept peak
inside the tolerance window; one peak found at one charge counts once (`:581`).

**Judged alone (DDA):** a loss is flagged when its peak ranks at most 10 among the spectrum's peaks
(`PhosphoLossMaxRank`, `:28`; settings 1-50, `:587`).

**In DIA: co-persistence** (`CoPersistentLosses`, `:623-646`). In a window with many peptides, a persistent peak
49 m/z below one of its precursors can be chance. So each loss is keyed by its **precursor**: an "envelope" of mass
= the precursor's m/z, its charge and the loss peak's intensity, linked by Kronik along the window's spectra at
half the tolerance's width (`:634`). A loss is flagged when the same precursor loses H3PO4 in at least 2 spectra
of 3 in a row; a peak that is one precursor's loss in one spectrum and another's in the next is not. Its rank
does not matter. Each linked feature is a **-H3PO4 region**, at its precursor's m/z and charge.

Of a spectrum's losses, a flagged one is shown before a stronger one that is not, then the most intense
(`:249`).

### 8.6 Regions

`MsmsFlags.Regions` (`MsmsClassifier.cs:246`) lists every region of both kinds by first spectrum, a glycopeptide
before a loss that starts in the same one. The chromatogram shades each region from its first spectrum's
retention time to its last (`MainWindow.Msms.cs`, `AddFlagTraces`), when the scan filter accepts its apex, and draws the
flagged spectra over it. While the TIC or another run trace is drawn, the flagged spectra have their own
intensity axis on the right (the outer one when the XICs have theirs): an oxonium-ion sum is a
hundred-thousandth of an MS1 TIC. A DDA run has no regions: its spectra are judged alone.

### 8.7 Glycan Y ions

While **Glyco** is checked, a likely glycopeptide's spectrum also labels its glycan Y ions, as does any DDA
spectrum with a persistent oxonium ion (it holds one precursor; a DIA spectrum that only has a persistent peak near
an oxonium ion, as most have, is left alone). Positive-mode spectra only. The Y ions are the intact peptide with none or the first few sugars of its glycan still on it
(`src/Glimpse.Features/Msms/GlycanYIons.cs`; `MainWindow.Msms.cs`, `GlycanYLadders`). The ions, their charges and
the fewest that must match are Orion's (`Orion.Search/GlycanYIons.cs` and `Scoring.MatchGlycanYIons`, MacCoss
Lab), which scores them as a third fragment series. Their masses depend on the peptide alone, not on the rest of
the glycan:

| Ion (label) | Added to the peptide | For |
|---|---|---|
| `pep` | 0 | N- and O-linked |
| `pep+HexNAc` | 203.079373 | N- and O-linked |
| `pep+HexNAc-dHex` (core fucose) | 349.137282 | N-linked |
| `pep+HexNAc-Hex` | 365.132196 | O-linked |
| `pep+HexNAc2` | 406.158746 | N-linked |
| `pep+HexNAc2-dHex` | 552.216655 | N-linked |
| `pep+HexNAc2-Hex` | 568.211569 | N-linked |
| `pep+HexNAc2-Hex2` | 730.264392 | N-linked |
| `pep+HexNAc2-Hex3` | 892.317215 | N-linked |

An ion's m/z is (peptide + sugars) / *z* + a proton, for *z* = 1 to 3; its peak is the most intense within the
tolerance the spectrum was classified with (Section 8.2). The whole spectrum is searched, not the kept peaks.
Labels are the ion and its charge (`pep+HexNAc2 2+`), in the oxonium ions' color, on peaks no document peptide
already colors; the spectrum's title gives the count and the peptide.

**With a document peptide** (`Annotate`). Each document precursor annotated in the spectrum whose sequence has the
N-x-S/T sequon (x not proline; N-linked ions) or a serine or threonine (O-linked ions) is matched to its
precursor's charge (3 at most), each ion counted once whatever its charges. Orion needs 2 ions (`MinMatched`: one
is as likely by chance) and adds them to a score; Glimpse labels them, among the 20 to 100 document peptides of a
DIA spectrum, so it asks more: 2 ions **that carry a sugar**, one of them `pep+HexNAc`. The peptide alone does not
count: at its precursor's charge it is the precursor left unfragmented, which any peptide shows. The peptide's mass leaves out its glycan when the
document writes one as a modification: any modification of at least a HexNAc on an N, S or T (`PeptideMass`).

**Without one** (`Find`; Glimpse's own, as Orion always has a peptide). When no document peptide has a ladder,
the peptide's mass is found from the spectrum: each of the 200 most intense peaks, at each charge, is tried as
`pep+HexNAc`, the Y ion a glycopeptide shows most. A peak with another at least a fifth as intense 1.00335 / *z*
below it is that one's isotope and is not tried. The mass with the most ions **at that one charge** wins (then the
most signal), and needs 4 of the 9 (`MinMatchedWithoutPeptide`): with 600 masses tried, 2 or 3 match by chance in
most spectra. Two more limits:

- A peptide lighter than 500 Da is not looked for: the glycan's own fragments (HexNAc 204.09, HexNAc2 407.17,
  HexNAc2-Hex 569.22...) make the same ladder on a "peptide" of mass 0.
- A selected precursor (DDA) holds the peptide under its own mass less a HexNAc, and the ions to its charge.
  The instrument's charge can be too low, which would hide a real ladder under too light a precursor, so when
  there is no ladder at that charge each higher one to 6+ (`MaxPrecursorCharge`) is tried, the lowest with a
  ladder winning. Such a ladder needs 5 ions (`MinMatchedAtAnotherCharge`), one more, since the precursor no
  longer argues for it.

It is not tried when the tolerance is wider than 0.1 m/z at 1000 (an ion trap's ± 0.5): at unit resolution a
ladder cannot be told from chance. The title then reads "a peptide of mass ... (found from the spectrum)": a
mass to look up, not an identification.

---

## 9. Complexity, threading and determinism

### 9.1 Cost

| Stage | Work | Runs on |
|---|---|---|
| Hardklor, one spectrum | One heap pop per peak taken (log *n*); per peak, up to 7 charges × 3 alignments × one model match; RefineHits over neighbors within ± 0.5 m/z | Worker threads, during the pass |
| Kronik, one series | Sort all envelopes by intensity (*N* log *N*); per seed, a binary search per scan walked, until the gap is exceeded | One task after the pass, series in turn |
| Peptide-like trace | One sweep over the envelopes' peaks per MS1 charge limit, cached (`PeptideLikeObserver.cs:300`, `:363-374`) | On demand |
| MS/MS peaks kept | Sort each MS/MS spectrum's peaks by intensity (for ranks); keep those in the target ranges | The pass thread |
| MS/MS flags | Kronik per window series over the kept peaks, then over the losses; per window, oxonium-ion features clustered seed by seed (correlations over their spectra); per spectrum, ions × kept peaks | A background task after the pass |

The pass is bound by the vendor reader: on an Astral run it takes about 400 µs a spectrum and the observers about
60 (`ScanIndexBuilder.cs:13-14`).

### 9.2 Threading

Section 2.6 covers the search. Linking runs on one task after every worker has finished (`PeptideLikeObserver.cs:132-147`);
it reads only the finished, immutable results. Cancelling the pass cancels the workers through a linked token and
leaves `Completion` cancelled (`:66`, `:150-157`). The MS/MS classification checks its cancellation token at each
window series and at each MS/MS scan whose index is a multiple of 1,024 (`MsmsClassifier.cs:226-227`, `:241`, `:288`).

### 9.3 Determinism

The same run with the same settings gives the same envelopes, features and flags every time, whatever the thread
count:

- **Hardklor** is deterministic per spectrum. The heap breaks ties by lowest index, as the C++ scan picks the first
  maximum (`HardklorFinder.cs:1052`). Envelopes are sorted by base peak with a stable sort, insertion order breaking
  ties, where Hardklor's `qsort` does not promise one (`:899-914`). Scratch state is per thread and reset per call.
- **Worker order does not matter.** Results are keyed by spectrum index (`PeptideLikeObserver.cs:180`); holding a
  DIA window's first spectrum changes when it is searched, not what is found. Linking reads scans in series order.
- **Kronik** orders seeds by intensity, then scan, then envelope (`Kronik.cs:91-95`), and breaks ties between
  candidates by lowest index (`:167-169`). Summed intensities add in scan order in double precision (`:150-151`).
- **A saved search** rebuilds the same features: seeds by intensity, then earliest position (`HkFile.cs:317`).
- **Labels** re-run Hardklor and demand an exact match with the search (Section 5.2), so a label never disagrees
  with the trace.
- **MS/MS peaks** rank equal intensities by index (`MsmsPeaks.cs:235`); regions sort by first spectrum, then kind (`MsmsClassifier.cs:246`).

---

## 10. References

1. Hoopmann MR, Finney GL, MacCoss MJ (2007). High-speed data reduction, feature detection, and MS/MS spectrum
   quality assessment of shotgun proteomics data sets using high-resolution mass spectrometry. *Analytical
   Chemistry* 79(15):5620-5632. (Hardklor.)

2. Hsieh EJ, Hoopmann MR, MacLean B, MacCoss MJ (2010). Comparison of database search strategies for high
   precursor mass accuracy MS/MS data. *Journal of Proteome Research* 9(2):1138-1143. (Bullseye and Kronik.)

3. Rad R, Li J, Mintseris J, O'Connell J, Gygi SP, Schweppe DK (2021). Improved monoisotopic mass estimation for
   deeper proteome coverage. *Journal of Proteome Research* 20(1):591-598. (Monocle; the averagine isotope spacing
   1.00286864 Da.)

4. Kothlow K, Schramm HM, Markuson KA, Russell JH, Sutherland E, Veth TS, Zhang R, Duboff AG, Tejus VR,
   McDermott LE, Dräger LS, Riley NM (2025). Extracting informative glycan-specific ions from glycopeptide MS/MS
   spectra with GlyCounter. *Molecular & Cellular Proteomics* 24(12):101085. Software: Riley Research Group,
   University of Washington, https://github.com/riley-research/GlyCounter (MIT License). (Oxonium-ion list and
   glycopeptide rules.) The glycan Y ions are Orion's (MacCoss Lab): `Orion.Search/GlycanYIons.cs`.

5. Skyline's Hardklor configuration: `pwiz_tools/Skyline/Model/DdaSearch/HardklorSearchEngine.cs` and Skyline's
   Hardklor fork, `pwiz_tools/Skyline/Executables/Hardklor` (ProteoWizard). BullseyeSharp's Kronik:
   `pwiz_tools/BullseyeSharp/src/CKronik2.cs`.
