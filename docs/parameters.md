# Glimpse parameters

Reference for every setting Glimpse keeps, and for the view options on the main window that change what it
shows. The algorithms behind them are described in [methods.md](methods.md) and
[feature-finding.md](feature-finding.md); the files Glimpse writes are in [file-formats.md](file-formats.md);
running it from Skyline is in [skyline-tool.md](skyline-tool.md).

## Where the settings are kept

*Settings...* on the toolbar opens a window with seven tabs: Plots, Chromatogram, Spectrum, Ion calibration,
Document peptides, Peptide-like, and Glyco and phospho. It opens at the tab used last. OK saves every tab to

```
%LOCALAPPDATA%\SkylineGlimpse\settings.json
```

There is one file per Windows user, shared by every Skyline document and data file.

- **Format.** Indented JSON. Keys are the property names below, spelled as written (PascalCase; there is no
  naming policy and no `[JsonPropertyName]`). Analyzers are written as text (`"Orbitrap"`, `"Astral"`,
  `"IonTrap"`).
- **Missing keys** take their defaults. An out-of-range number is brought into range when the file is read
  (the *Range* columns below), and a trace color that is not `#RRGGBB` goes back to its default.
- **An unreadable file** (bad JSON, a word where a number belongs) is not used at all: Glimpse starts with every
  default, copies the file to `settings.json.unreadable`, and says so when its window opens.
- **Saving** writes `settings.json.tmp` and then replaces `settings.json`, so a crash never leaves half a file.
  If the file cannot be written, the new settings still apply until Glimpse closes.
- **Several Glimpse windows** share the file. *Settings...* opens with what the file holds at that moment, and OK
  puts only the settings you changed into it, so one window does not undo what another saved (`SettingsStore`).
  When both changed the same setting the last OK counts; the calibration table, the ion types and the charges are
  one setting each. An open window takes up another's changes when you press OK in its own *Settings...*.

A file with only some keys, for example:

```json
{
  "Figures": { "AxisLabelFontSize": 22, "ScaleWithPlotSize": false },
  "IonCalibration": [
    { "Instrument": "Orbitrap Astral Zoom", "Analyzer": "Astral", "Alpha": 1.31 },
    { "Instrument": "Orbitrap Astral Zoom", "Analyzer": "Orbitrap", "Alpha": 10.30 }
  ],
  "HardklorMinIdotP": 0.9,
  "KronikMinScans": 3
}
```

## What a change costs

The settings ride on different stages, so a change redoes only the stage it belongs to:

| Effect | Settings | What happens after OK |
|---|---|---|
| **Redraw** | Plots, Chromatogram, Spectrum, Ion calibration, `PeptideLikeMs1MinCharge` | Every plot and the open spectrum are drawn again. Nothing is read or searched. The zoom is kept, except that `ScaleXicsSeparately` and `XicIntegratedOnly` scale the chromatogram again. |
| **Classify again** | Glyco and phospho | The MS/MS spectra are classified again from the peaks kept near the oxonium ions and the loss bands when the file was read. The file is not read. |
| **Measure the document again** | `ExtendMs1Isotopes` | A second pass reads the open file's spectra again to measure the document peptides' signals. The peptide-like search is not redone. |
| **Search again** | Hardklor and Kronik settings | The search runs while a file is read, so Glimpse asks whether to read the open file again now. *No* keeps the old search for this file; the next file opened uses the new settings. A saved search (`.hk` file) made with other settings is not used: the file is searched again. |

## Plots

Sizes for a plot of 1000 x 400 device-independent pixels. Text is in points, lines in pixels. JSON keys sit
under `Figures`. The sizes that belong to one plot are on the Chromatogram and Spectrum tabs.

