# Skyline Glimpse vNEXT Release Notes

One-sentence summary of the release (written at release time).

## New Features

- **The chromatogram's legend can be hidden.** It covered part of the plot's upper right corner. Clear
  *Legend* above the chromatogram to hide it; the zoom is kept, and Glimpse remembers the choice.

## Bug Fixes

- **Fixed: started from a Skyline release, Glimpse called Skyline "busy" and kept trying for 10 minutes.**
  Glimpse talks to Skyline over its JSON-RPC interface, which so far only Skyline-daily has. A Skyline
  release launches Glimpse anyway, but never answers, so Glimpse said "Waiting for Skyline (it is busy)..."
  and retried every 5 s. Glimpse now checks for the JSON-RPC pipe first, and when only Skyline's older tool
  pipe is there it says which Skyline it was started from (for example "Skyline 26.1.0.142"), that
  Skyline-daily is needed for now and installs beside Skyline - or, from an old Skyline-daily, to restart or update it -
  and carries on standalone within 3 seconds. The check is on the pipe, not the version number, so a Skyline
  release that has the interface will connect.
- **Fixed: a document with both peptides and small molecules failed to load from a running Skyline with
  "Unknown column 'ProteinName'".** Skyline names report columns by its UI mode and puts itself in mixed mode
  for such a document, where the list column is `MoleculeListName`. Glimpse now asks Skyline for its mode
  before each report and uses that mode's names, and asks again if the mode changes midway. In proteomic
  mode, which hides molecule names and used to fail on `MoleculeName`, a molecule is shown under its precursor
  m/z and the log suggests mixed mode. Small molecule mode loads too, with every target read as a molecule.
  If the mode is changed after the targets load, each peak is still found, by its precursor m/z. The peak of a
  feature Skyline knows only by its m/z is now found as well, from a running Skyline and from Open document;
  before, it was named by m/z but its peak never matched.

## Performance

## Breaking Changes
