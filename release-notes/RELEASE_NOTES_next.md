# Skyline Glimpse vNEXT Release Notes

One-sentence summary of the release (written at release time).

## New Features

## Bug Fixes

- **Fixed: started from a Skyline release, Glimpse called Skyline "busy" and kept trying for 10 minutes.**
  Glimpse talks to Skyline over its JSON-RPC interface, which so far only Skyline-daily has. A Skyline
  release launches Glimpse anyway, but never answers, so Glimpse said "Waiting for Skyline (it is busy)..."
  and retried every 5 s. Glimpse now checks for the JSON-RPC pipe first, and when only Skyline's older tool
  pipe is there it says which Skyline it was started from (for example "Skyline 26.1.0.142"), that
  Skyline-daily is needed for now and installs beside Skyline - or, from an old Skyline-daily, to restart or update it -
  and carries on standalone within 3 seconds. The check is on the pipe, not the version number, so a Skyline
  release that has the interface will connect.

## Performance

## Breaking Changes