| UI label | JSON key | Type | Default | Range | What it changes |
|---|---|---|---|---|---|
| Axis title font size | `Figures.AxisLabelFontSize` | number | `18` | 6 to 48 | Axis titles of every plot |
| Tick label font size | `Figures.TickLabelFontSize` | number | `16` | 6 to 48 | Numbers on the axes |
| Legend font size | `Figures.LegendFontSize` | number | `15` | 6 to 48 | Plot legends |
| Axis frame thickness | `Figures.FrameWidth` | number | `2` | 0.5 to 20 | The frame around each plot |
| Major tick length | `Figures.MajorTickLength` | number | `8` | 0.5 to 20 | |
| Major tick thickness | `Figures.MajorTickWidth` | number | `2` | 0.5 to 20 | |
| Minor tick length | `Figures.MinorTickLength` | number | `4` | 0.5 to 20 | |
| Minor tick thickness | `Figures.MinorTickWidth` | number | `1.5` | 0.5 to 20 | |
| Grow text and lines with the plot (up to 2.5 times) | `Figures.ScaleWithPlotSize` | true/false | `true` | | A plot larger than 1000 x 400 scales every size above by the square root of its area ratio, from 1 up to 2.5. Off keeps the sizes as set |

The window takes any positive number; the range is applied when OK is pressed (and again when the file is
read), so a font size of 60 becomes 48 and a line width of 0.1 becomes 0.5. *Restore defaults* puts back the
defaults of the tab it is on; the Chromatogram and Spectrum tabs have their own.

## Chromatogram

| UI label | JSON key | Type | Default | Range | What it changes |
|---|---|---|---|---|---|
| Show the legend | `ShowChromatogramLegend` | true/false | `true` | | Name the run traces in the plot's upper right corner, when more than one is drawn. Off: nothing covers the signal there |
| Scale XICs separately | `ScaleXicsSeparately` | true/false | `true` | | On: the XICs get their own axis on the right. Off: they share the TIC's axis |
| Draw XICs only inside Skyline's integration boundaries | `XicIntegratedOnly` | true/false | `true` | | On: each XIC only between Skyline's integration boundaries in this file, and a summed trace counts each claimed peak once. Off: 1 minute either side of the peak as well, and each distinct precursor is summed once |
| **Trace colors** | | | | | |
| TIC | `TraceColors.Tic` | `#RRGGBB` | `#000000` | | The TIC, also while a file is read |
| Base peak | `TraceColors.BasePeak` | `#RRGGBB` | `#1F4E9A` | | |
| Assigned | `TraceColors.Assigned` | `#RRGGBB` | `#2E8B57` | | The Assigned trace, and the document peptides' bars in the Charge states tab |
| Peptide-like | `TraceColors.PeptideLike` | `#RRGGBB` | `#C05A00` | | The Peptide-like trace. The spectrum's peptide-like envelopes stay black |
| Glyco | `TraceColors.Glyco` | `#RRGGBB` | `#B0007A` | | The Glyco points and regions, and the oxonium and glycan Y ions in the spectrum |
| -H3PO4 | `TraceColors.PhosphoLoss` | `#RRGGBB` | `#0F7F8F` | | The -H3PO4 points and regions, and the loss peak in the spectrum |
| Summed XIC | `TraceColors.SummedXic` | `#RRGGBB` | `#FF8C00` | | The one trace of XIC *Summed* |
| **Line widths** | | | | | |
| Run trace line width (TIC, base peak, ...) | `Figures.TraceWidth` | number | `2` | 0.5 to 20 | TIC, base peak, Assigned and Peptide-like traces. The Glyco and -H3PO4 points are 4 times this across |
| XIC line width (a few traces) | `Figures.XicWidth` | number | `2.5` | 0.5 to 20 | XICs when 20 or fewer are drawn. Past 20 traces they are drawn at 3/5 of this (1.5), however many, and always opaque |

Click a color to pick one in Windows' color dialog, or type its six hexadecimal digits; anything else is refused.
Behind XICs the run traces are drawn at 60% of their color. XICs per peptide and per protein have no color
setting: a peptide has the same color in its XIC, the spectrum and the list beside it.

## Spectrum

