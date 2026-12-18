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

Publication review passed for source files, screenshots, ignored build outputs, licensing, workflow permissions and package/catalog consistency. The release archive contains the plugin DLL, catalog artwork, MIT license and third-party notices. Debug records are omitted; the public DLL contains no personal build paths.

The anonymous public catalog was added to a clean Jellyfin 12.4 instance. Jellyfin downloaded and installed version 0.1.4.0 through its native repository API. After restart the plugin was Active and server health was Healthy. Its native installed-thumbnail endpoint matched the public catalog artwork byte-for-byte, and the installed card rendered that artwork correctly.

Published CI archive SHA-256: `24d1dddf1f853226136f7fabc438c66670772eb723e523632364b07f065a9cf6`. Its MD5 matched the published catalog (`83a64e6f8e8448d2f2e1cbb3f0c23e83`).

![Public catalog installation on an isolated Jellyfin server](assets/public-install.png)
