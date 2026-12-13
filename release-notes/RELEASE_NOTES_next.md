# Skyline Glimpse vNEXT Release Notes

One-sentence summary of the release (written at release time).

## New Features

- **Added a Documentation page to the Skyline Tool Store listing.** The tool zip now carries
  `tool-inf/docs/index.html`, which skyline.ms shows as a **Documentation** button: a one-page guide to
  installing Glimpse, starting it, the window, the chromatogram, heatmap and spectrum views, settings and ion
  counts, and running it without Skyline, with five of the README's screenshots and links to the full
  documentation on GitHub. It is refreshed with every upload. `build/verify-tool.ps1` now fails a zip without
  the page, or whose page refers to a file the zip lacks.

## Bug Fixes

- **Fixed: the Tool Store's "More Information" link went to skyline.ms instead of Glimpse's own page.** The
  tool manifest gave `https://skyline.ms` as the provider URL, which Skyline and skyline.ms show as that link.
  It now goes to https://github.com/maccoss/skyline-glimpse/, where the documentation is.

## Performance

## Breaking Changes
