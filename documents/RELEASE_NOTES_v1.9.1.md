# D365FO Deploy Portal — Release Notes v1.9.1

UI layout release. No changes to the deployment engine.

## Tables
- Packages, History and Deploy use fixed column widths: they no longer run past the window, and package names are never truncated.
- History: the "Started" column is gone (still on the deployment page); durations are shown to the minute.
- Deploy: size and upload date sit under the package name, the URL under the environment name. Sorting by size and the "Created" column are removed.
- Environments: Tenant ID, App ID and Secret columns are removed (IDs are in the tooltip of the "Service principal" chip). One primary button. An unset type reads "Not set".

## Fixes
- History date range filter no longer balloons or pushes the calendar button off the page.
- Deployment log: timestamp, level and message no longer overlap.
- Settings: numeric fields are no longer full width.
- Package page: the summary is one line of "Label: value".

🤖 Generated with [Claude Code](https://claude.com/claude-code)
