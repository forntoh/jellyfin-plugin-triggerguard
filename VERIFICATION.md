# Verification

Version 0.1.4.0 targets Jellyfin 12.x and .NET 10. Tests use an isolated Jellyfin 12.4 instance, generated media and synthetic users; screenshots contain no real library or account data.

## Automated checks

The Release suite passes 71 tests covering rule logic, user-policy reconciliation, cache inspection, permanent retention, refresh eligibility, configuration migration and weekly task defaults.

## Integration checks

- Desktop and mobile views: rule disclosures, editor, keyboard menus, ordering, user targeting, landscape item cards and offline cache inspection.
- Filtering: targeted users lose matching library/search results; removing rules or ignoring items restores visibility. Unrelated manual policies remain intact.
- Retention: recent and overdue persisted reports survive upgrades and restarts. Automatic refresh skips successful lookups younger than seven days; explicit force bypasses eligibility. Failed refreshes preserve reports and successful-fetch timestamps.
- Scheduling: the native default is Sunday at 03:00 in the server's local time zone. The Settings link opens Jellyfin's task editor, and an existing custom schedule survives upgrade and restart.
- Explicit single-title and all-report clears persist without deleting the independent topic catalogue.
- Legacy 24-hour configuration is ignored; the expiry input is removed.

## Release checks

Publication review covers candidate files, screenshots, ignored build outputs, licensing, workflow permissions and generated package/catalog consistency. Final artwork/package validation and installation through the public repository catalog are completed as part of the release process.
