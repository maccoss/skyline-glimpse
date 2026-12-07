# Skyline Glimpse vNEXT Release Notes

One-sentence summary of the release (written at release time).

## New Features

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

## Bug Fixes

- **Started with a file to open, Glimpse no longer attaches to some other running Skyline.** A data file,
  `.sky` or Bruker `.d` folder on the command line now means standalone; only a launch with no arguments
  looks for a Skyline advertised in `~/.skyline-mcp`, and a stale one no longer leaves Glimpse
  "waiting for Skyline" for ten minutes. A `.d` folder was mistaken for Skyline's connection name.

## Performance