| UI label | JSON key | Type | Default | Range | What it changes |
|---|---|---|---|---|---|
| a, b, c, x, y, z, z•, z' | `LabelIonTypes` | list of `A`, `B`, `C`, `X`, `Y`, `Z`, `ZDot`, `ZPrime` | `["B", "Y"]` | | Fragment types labeled when *Label* is Library ions or All ions |
| precursor | `LabelPrecursor` | true/false | `true` | | The precursor is labeled too, for the same two |
| 1+ to 4+ | `LabelCharges` | list of whole numbers | `[1, 2]` | 1 to 4 | Fragment charges labeled for the same two |
| Add the observed m/z to each label | `LabelMz` | true/false | `false` | | |
| Show every ion a shared peak matches, not just the first | `LabelDuplicates` | true/false | `false` | | |
| Decimals of the m/z in peptide-like envelope labels | `PeptideLikeLabelDecimals` | whole number | `2` | 0 to 6 | Decimals in labels such as `542.29 2+` |
| Peak label font size | `Figures.PeakLabelFontSize` | number | `14` | 6 to 48 | Ion and envelope labels |
| Stick width | `Figures.StickWidth` | number | `1.5` | 0.5 to 20 | Peaks no peptide claims |
| Assigned peak stick width | `Figures.AssignedStickWidth` | number | `2.5` | 0.5 to 20 | Peaks a document peptide claims |

An empty `LabelIonTypes` or `LabelCharges` list is kept: no fragment is labeled for Library ions and All ions. In
a hand-edited file a charge outside 1 to 4 is dropped.

## Ion calibration

The α of each instrument's analyzers, used when *Units* is *Ions*:
`ions = intensity x injection time (ms) / 1000 / α`. A scan from an analyzer with no row, or from a file whose
instrument model is unknown, uses α 1 (Skyline's own convention: ions = intensity x injection time / 1000).

JSON key `IonCalibration`: a list of rows, each with three keys.

| Column | JSON key | Type | Allowed | Meaning |
|---|---|---|---|---|
| Instrument | `Instrument` | text | not empty | The instrument model as the data file names it, shown in the Properties panel. Matched ignoring case and surrounding spaces |
| Analyzer | `Analyzer` | `Orbitrap`, `Astral` or `IonTrap` | | The analyzer that recorded the scan |
| α | `Alpha` | number | above 0, finite | Signal per ion |

Defaults (Hsu et al., J. Proteome Res. 2025, 24, 5742, Table 1):

| Instrument | Astral | Orbitrap | Ion trap |
|---|---|---|---|
| Orbitrap Astral Zoom | 1.31 | 10.30 | |
| Orbitrap Astral | 1.53 | 10.62 | |
| Orbitrap Exploris 480 | | 10.95 | |
| Orbitrap Ascend | | 9.40 | 0.98 |
| Orbitrap Fusion Lumos | | 15.44 | 1.09 |
| Stellar | | | 0.97 |

- The window refuses a row without an instrument or with an α that is not a positive number, and a second row
  for the same instrument and analyzer. Empty rows are dropped.
- Reading `settings.json` drops rows without an instrument or a positive α. It does not refuse duplicates: the
  first row for an instrument and analyzer is the one used.
- No `IonCalibration` key (or `null`) gives the published table. An empty list (`[]`) is kept: no instrument
  is calibrated.
- *Restore published values* puts back the table above.

Changing it redraws everything shown in ions: chromatograms, XICs, the intensity heatmap, the Charge states
tab's total signal and the spectrum.

## Document peptides

| UI label | JSON key | Type | Default | What it changes |
|---|---|---|---|---|
| MS1: also claim isotopes past the document's while their signal is there | `ExtendMs1Isotopes` | true/false | `false` | Off: an MS1 precursor claims only the isotopes the Skyline document extracts (its precursor transitions, or M to M+2 when it has none), as Skyline does. On: it also claims M+3, M+4 and on, while each has a peak within the precursor tolerance and the averagine model expects it at 1% or more of the most abundant isotope. It stops at the first missing peak, and starts only when the document's last isotope has a peak. The extra peaks count as assigned signal and add to the precursor's MS1 XIC |

Changing it measures the open file's document signals again (a second read of the spectra, without the
peptide-like search). See [methods.md](methods.md).

## Peptide-like

The Hardklor and Kronik settings of the peptide-like search ([feature-finding.md](feature-finding.md)), and which
MS1 envelopes count.

