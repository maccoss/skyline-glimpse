# Skyline Glimpse v26.4.2 Release Notes

Loads Skyline documents whose targets are small molecules or features without a peptide sequence.

## Bug Fixes

- **Documents with targets that are not peptides.** A Skyline document whose targets are small molecules, or
  features known only by their m/z, now loads with every target as its own row under its name, with its
  own color, transitions and peak. Skyline reports such targets without a sequence, and Glimpse merged
  every one in a list into a single target named `#N/A`. Their spectra are labeled with the document's
  transitions only. A list without a name is shown as `(no name)`.
