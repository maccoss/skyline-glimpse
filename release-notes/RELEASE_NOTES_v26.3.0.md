# Skyline Glimpse v26.3.0 Release Notes

Runs Glimpse without Skyline, flags glycopeptide and phosphate-loss MS/MS spectra, and adds a Charge states tab.

## New Features

- **MS1 spectra label each document precursor once, at its monoisotopic peak** ("AGYVLHR 2+"), as
  peptide-like envelopes are labeled. Its M+1, M+2 (and M-1) peaks are still matched, colored and counted
  as its signal, and the hover tooltip still names them; they just carry no label of their own.
- **Settings > Document peptides can extend a precursor's MS1 isotopes past the document's** (M+3, M+4,
  ...) while each has a peak and Hardklor's averagine model expects at least 1% of the most abundant isotope,
  stopping at the first missing peak, as Hardklor keeps an envelope's peaks. The extra isotopes count as
  assigned signal (spectrum, assigned-signal trace and heatmaps) and add to the MS1 XIC. Off by default, so
  Glimpse matches Skyline's extraction unless you turn it on.
- **Glimpse runs without Skyline, from the Start Menu.** As in Skyline-PRISM, **Add to Start Menu** on
  the toolbar creates *Start > MacCoss Lab, UW > Skyline Glimpse*, which opens Glimpse with no Skyline
  running. Skyline moves its tools to a new folder with every update, so Glimpse re-points the shortcut
  at the current build each time it starts.
- **Open a Skyline document from Glimpse.** **Open document...** reads a `.sky` with the installed
  Skyline-daily (or Skyline), run in the background with no window (the SkylineRunner mechanism, ported
  from Skyline-PRISM). One Skyline start exports the file, transition and peak reports as Parquet, with
  the same columns the Tools menu path asks for, so the document, its peaks and its settings are the
  ones Skyline has. Glimpse then opens the document's first result file found on disk.
  `SkylineGlimpse.exe <file.sky>` does the same from the command line.
- **A cleaner window without a document.** Started on its own, Glimpse grays what needs a Skyline
  document (XICs, assigned signal, document labels) or a Skyline window (Follow Skyline), each with a
  tooltip saying why, and says how to open a data file or a document.
- **A Charge states tab** beside Heatmap: bar plots of the run's persistent peptide-like MS1 features (Hardklor
  envelopes linked by Kronik) at each charge state, as the number of features or their total signal (in the
  chosen Units), split into features assigned to a document peptide (green) and those without one (black),
  stacked or side by side. A feature is assigned when the document claims the base peak of its most intense
  envelope, the spectrum view's test applied at the feature's apex. Searches read back from `.hk` files are
  assigned too: the document pass now records the m/z of each peak it claims.
- **Glycopeptide and phosphate-loss MS/MS spectra.** Glimpse flags MS/MS spectra that are likely
  glycopeptides by GlyCounter's oxonium ions and rules (Riley lab), and spectra whose precursor (in the MS1
  scan before, left in the spectrum, or selected by DDA) loses H3PO4 as one of its most intense peaks. As
  for MS1 envelopes, a fragment counts only when Kronik links it across the spectra of its isolation window
  (2 of 3 by default). The Chromatogram tab's **Glyco** and **-H3PO4** checkboxes mark the flagged spectra,
  the Scans list steps through them, and the spectrum labels the oxonium ions and the loss peak. Peaks are
  matched with the document's MS/MS tolerance (without a document 15 ppm, or 0.5 m/z for ion trap spectra); Settings > Glyco and phospho
  holds the rules, including fragment persistence.

## Bug Fixes

- **Started with a file to open, Glimpse no longer attaches to some other running Skyline.** A data file,
  `.sky` or Bruker `.d` folder on the command line now means standalone; only a launch with no arguments
  looks for a Skyline advertised in `~/.skyline-mcp`, and a stale one no longer leaves Glimpse
  "waiting for Skyline" for ten minutes. A `.d` folder was mistaken for Skyline's connection name.