| UI label | JSON key | Type | Default | Range | What it changes | Cost |
|---|---|---|---|---|---|---|
| MS1: count only multiply charged envelopes (2+ and up) | `PeptideLikeMs1MinCharge` | whole number | `1` (box clear) | 1 or 2 | `2` leaves 1+ MS1 envelopes out of the Peptide-like trace and the spectrum's black envelopes. MS2 envelopes of every charge count. The Charge states tab always shows 1+ | Redraw |
| **Hardklor settings** | | | | | | |
| Highest charge state | `HardklorMaxCharge` | whole number | `7` | 1 to 10 | Envelopes are tried at charges 1 up to this one. Also the highest bar of the Charge states tab | Search again |
| Overlapping envelopes kept (depth) | `HardklorDepth` | whole number | `2` | 1 to 10 | At most this many envelopes are kept whose base peaks lie within 0.5 m/z of each other; the least intense of the rest are dropped | Search again |
| Min isotope dot product | `HardklorMinIdotP` | number | `0.85` | 0.5 to 0.99 | How closely an envelope must match its model. Converted to Hardklor's correlation as Skyline does, cos((1 - idotp) x π/2): 0.85 gives 0.9724 | Search again |
| **Kronik settings** | | | | | | |
| Mass tolerance across scans | `KronikPpmTolerance` | number (ppm) | `10` | 0.1 to 100 | Envelopes in neighboring scans link when their monoisotopic masses are this close, at the same charge | Search again |
| Missed scans allowed in a row | `KronikGapTolerance` | whole number | `1` | 0 to 5 | A feature continues past this many scans in a row without its envelope | Search again |
| Fewest scans to be peptide-like | `KronikMinScans` | whole number | `2` | 1 to 20 | An envelope found in fewer scans than this is not peptide-like | Search again |

In the window each number's label ends with its range, for example *Highest charge state (1 to 10)*, and a
value outside it is refused. A hand-edited file is brought into range when read.

The *Centroid* checkbox on the toolbar is also part of the search: a saved search made with the other choice is
not used.

## Glyco and phospho

