# Skyline Glimpse v26.4.1 Release Notes

Makes glycopeptide and phosphate-loss findings easier to read: flagged spectra on their own chromatogram axis,
one region for each elution, labels that are no longer dropped, visible XIC traces, and no pink peptides.

## New Features

- **Flagged spectra on their own axis.** Beside the TIC or another run trace, the Glyco and -H3PO4 points on the
  chromatogram have their own intensity axis on the right. They used to share the TIC's, where an oxonium-ion sum
  of 1E5 lay flat under an MS1 TIC of 1E10.
- **One glycopeptide region for each elution.** A DIA region is cut at each valley at half height in its
  oxonium-ion signal. On an enriched sample, oxonium ions that persisted through many glycopeptides in a row made
  one region eight minutes long.
- **No peptide is pink.** Peptide colors no longer include pink, magenta or pale tints, and a peak shared by
  several precursors is navy instead of magenta: pink in a spectrum now always means an oxonium or glycan Y ion.
  Peptides keep a stable color, but most change from the one they had.

## Bug Fixes

- XIC traces of a large selection are no longer too faint to see: every trace is drawn opaque (past 20 traces they
  fell to 59% opacity) and no thinner than 3/5 of the XIC line width (past 200 traces they fell to 2/5, 1 pixel).
- A flagged peak that a document peptide's fragment also matches now names both, as in `b6 / -H3PO4 2+`; the
  -H3PO4, oxonium or glycan Y ion label used to be dropped. Where two labels would overlap, a peptide fragment,
  oxonium ion, glycan Y ion or loss keeps its label over the m/z label of an unexplained envelope.
- A selection of more than 100 peptides no longer switches the XICs to one summed trace: until you pick a mode,
  every selection is drawn *Per peptide*, the whole document included. A Shift+click range that passed 100
  peptides used to turn the traces into a single orange line.
- A DDA glycopeptide spectrum whose precursor charge the instrument reported too low no longer loses its glycan Y
  ion labels: when no ladder fits under the precursor at the reported charge, each higher charge to 6+ is tried,
  and a ladder found that way needs 5 ions instead of 4.
