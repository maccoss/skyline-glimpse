# Skyline Glimpse vNEXT Release Notes

One-sentence summary of the release (written at release time).

## New Features

- **Glycan Y ions.** While Glyco is checked, a likely glycopeptide's spectrum (in DDA, any with oxonium ions) also labels its glycan Y ions,
  the ions Orion scores: the intact peptide alone and with HexNAc, HexNAc2, HexNAc2-Hex1-3, the core fucose and
  (O-glycans) HexNAc-Hex, at 1+ to 3+. A document peptide in the spectrum with a glycosylation site is labeled
  when at least 2 of them with a sugar match, one being peptide + HexNAc. With no such peptide, the peptide's mass is found from the ladder itself (an
  intense peak as peptide + HexNAc, with at least 4 ions at one charge; not at ion-trap resolution), and the
  spectrum's title gives it.

## Bug Fixes

## Performance

## Breaking Changes

- **Building from source:** moved the build to ProteoWizard master, where the .NET readers moved from `pwiz-sharp/` into the classic
  `pwiz/` layout. `PwizDir` (or the `PWIZ_DIR` environment variable, or a `Pwiz.local.props`) names the root of the
  pwiz checkout, replacing `PwizSharpDir` / `PWIZ_SHARP_DIR`. `Glimpse.sln` no longer lists the pwiz projects, so it
  builds wherever the checkout is.