How MS/MS spectra are flagged as likely glycopeptides (oxonium ions) and as losing H3PO4, and how DIA regions are
found ([feature-finding.md](feature-finding.md#8-glycopeptide-and-phosphate-loss-msms-flags)). DDA spectra, whose
windows do not repeat, are judged alone by GlyCounter's rules; the settings marked DDA apply only to them. DIA
spectra are judged by persistence: the ions, or the same precursor's loss, in neighboring spectra of the window.
Every change here classifies the open file's spectra again without reading it.

| UI label | JSON key | Type | Default | Range | What it changes |
|---|---|---|---|---|---|
| Look for all 60 oxonium ions (else GlyCounter's 17 common ones) | `MsmsAllOxoniumIons` | true/false | `false` | | Which oxonium ions are looked for: GlyCounter's 17 common ones, or its full list of 60 |
| Ions needed (0 for GlyCounter's rule, up to 60) | `MsmsMinOxoniumIons` | whole number | `0` | 0 to 60 | Oxonium ions a spectrum needs (DDA: among its most intense peaks; DIA: co-eluting ones). `0` uses GlyCounter's rule, counting only the ions inside the spectrum's scan range (11 of the 17 common ones for an MS/MS scan from 200 m/z): 4 when fewer than 6 ions are looked for, half of them up to 15, else 8; 5 when Hex (163.06) is found (DDA: among the most intense peaks) and the rule asks for more. ETD, ECD and EThcD spectra need half of the rule's number. A number set here is used as is, for every dissociation |
| DDA: least fraction of the TIC | `MsmsMinOxoniumFraction` | number | `0.20` | 0 to 1 | DDA only. The share of the spectrum's TIC the oxonium ions found must make up. Hex lowers it by 0.05. ETD, ECD and EThcD spectra always use 0.05 (0 with Hex), whatever is set here |
| DDA: among the most intense peaks | `MsmsOxoniumDepth` | whole number | `25` | 1 to 25 | DDA only. An oxonium ion counts toward those needed only among this many of the most intense peaks. ETD, ECD and EThcD look twice as deep (50) |
| DDA: flag when among the most intense peaks | `MsmsPhosphoMaxRank` | whole number | `10` | 1 to 50 | DDA only. A spectrum is flagged -H3PO4 when the loss peak (-49.0 m/z at 2+, -32.7 at 3+) is at least this intense a peak |
| Missed spectra allowed in a row | `MsmsFragmentGapTolerance` | whole number | `1` | 0 to 5 | A fragment, or a precursor's loss, keeps persisting past this many spectra of its isolation window in a row without it |
| Fewest spectra a fragment or finding is in | `MsmsFragmentMinScans` | whole number | `2` | 1 to 20 | A fragment found in fewer of its window's spectra does not count; in DIA, a spectrum is flagged only when co-eluting oxonium ions together, or the same precursor's loss, are in this many spectra, which make a region. `1` counts every peak. DDA spectra are judged alone |

As on the Peptide-like tab, each number's label in the window ends with its range, and a value outside it is
refused.

Fixed in code, not settings:

- While the file is read, every MS/MS peak within 0.06 m/z (0.6 for an ion trap) of an oxonium ion or of a
  precursor's loss is kept, however weak, with its rank among all the spectrum's peaks (up to 255).
- In DIA, the oxonium ions of one glycopeptide co-elute: an ion joins a cluster when its fragment peaks within 1
  spectrum of the cluster's strongest ion and its profile correlates with it by at least 0.8.
- The H3PO4 loss is looked for from 2+ and 3+ precursors only.
- Peaks are matched with the Skyline document's MS/MS tolerance. With no document, or a tolerance Glimpse cannot
  use: 15 ppm (GlyCounter's), or 0.5 m/z for ion trap spectra. Fragments and precursor losses are linked across
  spectra with the same tolerance. A tolerance wider than the 0.06 m/z kept finds nothing more.

## View options on the main window

These are not saved: they start at their defaults when Glimpse opens. They change what is shown, and some change
the numbers. The options that are kept are in *Settings...* ([Chromatogram](#chromatogram), [Spectrum](#spectrum)).

| Control | Where | Default | Choices | What it changes |
|---|---|---|---|---|
| Centroid | Toolbar | on | on, off | Centroid profile spectra with the vendor algorithm. Applies when a file is opened, not to the open one. Part of the saved search's settings |
| Units | Toolbar | Intensity | Intensity, Ions | Intensity as recorded (ions/s for Orbitrap and Astral), or ion counts (see [Ion calibration](#ion-calibration)). A scan without an injection time has no ion count. Redraw |
| TIC, Base peak | Chromatogram | TIC on, Base peak off | | Which run traces are drawn |
| Scans | Chromatogram | MS1 (else the first level the run has) | MS1, MS2 (all windows), All scans, Glyco MS/MS and -H3PO4 MS/MS (when spectra are flagged), each isolation window (when the run has 500 or fewer) | Which spectra the chromatogram sums, and which the arrow keys step through |
| Assigned | Chromatogram | off | | The signal document peptides claim inside their integrated peaks, each peak once. Needs a document |
| Peptide-like | Chromatogram | off | | The peptide-like signal. Enabled once the search is done |
| Glyco, -H3PO4 | Chromatogram | off | | A point for each flagged spectrum. Enabled once the spectra are classified |
| XIC | Chromatogram | Off | Off, Summed, Per protein, Per peptide | While it is Off, or until you pick a mode, a new selection switches it to Per peptide, whatever its size |
| XIC level (the box after XIC) | Chromatogram | MS2 fragments | MS2 fragments, MS1 precursor | The document's fragment transitions, or its precursor isotopes |
| Level | Heatmap | MS1 | MS1, MS2 | |
| Value | Heatmap | Intensity | Intensity, Assigned fraction, Peptides per spectrum | Peptides per spectrum switches Level to MS2 and grays MS1 |
| Log scale | Heatmap | off | | Intensity only. Off: linear, with the brightest 5% of cells saturated |
| Value | Charge states | Features | Features, Total signal | Number of persistent MS1 features per charge, or their summed signal in the chosen Units |
| Stacked | Charge states | on | | Assigned and unassigned stacked in one bar, or side by side |
| Label | Spectrum | All ions | Document transitions, Library ions, All ions | Which ions are labeled for each peptide |
| Labels | Spectrum | on | | Draw peak labels at all |
| Peptide-like | Spectrum | on | | Draw the peptide-like envelopes no document peptide explains, in black with their m/z and charge |
| Follow Skyline | Document panel | on | | Keep the selection in step with Skyline's Targets view. Skyline's selection is polled every 600 ms; a selection made in Glimpse is sent to Skyline when it has 1,000 tree elements or fewer. Grayed without a connected Skyline |

## Defaults compared with the tools they come from

| Setting | Glimpse | Source tool | Effect |
|---|---|---|---|
| Hardklor highest charge (`HardklorMaxCharge`) | 7 | Skyline's Hardklor configuration: 7 | None |
| Hardklor depth (`HardklorDepth`) | 2 | Skyline: 2 | None |
| Min isotope dot product (`HardklorMinIdotP`) | 0.85 (correlation 0.9724) | Skyline: 0.9 (correlation 0.98769) | More envelopes accepted |
| Kronik mass tolerance (`KronikPpmTolerance`) | 10 ppm | Kronik: 10 ppm | None |
| Kronik missed scans (`KronikGapTolerance`) | 1 | Kronik: 1 | None |
| Kronik fewest scans (`KronikMinScans`) | 2 | Kronik: 3 | More features persist |
| Isotope peak spacing (fixed) | 1.00286864 Da (Monocle's averagine spacing) | Hardklor's Mercury spacing: about 1.0021 Da | Fits observed isotope peaks within about 1 ppm. With Hardklor's spacing the port finds exactly Hardklor.exe's envelopes |
| 13C abundance (fixed) | 1.084% | Hardklor, IDCalc and Skyline: 1.084%; pwiz's element table: 1.07% | None against Hardklor and Skyline |
| MS1 isotopes claimed (`ExtendMs1Isotopes`) | the document's | Skyline: the document's | None unless turned on |
| Ion count (`IonCalibration`) | intensity x injection time / 1000 / α | Skyline's LcPeakIonMetrics: intensity x injection time / 1000 | Ion counts 1/α of Skyline's for a calibrated instrument (about 1/10 for an Orbitrap) |
| Oxonium ions (`MsmsAllOxoniumIons`) | 17 common | GlyCounter's "Check Common Ions": 17 | None |
| Ions needed (`MsmsMinOxoniumIons`) | GlyCounter's rule | GlyCounter's rule | None |
| TIC fraction (`MsmsMinOxoniumFraction`) | 0.20 (ETD 0.05), DDA only | GlyCounter: 0.20 for HCD, 0.05 for ETD | None for DDA. In DIA no share of the TIC is needed: a glycopeptide among 20 to 100 peptides can be 1% of the signal |
| Oxonium depth (`MsmsOxoniumDepth`) | 25 (ETD 50), DDA only | GlyCounter: 25, twice for ETD | None for DDA. In DIA every persistent ion counts |
| Tolerance without a document (fixed) | 15 ppm; 0.5 m/z for ion trap spectra | GlyCounter: 15 ppm; its ion trap tolerance is in Da | |
| Fragment persistence (`MsmsFragmentMinScans`, `MsmsFragmentGapTolerance`) | 2 spectra, 1 missed | Glimpse's own; `MsmsFragmentMinScans` 1 counts every peak | Fewer flags from one-off peaks; in DIA, flags only where the ions co-elute, or a precursor's loss persists |

## Command line and environment

Skyline starts Glimpse as `SkylineGlimpse.exe $(SkylineConnection)` (tool-inf). The first argument is the
Skyline connection, unless it names a file or folder that exists:

- `SkylineGlimpse.exe <connection>` connects to that Skyline.
- `SkylineGlimpse.exe <data file or .sky>` opens it without Skyline, as *Open file...* or *Open document...*
  would.
- `SkylineGlimpse.exe` with no argument (the Start Menu shortcut) tries once to connect to the Skyline
  advertised most recently in `%USERPROFILE%\.skyline-mcp\connection-*.json`, if there is one, and otherwise
  starts on its own.

**Environment variables.** Glimpse reads none when it runs. Two are read by the build:

| Variable | Read by | Meaning |
|---|---|---|
| `PWIZ_DIR` | `Pwiz.props` | The root of the pwiz (master) checkout, when it is not the sibling checkout and `-p:PwizDir` is not given |
| `IAgreeToVendorLicenses` | MSBuild (as a property) | `true` builds the license-gated Thermo reader. `Directory.Build.rsp` passes it to every build, but not to the restore `dotnet build` and `dotnet test` run first; CI sets it as an environment variable, which the restore sees too |

`GLIMPSE_TEST_DATA`, `GLIMPSE_BIG_RAW`, `GLIMPSE_BIG_RAW_MAX` and `GLIMPSE_TEST_SKY` are read only by the tests
(see the README's Test data section).
