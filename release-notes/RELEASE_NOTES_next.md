# Skyline Glimpse vNEXT Release Notes

One-sentence summary of the release (written at release time).

## New Features

- **MS1 spectra label each document precursor once, at its monoisotopic peak** ("AGYVLHR 2+"), as
  peptide-like envelopes are labeled. Its M+1, M+2 (and M-1) peaks are still matched, colored and counted
  as its signal, and the hover tooltip still names them; they just carry no label of their own.
- **Settings > Document peptides can extend a precursor's MS1 isotopes past the document's** (M+3, M+4,
  ...) while each has a peak and Hardklor's averagine model expects at least 1% of the most abundant isotope,
  stopping at the first missing peak, as Hardklor keeps an envelope's peaks. The extra isotopes count as
  assigned signal (spectrum, assigned-signal trace and heatmaps) and add to the MS1 XIC. Off by default, so
  Glimpse matches Skyline's extraction unless you turn it on.

## Bug Fixes

## Performance
