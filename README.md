<p align="center">
  <img src="docs/images/glimpse-logo.png" alt="Glimpse logo: an eye with a coral iris beneath the Space Needle, Mount Rainier and a peak trace" width="390" />
</p>

# Skyline Glimpse

[![CI](https://github.com/maccoss/skyline-glimpse/actions/workflows/ci.yml/badge.svg)](https://github.com/maccoss/skyline-glimpse/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/maccoss/skyline-glimpse?display_name=tag&label=release)](https://github.com/maccoss/skyline-glimpse/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/maccoss/skyline-glimpse/total?label=downloads&color=success)](https://github.com/maccoss/skyline-glimpse/releases)
[![License: Apache 2.0](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](https://opensource.org/licenses/Apache-2.0)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![Skyline external tool](https://img.shields.io/badge/Skyline-external_tool-1F4E9A.svg)](https://skyline.ms)
[![Windows](https://img.shields.io/badge/platform-Windows-0078D6.svg)](https://www.microsoft.com/windows)

A raw-data browser for the open Skyline document, in the spirit of Thermo QualBrowser / FreeStyle and
SeeMS, that also shows **which signal belongs to which peptide and protein in the document**.

Glimpse runs as a Skyline External Tool. It reads the document's targets, transitions and integrated
peak boundaries from the running Skyline, opens the data file of the replicate Skyline is showing, and
lets you browse that file with every peak traced back to the peptide that explains it. It also finds the
signal that looks like peptides whether or not the document explains it, sorts it by charge state, and
flags MS/MS spectra of likely glycopeptides and phosphopeptides. It can run on its own as well, on a data
file or a closed `.sky` (see [Without Skyline](#without-skyline-the-start-menu)).

![Glimpse with an Astral DIA run: MS1 XICs of all 60,161 document peptides, zoomed to two minutes, and an MS1 spectrum with each peak labeled by its peptide](docs/images/overview.png)

*An Orbitrap Astral DIA run against a 69,000-precursor document, with every protein selected. Top: the
MS1 XICs of all 60,161 peptides (66,209 precursor traces), zoomed to 10-12 min, each in its peptide's
color; the highlighted trace is the one under the mouse. Bottom: the MS1 spectrum at the dashed line,
where 675 document peptides explain 61% of the signal, each peak labeled by the peptide it belongs to.
Left: the document's proteins and the selection. Right: the properties of the file, spectrum and
focused peptide.*

## Documentation

This page shows what Glimpse does. How it does it is in [`docs/`](docs/):

| Page | What it covers |
|---|---|
| [Methods](docs/methods.md) | Ion counts and α, the document model, extraction tolerances and isolation schemes, how each peak is assigned to a peptide, XICs, heatmaps, spectrum annotation and the library dot product. Written to support a manuscript's methods section. |
| [Feature finding](docs/feature-finding.md) | The signal found without the document: the Hardklor port, the isotope model, Kronik linking, charge states, and the glycopeptide and phosphate-loss MS/MS flags. |
| [Parameters](docs/parameters.md) | Every setting: its label, `settings.json` key, default and range, and what a change recomputes. |
| [The Skyline tool](docs/skyline-tool.md) | The window, how Glimpse talks to Skyline (live or a closed `.sky`), standalone use, reading a run, stopping, the log. |
| [File formats](docs/file-formats.md) | Every file Glimpse reads (data files, Skyline reports and settings, `.blib`) and writes (`run.hk`, `settings.json`, the log), column by column. |
| [Architecture](docs/architecture.md) | The projects and their dependencies, the reader seam, the one-pass data flow, threads, the app's structure, and how it is tested and released. |

## What you can look at

### Chromatograms and XICs

*How signal is assigned and traced: [Methods](docs/methods.md).*

- **TIC and base peak**, over all scans, MS1, MS2, or a single DIA isolation window.
- **Intensity or ions.** Orbitrap and Astral intensities are ion arrival rates (ions/s). Switching
  units to *Ions* multiplies each point by its scan's injection time, Skyline's own convention
  (`intensity x injection time / 1000`), and divides by the α of the analyzer that recorded the scan
  when the instrument has one (see [Settings](#settings)), so ion counts compare across instruments.
- **XICs for any number of peptides**, with no top-N cap: per peptide (the default for up to 100
  peptides), one per protein, or one summed trace. Per peptide, each charge state is its own trace,
  labelled as in the spectrum ("WYNLAIGSTC[+57]PWLK 2+") and drawn in its peptide's color, lighter for
  the higher charges. The XICs
  use the peptides' MS1 precursor isotopes or their MS2 document transitions. Selecting a protein draws
  all of its peptides.
- **Integrated peaks.** By default each XIC is drawn only between
  Skyline's integration boundaries in this file, so the trace is the peak Skyline integrated. Settings
  (Chromatogram) can show the minute around each peak as well.
- **Each signal counted once.** A summed or per-protein XIC adds up the peaks its precursors claimed
  inside their integrated peaks, each peak once. A peptide listed under two proteins, or two precursors
  whose windows catch the same peak, never count the same signal twice, so a summed XIC stays at or
  below the TIC. Inside the integrated peaks, the sum of every peptide's MS1 XIC equals the *Assigned* signal.
- **XIC axis.** The XICs have their own axis on the right by default: a peptide's fragment XIC is often a
  millionth of an MS1 TIC. Clear *Scale XICs separately* in Settings (Chromatogram) to put every trace on one axis,
  so an XIC shows as the fraction of the TIC it is.
- **Legend.** With more than one run trace drawn, a legend in the upper right corner names them. Hide it in
  Settings (Chromatogram) to see the signal behind it.
- **Trace colors.** Settings (Chromatogram) set the colors of the TIC, base peak, Assigned, Peptide-like, Glyco,
  -H3PO4 and summed XIC traces.
- **Click a peptide's trace** to open the spectrum at that point, with that peptide in focus.
- **The time axis stays on the whole run** while the TIC, base peak or assigned trace is drawn, so
  clicking from protein to protein keeps the view. With the XICs drawn alone, a new selection of up
  to 50 traces is zoomed to.

![Per-peptide XICs of fibrinogen gamma over the MS1 TIC, and an annotated MS2 spectrum](docs/images/xic-per-peptide-ms2.png)

*Fibrinogen gamma's 36 peptides selected in Skyline: their MS2 fragment XICs (right axis) over the
whole-run MS1 TIC. Clicking a trace at 11.46 min opened that DIA scan: six document peptides share
the 3 m/z window, and TNLLQVC[+57]ER's b and y ions explain 15% of its signal. Peaks marked `*` match more than
one ion; they are navy when no peptide is focused and the ions belong to more than one precursor. No peptide is drawn black or grey: grey peaks are
unassigned, black ones peptide-like envelopes no document peptide explains.*

![XICs of every peptide in the document across the whole run](docs/images/xic-every-peptide.png)

*No top-N cap: all 60,161 peptides of the document, one MS1 XIC per precursor, across the 24-minute
run (intensity zoomed to the bulk of the peaks).*

- **Assigned signal.** The *Assigned* toggle draws, under the TIC, the signal claimed by document
  peptides inside their integrated peaks. Each peak counts once, however many peptides claim it
  (Skyline-PRISM's ion-accounting rule).

![MS1 TIC with the signal assigned to document peptides beneath it](docs/images/chromatogram-assigned.png)

### Peptide-like signal

*The algorithms in detail: [Feature finding](docs/feature-finding.md).*

How much of a run's signal could be peptides, and how much of that the document explains. While a file is
read, Glimpse finds the isotope envelopes in every MS1 scan, and in every MS2 scan of a DIA run, on worker
threads, with a C# port of Hardklor (Hoopmann et al., Anal. Chem. 2007). After the pass it links them across
scans as Bullseye's Kronik does (Hsieh et al., J. Proteome Res. 2010): an envelope found in at least 2 scans,
at the same charge within 10 ppm, with one missed scan allowed, is peptide-like. MS2 envelopes are linked
within each isolation window; DDA runs are MS1 only.

The **Peptide-like** trace sums the peaks of those envelopes in each scan, next to the TIC and the Assigned
trace: the gap between Peptide-like and Assigned is signal that looks like peptides but no document peptide
explains, and the rest of the TIC is signal there is little chance to identify. Settings (Peptide-like) hold the
Hardklor settings (highest charge state, overlapping envelopes kept, minimum isotope dot product) and the
Kronik settings (mass tolerance, missed scans, fewest scans). The defaults are Skyline's and Kronik's except a
minimum isotope dot product of 0.85 (Skyline 0.9) and 2 scans (Kronik 3). In the spectrum, the
envelopes behind that gap are drawn in black and labeled with their monoisotopic m/z and charge
(`542.29 2+`, decimals set in Settings), next to the document peptides' colored ions; *Peptide-like* above the
spectrum turns them off. Settings can restrict MS1 to
multiply charged envelopes; MS2 counts every charge. Ion trap scans (a Stellar, a Tribrid's linear ion trap)
are not searched: they cannot resolve the isotopes of multiply charged ions.

The isotope model uses pwiz's isotope tables with 13C at 1.084% (Dwight Matthews' value, as in IDCalc and
Hardklor) and spaces isotope peaks by 1.00286864 Da, Monocle's averagine spacing (Rad et al., J. Proteome Res.
2021), which fits observed isotope peaks within about 1 ppm. With Hardklor's own spacing the port finds exactly
Hardklor.exe's envelopes (agreement with Monocle's spacing is in [Feature finding](docs/feature-finding.md)).

On a 174,000-spectrum Orbitrap Astral Zoom DIA run the search finished 6 s after the pass, finding 72% of the
MS1 signal and 38% of the MS2 signal peptide-like (with Skyline's minimum isotope dot product of 0.9 and Kronik's
3 scans; Glimpse's defaults of 0.85 and 2 scans find more).

The search is saved beside the raw file as `run.hk` (or in `%LOCALAPPDATA%\SkylineGlimpse\cache` when that
folder cannot be written), and reopening the file reads it instead of searching again. It is a Parquet file
with one row per isotope envelope ([its columns](docs/file-formats.md#runhk)), replaced when the raw file, the
search settings, the isotope model or the *Centroid* choice change. For the run above it is 396 MB, written in
4 s and read in 5 s.

### Glycopeptide and phosphate-loss spectra

*The rules in detail: [Feature finding](docs/feature-finding.md#8-glycopeptide-and-phosphate-loss-msms-flags).*

While a file is read, Glimpse keeps every MS/MS peak near an oxonium ion or a precursor's loss of phosphoric
acid, however weak, with its rank among all the spectrum's peaks, and classifies the spectra by their fragments
afterwards (again, without reading the file, when the settings, the document's MS/MS tolerance or the
peptide-like search change). Peaks are matched with the document's MS/MS tolerance; without a document,
GlyCounter's 15 ppm, or 0.5 m/z for ion trap spectra. Profile spectra are not classified, as they are not
searched for envelopes.

As Kronik links MS1 envelopes, a fragment counts only when it persists: the kept peaks of each isolation
window's spectra are linked across time by the same Kronik code, and a peak must be linked in at least 2
spectra with 1 missed spectrum allowed (2 of 3 in a row).

**DIA: persistence, and regions.** A DIA spectrum holds 20 to 100 peptides, and a glycopeptide's oxonium ions
can be 1% of another peptide's fragments, so no rank or share of the TIC is asked of them. Instead Kronik links
findings across each window's spectra, and the linked runs are retention-time regions:

- **Glyco:** the oxonium ions of one glycopeptide rise and fall together. Each ion's persistent fragment is
  clustered with others that peak within a spectrum of it and whose profiles correlate (0.8), and a cluster with
  enough ions (GlyCounter's number, below) is a glycopeptide: the spectra where they are found together, at least
  2, are likely glycopeptides. Other peptides' fragments that happen to sit near an oxonium ion persist too, but
  peak at their own times. On a HeLa run without enrichment this leaves 497 spectra of 97,500 (62 regions),
  against 84,860 when the ions only had to persist; at ion-trap resolution, decoy ions form as many clusters, so
  a region there is a place to look.
- **-H3PO4:** a loss of phosphoric acid (-49.0 m/z at 2+, -32.7 at 3+) from a precursor is flagged when the
  same precursor (m/z and charge) loses it in neighboring spectra. A peak that is one precursor's loss in one
  spectrum and another's in the next is chance, not a phosphopeptide. Experimental: on an unenriched Astral
  run few of these regions are phosphopeptides DIA-NN identified. The precursors are the persistent
  peptide-like envelopes in the window in the MS1 scan just before the spectrum, and those left unfragmented in
  the spectrum itself.

**DDA: GlyCounter's rules.** A spectrum whose window does not repeat is judged alone:

- **Glyco:** GlyCounter's oxonium-ion rules (Riley lab,
  [riley-research/GlyCounter](https://github.com/riley-research/GlyCounter)): enough of its 17 common oxonium
  ions (or all 60) among the 25 most intense peaks (8; 5 when Hex, 163.06, is among them), making up at least
  20% of the TIC (15% with Hex). ETD, ECD and EThcD spectra need half GlyCounter's ions and 5% of the TIC
  (none with Hex, which takes 5% off), whatever the TIC setting, and are searched twice as deep.
- **-H3PO4:** the precursor (the selected ion, or an envelope as above) loses phosphoric acid as one of the
  spectrum's 10 most intense peaks.

Only the oxonium ions inside a spectrum's scan range are looked for and counted toward GlyCounter's number:
an Astral or Stellar MS/MS scan from 200 m/z holds 11 of the 17 common ions, and needs 5.

Settings (Glyco and phospho) change the ions looked for and needed, the DDA TIC fraction, depth and loss rank,
and the persistence rules.

The **Glyco** and **-H3PO4** checkboxes on the Chromatogram tab shade each DIA region and draw a point for each
flagged spectrum, at its oxonium-ion signal or its loss peak; in DIA they show how many regions and spectra
were found. Beside the TIC or another run trace the points have their own axis on the right, as that signal is a
hundred-thousandth of an MS1 TIC. A glycopeptide region is one elution: where oxonium ions persist through
several glycopeptides in a row, the region is cut at each valley at half height. *Glyco MS/MS* and *-H3PO4 MS/MS* in Scans make the arrow keys step through the flagged spectra. A
flagged spectrum labels its oxonium ions and loss peak, and its title says why it was flagged.

While **Glyco** is checked, a spectrum with oxonium ions also labels its **glycan Y ions**, the ions Orion scores:
the intact peptide alone (`pep`) and with the first sugars of its glycan (HexNAc, HexNAc2, HexNAc2-Hex1-3, the
core fucose, and HexNAc-Hex for O-glycans), at 1+ to 3+. This is for likely glycopeptides, and in DDA for any
spectrum with oxonium ions. For a document peptide in the spectrum with a glycosylation site, at least 2 ions
with a sugar must match, one of them peptide + HexNAc. With none, the peptide's mass is found from the ladder itself: an
intense peak taken as peptide + HexNAc with at least 4 of the ions at one charge (not at ion-trap resolution),
and the title gives that mass.

### Charge states

*In detail: [Feature finding](docs/feature-finding.md).*

The tab beside Heatmap shows the run's persistent peptide-like MS1 features (Hardklor envelopes linked across
scans by Kronik, as above) by charge state, from 1+ up to Hardklor's highest charge, as bars: the **number of
features**, or their **total signal**. Each bar is split into features assigned to a document peptide (green,
the Assigned trace's color) and those without one (black, as the spectrum draws them), stacked or side by side.
With no Skyline document every feature is unassigned. Hovering over a bar gives its numbers.

- **Assigned** means the document claims the base peak of the feature's most intense envelope (Kronik's seed,
  its apex) in that scan: the peak is one of a precursor's MS1 isotope transitions (M to M+2 when the
  document has none), inside the document's extraction tolerance and Skyline's integrated peak. These are the
  peaks the Assigned trace and the assigned-fraction heatmap count, and it is the spectrum's own test applied
  at the apex: in the spectrum at that scan the envelope is drawn in a peptide's color, not in black. A
  feature whose apex falls outside Skyline's integration boundaries is unassigned even when the peptide claims
  its tails. The peak is matched by its m/z, which the document pass records with each claim, so a search read
  back from a `.hk` file is assigned the same way.
- **Total signal** sums, over the scans a feature was found in, its envelope's intensity as Hardklor reports it
  (the model distribution scaled to the observed peaks), in the chosen Units. Ions convert each scan with its
  own injection time and analyzer α; a feature with a scan that has no injection time has no ion count and is
  left out of the sums (the summary line says how many).
- Only MS1 features count. DIA window features are fragment ions, mostly 1+, linked within each isolation
  window, so their charge states say nothing about the run's peptides. 1+ features are shown even when Settings
  restrict the Peptide-like trace to multiply charged envelopes: singly charged signal is mostly not peptides,
  which is what this view shows.

### Heatmaps

m/z by retention time, for MS1 (peaks binned by m/z) or MS2 (each scan's signal across its isolation
window). Click any cell to open that spectrum. Three values can be shown:

- **Intensity**, linear with the brightest 5% of cells saturated (so faint signal still shows), or on
  a log scale.

  ![MS1 intensity heatmap](docs/images/heatmap-ms1-intensity.png)

- **Peptides per spectrum** (MS2): how many document precursors are co-isolated in each MS2 scan,
  inside the precursor range Skyline extracts from it (by the document's isolation scheme) and inside
  their integrated peak at that time, on a linear scale. This shows where the method is crowded.

  ![MS2 peptides-per-spectrum heatmap](docs/images/heatmap-ms2-peptides-per-spectrum.png)

- **Assigned fraction**: the share of each scan's signal that document peptides explain.

  ![MS2 assigned-fraction heatmap](docs/images/heatmap-ms2-assigned-fraction.png)

### Annotated spectra

- **Every document peptide in the spectrum is labeled**, its peaks colored by peptide. In MS1, a
  precursor's isotope peaks are all colored as its own, and its monoisotopic peak is labeled with its
  peptide and charge ("AGYVLHR 2+"), as peptide-like envelopes are; in MS2, fragments carry their ion
  names ("y7", "b4++"). A precursor's MS1 isotopes are the ones the document extracts (M to M+2 with
  Skyline's usual Count 3); Settings can extend them past that while the signal is there. A peak that
  matches more than one ion is marked with `*`, and the hover tooltip
  lists every owner. A peptide listed under several proteins is one peptide here: labeled, listed and
  counted once.
- **The legend** lists the peptides in the spectrum with the share of signal each explains. Click one
  to focus it and dim the rest.
- **Choose what is labeled**, as in Skyline's spectrum graph: the document's transitions, the ions
  found in the library spectrum, or all ions of the chosen types (a, b, c, x, y, z, z• and z') and charges. The
  types, the charges, m/z values and showing every ion on a shared peak are in Settings (Spectrum).
- **Step through scans** with the arrow keys.

![MS2 spectrum zoomed to 180-1050 m/z: b and y ions of several co-isolated peptides, colored by peptide](docs/images/spectrum-ms2-labels.png)

*The DIA scan above, zoomed: each fragment is colored by its peptide and named by its ion, and the
legend gives each peptide's share of the scan's signal and the number of its ions matched.*

![Zoomed MS1 spectrum: precursor isotope peaks colored by peptide, each envelope labeled at its monoisotopic peak](docs/images/spectrum-ms1-labels.png)

*An MS1 spectrum at 14.80 min, zoomed to 655-672 m/z: the isotope envelopes of KANLQIDQINTDLNER 3+,
LASTLVHLGEYQAAVDGAR 3+ and ALQQYTLEPSEKPFDLK 3+ (peaks 0.33 m/z apart), colored by peptide.
(Screenshot from an earlier version, which also named every isotope peak; each envelope is now labeled
once, at its monoisotopic peak.) Gray peaks belong to no document peptide.*

### Properties panel

A panel you can show or hide, modeled on Skyline's Full-Scan properties:

- **File:** path, replicate, instrument, acquisition date, and the number of spectra and isolation
  windows.
- **Acquisition:** scan number, MS level, retention time, isolation window, injection time,
  dissociation method, and the analyzer that recorded the scan, with its ion calibration α.
- **Spectrum statistics:** peak count, TIC in intensity and ions, base peak, and how many peptides and
  how much signal are assigned.
- **Focused peptide:** protein, gene, modified sequence, charge, integrated peak, detection q value,
  and dot products.
- **Library match:** the BiblioSpec entry's source and ID files, score, library retention time, and a
  dot product against the spectrum on screen.

### Selecting proteins and peptides

In Glimpse's document tree, click a protein, peptide or precursor to select it. Ctrl+click adds or
removes one, Shift+click selects the rows from the last click to this one (Ctrl+Shift+click adds them),
and Ctrl+A selects every protein. Any mix works: several proteins, or peptides from different proteins.

With *Follow Skyline* on, the selection stays in step with Skyline's Targets view in both directions.
Selecting in Skyline selects and scrolls to the same elements in Glimpse, and selecting in Glimpse
selects them in Skyline. A selection of more than 1,000 elements is not sent to Skyline.

### Zooming

On any plot, left-drag a rectangle to zoom into it, scroll the wheel to zoom, middle-drag to pan, and
right-drag to stretch an axis. *Reset zoom* above the plot, a double-click or a middle-click returns to
the whole run or spectrum, with intensity from zero.

### Settings

*Every setting, its default and range: [Parameters](docs/parameters.md).*

*Settings...* on the toolbar opens these tabs, saved in `%LOCALAPPDATA%\SkylineGlimpse\settings.json`:

- **Plots:** font sizes (axis titles, tick labels, legend), and the axis frame and tick sizes. Text and lines
  grow with a larger plot unless you turn that off.
- **Chromatogram:** the legend, the XICs' own axis and integration boundaries, the color of each run trace, and
  the line widths.
- **Spectrum:** the ion types and charges labeled, the m/z and shared ions in the labels, and the sizes of labels
  and sticks.
- **Ion calibration:** the α of each instrument's analyzers. An Orbitrap or Astral reports
  `intensity = α x ions / injection time`, with α a fixed property of the analyzer, so ions are
  `intensity x injection time / 1000 / α`. The table starts with the values measured by Hsu et al.,
  J. Proteome Res. 2025, 24, 5742 (Table 1):

  | Instrument | Astral | Orbitrap | Ion trap |
  |---|---|---|---|
  | Orbitrap Astral Zoom | 1.31 | 10.30 | |
  | Orbitrap Astral | 1.53 | 10.62 | |
  | Orbitrap Exploris 480 | | 10.95 | |
  | Orbitrap Ascend | | 9.40 | 0.98 |
  | Orbitrap Fusion Lumos | | 15.44 | 1.09 |
  | Stellar | | | 0.97 |

  Add or edit rows for other instruments; the name must match the instrument shown in the Properties
  panel. A scan from an analyzer without a row, or from a file whose instrument model is unknown, uses
  α 1: ions are intensity x injection time / 1000.
- **Document peptides:** whether an MS1 precursor also claims isotopes past the ones the Skyline
  document extracts (off by default, as Skyline). When on, Glimpse continues from the document's last
  isotope to M+3, M+4, and so on, as long as each has a peak within the precursor tolerance and Hardklor's
  averagine model expects it at 1% or more of the most abundant isotope. It stops at the first missing
  peak, and does not start when the document's last isotope has no peak, which is how Hardklor keeps an
  envelope's peaks. The extra isotopes count as assigned signal and add to the precursor's MS1 XIC; only
  the monoisotopic peak is labeled. Changing it measures the open file's document signals again.
- **Peptide-like:** the Hardklor and Kronik search settings (see [Peptide-like signal](#peptide-like-signal)).
- **Glyco and phospho:** the oxonium-ion rules, the phosphate-loss rank and fragment persistence (see
  [Glycopeptide and phosphate-loss spectra](#glycopeptide-and-phosphate-loss-spectra)).

## Speed

Measured on a 69,000-precursor, 620,000-transition, 17-replicate document with Astral DIA runs:

| Step | Time |
|---|---|
| Read the document (targets, transitions, settings, library) | 4.5 s |
| Fetch one file's integrated peaks | 2-4 s |
| One pass over a 180,000-spectrum run, measuring every document peptide's signal in the same pass | about 50 s |

The TIC is drawn while the file is still being read, so the run takes shape within seconds.

The vendor reader, not the disk, limits a pass, so Glimpse reads a Thermo `.raw` file on several threads,
each with its own open copy of the file: one per four logical processors, up to six. mzML and mzXML are read
on one thread. Six readers read the run above 2.4
times faster than one; more add memory (about 0.5 GB each) but no speed.

## Install in Skyline

Requires Skyline-daily, the .NET 10.0 Desktop Runtime, and Windows 10 version 2004 or later. Glimpse talks to
Skyline over its JSON-RPC interface, which no Skyline release has yet (a future one will). Started from a
Skyline release, Glimpse says which version it found and that Skyline-daily, which installs beside Skyline, is
needed, then carries on standalone.

1. In Skyline, choose Tools > External Tools > Add > From File..., and pick `SkylineGlimpse.zip`.
2. Open a document with results, then choose Tools > Glimpse...

Glimpse connects to the document it was launched from and opens the replicate Skyline is showing.
Every data file imported into the document is listed under *File* (grayed when it is not on disk),
so any replicate is one pick away.

Glimpse reads Thermo `.raw`, mzML and mzXML for now (see [Vendor readers](#vendor-readers)).

### Without Skyline: the Start Menu

Glimpse also runs on its own, the way Skyline-PRISM does. Install the tool in Skyline once (above),
start it from the Tools menu, and click **Add to Start Menu** at the right of the toolbar. From then on
*Start > MacCoss Lab, UW > Skyline Glimpse* opens Glimpse without Skyline. (It first tries once to connect to the
Skyline that last advertised itself in `%USERPROFILE%\.skyline-mcp`, and runs on its own when that fails.) A Skyline tool zip
has no install step of its own, and Skyline keeps its tools in its program folder, which moves with
every Skyline update; Glimpse points the shortcut at the new folder each time it starts from the Tools
menu, so the shortcut survives updates.

Started that way (or as `SkylineGlimpse.exe <data file or .sky>`):

- **Open file...** browses a data file on its own: chromatograms, heatmaps and spectra, with its
  [peptide-like](#peptide-like-signal) isotope envelopes labeled by monoisotopic m/z and charge.
  What needs a document (XICs, assigned signal, document labels, Follow Skyline) is grayed, and its
  tooltip says why.
- **Open document...** opens a Skyline document (`.sky`). Glimpse runs the installed Skyline-daily (or
  Skyline) in the background, with no window, the way `SkylineRunner.exe` does, to export the same
  reports the Tools menu path reads: the document comes out exactly as Skyline sees it, peaks and all.
  One Skyline start exports all three reports (2.5 s for an 87-replicate document), then Glimpse opens
  the document's first result file found on disk. It adds its reports (*Glimpse Files*, *Glimpse
  Transitions*, *Glimpse Peaks*) to Skyline's report list and never saves the document. There is no
  Skyline window to follow, so Follow Skyline stays off.

## Build

*How the code is organized, threaded and tested: [Architecture](docs/architecture.md).*

Glimpse is .NET 10 / WPF / ScottPlot 5. It reads data files with
[ProteoWizard](https://github.com/ProteoWizard/pwiz)'s .NET readers, built from a checkout of pwiz master,
which it expects as a sibling:

```
<parent>/
  maccoss/skyline-glimpse/          (this repository)
  ProteoWizard/pwiz/                (the readers: pwiz master)
```

Point elsewhere with `-p:PwizDir=<path>/pwiz`, the `PWIZ_DIR` environment variable, or a `Pwiz.local.props`
beside `Pwiz.props` (not checked in; `Pwiz.props` shows its one line). The Thermo SDK is license-gated; `Directory.Build.rsp` passes `-p:IAgreeToVendorLicenses=true`
to every build. That flag does not reach the restore `dotnet build` and `dotnet test` run first, so on a
fresh pwiz checkout run `dotnet restore Glimpse.sln` once first, or set the `IAgreeToVendorLicenses`
environment variable to `true` (CI does).

```powershell
dotnet build Glimpse.sln
dotnet test Glimpse.sln
pwsh build/package-and-verify.ps1     # version check, tests, publish/SkylineGlimpse.zip, launch check
```

### Test data

The tests read a few instrument files that are not in this repository
([`TestData.cs`](tests/Glimpse.Tests/TestData.cs)). Each comes from the ProteoWizard checkout when it is
there, else from a cache in `%LOCALAPPDATA%\SkylineGlimpse\test-data` (or `GLIMPSE_TEST_DATA`), else it is
downloaded into the cache once and checked against its recorded size and SHA-256:

- pwiz's small Thermo test files (`BSA-FT-HCD.raw`, `BSA-FT-ETD.raw`, `small.RAW` and its mzML, 7 MB)
  from the public ProteoWizard repository on GitHub.
- A Stellar HeLa DIA run (1.5 GB mzML) from the lab's `MacCoss/DIA-Search-Test-Data` folder on
  [Panorama](https://panoramaweb.org/MacCoss/DIA-Search-Test-Data/project-begin.view), through curl and
  your netrc (`machine panoramaweb.org`, login `apikey`, a Reader API key). Without access the test passes
  without doing anything.

`GLIMPSE_BIG_RAW=<path to a .raw>` (optionally `GLIMPSE_BIG_RAW_MAX=<spectra>`) also times a pass over a
run of your own. `GLIMPSE_TEST_SKY=<path to a .sky with results>` reads that document with the installed
Skyline, as Open document... does (it never saves it).

### Continuous integration

[`ci.yml`](.github/workflows/ci.yml) runs on every pull request and push to `main`: it checks out
pwiz at the commit pinned in [`checkout-pwiz`](.github/actions/checkout-pwiz/action.yml),
runs the tests with a 90% line-coverage gate on every Glimpse project the tests reference (all but the WPF app), then packages and launch-verifies
`SkylineGlimpse.zip` and keeps it as a build artifact. The Panorama test (`Category=PanoramaData`) is skipped
there, since CI has no Panorama credentials. [`release.yml`](.github/workflows/release.yml) builds the zip for a `v*` tag and publishes
the GitHub Release.

### Test quality

```powershell
pwsh build/coverage.ps1      # line coverage of Glimpse's own code, per project and class
pwsh build/mutation.ps1      # Stryker.NET mutation testing: do the tests catch planted bugs?
```

Coverage shows which code the tests ran; the mutation score shows whether a wrong answer in that code
would have failed a test. Reports land in `build/mutation/<project>/reports/`, with the project named in lower
case without `Glimpse.` (`build/mutation/core/reports/mutation-report.html`).

### Releases

Versions follow Skyline-PRISM's CalVer scheme, `YY.feature.patch` (for example `26.1.0`), bumped only
at release time. Release notes accumulate in
[`release-notes/RELEASE_NOTES_next.md`](release-notes/RELEASE_NOTES_next.md); the release steps are in
[`CLAUDE.md`](CLAUDE.md#releases).

## Vendor readers

pwiz's readers, the Thermo reader among them, are **bundled for now**. Skyline will soon ship on .NET 10 with
them and every vendor reader in its own installation. Glimpse will then load those from the
running Skyline instead of carrying copies (`-p:GlimpseReaders=Skyline`, see `Pwiz.props`), and read
every format Skyline does. Only `Glimpse.Pwiz` touches pwiz types, so that switch is confined to one
project.

## Layout

| Project | |
|---|---|
| `src/Glimpse.Core` | Pure logic: document model, scan index, peptide assignment, chromatograms, heatmaps, XICs, ion calibration, each MS/MS spectrum's top peaks |
| `src/Glimpse.Features` | Signal found without the document: the Hardklor port and Kronik linking (peptide-like signal, the `.hk` cache), the charge-state summary, and the glycopeptide and phosphate-loss MS/MS flags |
| `src/Glimpse.Library` | BiblioSpec `.blib` reader |
| `src/Glimpse.Plotting` | ScottPlot plottables (spectrum sticks, many-trace XICs), the figure style, and the saved settings |
| `src/Glimpse.Pwiz` | The reader seam: `IMsDataSource` over pwiz, and `PwizEnvelopeModel`, the isotope model behind the Hardklor port |
| `src/Glimpse.Skyline` | Skyline JSON-RPC connection and report loading (vendored client in `external/SkylineTool`); reading a closed `.sky` with the installed Skyline; the Start Menu shortcut |
| `src/Glimpse.App` | WPF window and tool-inf manifest |
| `tests/Glimpse.Tests` | xUnit, using pwiz's Thermo test files and a fake Skyline that speaks its pipe protocol |
| `docs/logo` | The icon and logo drawings (SVG); `pwsh build/make-icon.ps1` renders them into `glimpse.ico` and the README logo |
