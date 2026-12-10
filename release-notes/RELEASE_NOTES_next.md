# Skyline Glimpse vNEXT Release Notes

One-sentence summary of the release (written at release time).

## New Features

## Bug Fixes

## Performance

## Breaking Changes

- **Building from source:** moved the build to ProteoWizard master, where the .NET readers moved from `pwiz-sharp/` into the classic
  `pwiz/` layout. `PwizDir` (or the `PWIZ_DIR` environment variable, or a `Pwiz.local.props`) names the root of the
  pwiz checkout, replacing `PwizSharpDir` / `PWIZ_SHARP_DIR`. `Glimpse.sln` no longer lists the pwiz projects, so it
  builds wherever the checkout is.
