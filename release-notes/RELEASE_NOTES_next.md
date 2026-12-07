# Skyline Glimpse vNEXT Release Notes

One-sentence summary of the release (written at release time).

## New Features

- A Charge states tab beside Heatmap: bar plots of the run's persistent peptide-like MS1 features (Hardklor
  envelopes linked by Kronik) at each charge state, as the number of features or their total signal (in the
  chosen Units), split into features assigned to a document peptide (green) and those without one (black),
  stacked or side by side. A feature is assigned when the document claims the base peak of its most intense
  envelope, the spectrum view's test applied at the feature's apex. Searches read back from `.hk` files are
  assigned too: the document pass now records the m/z of each peak it claims.

## Bug Fixes

## Performance
