# Skyline Glimpse v26.3.1 Release Notes

Fixes the glycopeptide oxonium-ion check for DIA and for MS/MS scans that start at 200 m/z, and adds
documentation of how Glimpse works.

## New Features

- Added documentation in `docs/`, modeled on Skyline-PRISM's: the methods (ion counts, signal assignment,
  XICs, heatmaps, spectrum annotation), the feature finding (Hardklor port, isotope model, Kronik, charge
  states, glyco and phospho flags), every parameter, the Skyline tool, every file format read or written, and
  the architecture. Skyline's tool description and the Settings tooltip now name the newer features.

## Bug Fixes

- **DIA glycopeptide flags rest on co-elution, not on signal, and find retention-time regions.** GlyCounter's
  rules were written for DDA; a DIA spectrum holds 20 to 100 peptides, where a glycopeptide's oxonium ions can
  be 1% of another peptide's fragments, so the 25 most intense peaks and 20% of the TIC missed them. In DIA, the
  oxonium ions of a window are now clustered by co-elution: each ion's persistent fragment (Kronik, as for MS1
  features) joins others that peak within a spectrum of it with profiles that correlate (r ≥ 0.8), and a
  cluster with enough ions marks a glycopeptide, whatever their rank or share of the TIC. Each cluster is a
  region the chromatogram shades; the checkboxes show how many regions and spectra were found. DDA spectra,
  judged alone, keep GlyCounter's rules, and the Settings that apply only to them now say so.
- **Oxonium ions outside a spectrum's scan range are no longer counted among the ions it needs.** Astral and
  Stellar MS/MS scans start at 200 m/z, so HexNAc's fragments (126 to 186) and Hex (163) can never be seen
  there, yet GlyCounter's number counted all 17 common ions: 8 needed, of the 11 measurable. Only the ions inside
  the scan window are now looked for: 5 of 11 at 200 m/z. On a HeLa Stellar DIA run (no enrichment, ion trap,
  ± 0.5 m/z) this flags 497 of 97,500 spectra in 62 regions, up from 10 in 5; decoy ions (every ion shifted by
  ±3 or ±5 Da) form as many clusters there, so on unit-resolution DIA a glyco region is a place to look, not
  evidence of a glycopeptide. An Astral run of human brain (no enrichment) has none.
- The scan pass keeps every MS/MS peak near an oxonium ion or a precursor's loss, however weak, with its rank
  among all the spectrum's peaks, instead of only the 50 most intense peaks.
- **Experimental: DIA phosphate-loss flags rest on persistence.** A loss of H3PO4 is flagged when the same
  precursor loses it in neighboring spectra, whatever its rank, and each is a region. On an Astral run of
  human brain (no enrichment), 3 of its 365 regions are phosphopeptides DIA-NN identified: a loss 49 m/z below
  a co-eluting precursor is often chance in a dense window. DDA keeps GlyCounter's rank rule.
