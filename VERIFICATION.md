# Verification

Version 0.1.5.0 targets Jellyfin 12.x and .NET 10. Tests use an isolated Jellyfin 12.4 instance, generated media and synthetic users; screenshots contain no real library or account data.

## Automated checks

The Release suite passes 86 tests covering rule logic, user-policy reconciliation, cache inspection, permanent retention, refresh eligibility, configuration migration, weekly task defaults and read-only Enhanced cache reuse.

## Integration checks

- Desktop and mobile views: rule disclosures, editor, keyboard menus, ordering, user targeting, landscape item cards and offline cache inspection.
- Filtering: targeted users lose matching library/search results; removing rules or ignoring items restores visibility. Unrelated manual policies remain intact.
- Retention: recent and overdue persisted reports survive upgrades and restarts. Automatic refresh skips successful title reports and catalogues younger than 30 days, confirmed misses younger than 14 days, and failed requests within one hour; explicit force bypasses eligibility. Failed refreshes preserve reports and successful-fetch timestamps.
- Scheduling: the native default is Sunday at 03:00 in the server's local time zone. The Settings link opens Jellyfin's task editor, and an existing custom schedule survives upgrade and restart.
- Explicit single-title and all-report clears persist without deleting the independent topic catalogue.
- Legacy 24-hour configuration is ignored; the expiry input is removed.
- Enhanced reuse: old XML defaults to enabled; opt-out blocks further imports. Actual PascalCase schema-1 fixtures import exact movie/TV provider matches without outgoing requests or changes to Enhanced files, user policies or item tags. Original timestamps and source attribution survive restart.
- Cache list, details and catalogue show the data source; forced refresh failures preserve previous data and source.
- Additional read-only integration verification matched imported original timestamps, outcome flags and vote counts against an Enhanced schema-1 snapshot. The byte-for-byte source-file preservation assertion is covered by the isolated fixture tests.

## Release checks

Publication review passed for source files, screenshots, ignored build outputs, licensing, workflow permissions and package/catalog consistency. The release archive contains the plugin DLL, catalog artwork, MIT license and third-party notices. Debug records are omitted; the public DLL contains no personal build paths.

### Historical 0.1.4.0 public installation

The anonymous public catalog was added to a clean Jellyfin 12.4 instance. Jellyfin downloaded and installed version 0.1.4.0 through its native repository API. After restart the plugin was Active and server health was Healthy. Its native installed-thumbnail endpoint matched the public catalog artwork byte-for-byte, and the installed card rendered that artwork correctly.

Published CI archive SHA-256: `24d1dddf1f853226136f7fabc438c66670772eb723e523632364b07f065a9cf6`. Its MD5 matched the published catalog (`83a64e6f8e8448d2f2e1cbb3f0c23e83`).

![Historical 0.1.4.0 catalog installation on an isolated Jellyfin server](assets/public-install.png)

### 0.1.5.0 public installation and upgrade

The Release suite passes 86 tests. Isolated Enhanced cache import/browser checks and source/artwork/license/checksum/privacy package review passed. The anonymous latest catalog preserves both 0.1.4.0 and 0.1.5.0.

A clean Jellyfin 12.4 instance installed 0.1.5.0 through the public native repository API, restarted Active/Healthy, and served the native thumbnail byte-for-byte identical to the published artwork. The installed card rendered correctly; Enhanced reuse was enabled by default with an absent local Enhanced cache handled safely.

A separate clean instance installed the public 0.1.4.0 package. Jellyfin's native updater then downloaded 0.1.5.0 from the public catalog. After restart, 0.1.5.0 was Active/Healthy, the old XML remained byte-for-byte identical, a synthetic existing setting and custom Tuesday 04:00 trigger were retained, and Enhanced reuse defaulted on without a configuration rewrite.

Published CI ZIP SHA-256: `29c9845136416df7af8332f45e149bde3fd168d72767e56ab624027a9cbf3470`. MD5 matched the published catalog: `0a3e6ad0bffb5bd18676730be9e053cf`.

![Public 0.1.5.0 catalog installation on an isolated server](assets/public-install-015.png)
