# Changelog

## 0.1.5.0 — 2026-12-19

Trigger Guard now reuses Jellyfin Enhanced’s local DTDD cache when detected. You can turn this off in Settings.

- Movies and series match by TMDB ID. Imported reports keep their original timestamps. Series reports are never used as episode reports.
- Use Import local cache to copy reports without contacting DTDD or applying rules. It does not change library tags or user policies. Trigger Guard only reads Enhanced’s cache and never changes Enhanced’s files or reads its API key.
- Cache details show where reports came from and when they can be refreshed.
- Found titles can refresh after 30 days. Confirmed misses can refresh after 14 days. Failed requests can retry after one hour. The topic catalogue can refresh after 30 days.
- Weekly checks and saved schedules stay in place. Failed refreshes keep earlier successful reports. Force refresh remains available.

## 0.1.4.0 — 2026-12-18

First public release. Build content rules from DoesTheDogDie votes and choose which Jellyfin users they protect.

- Keep cached reports until you choose to clear them. Older reports remain available when a refresh fails.
- Check titles and the topic catalogue for updates after seven days. Scheduled checks, manually started tasks and newly added media use the same seven-day limit.
- Check metadata weekly on Sunday at 03:00 in the server’s local time. Change the schedule in Jellyfin’s task editor. Existing saved schedules stay unchanged.
- Ignore the old 24-hour expiry setting. Force refresh and manual clear remain available.
- Show when each cached entry was saved and when it can next be refreshed.

## 0.1.3.0 — Previous source

- Administrator-only offline per-title cache inspector with search, pagination, freshness, timestamps, cached topic names, vote totals, and yes percentages.
- Cache listing includes untagged titles and cached IMDb IDs that are no longer in the library.
- Landscape title-card images prefer Jellyfin thumbs/backdrops or episode stills; item context omits release years.
- Compact rule editing, cloning, ordering, and condition field layout improvements.

## 0.1.2.0 — Previous source

- Persistent full DTDD topic catalogue with official category and supercategory names and response order.
- Local topic search, restart-safe stale reuse, catalogue status, and separate refresh/clear controls.
- Per-topic AND/OR connectors with AND-before-OR precedence and legacy group compatibility.
- Locally resolved topic names for existing rules and Jellyfin poster metadata for item thumbnails.

## 0.1.1.0 — Previous source

- Trigger Guard display branding while preserving the plugin identity, configuration file, task keys, and managed tags.
- Rules, Items, and Settings dashboard tabs with save-and-apply behavior.
- Searchable, paginated tagged and ignored items with rule names and episode context.
- Persistent per-item ignore/restore with immediate offline policy reconciliation.
- Server-owned exclusions survive stale dashboard configuration saves.
- Embedded official DoesTheDogDie logo and clearer API key guidance.

## 0.1.0.0 — Initial source

- DoesTheDogDie topic lookup with persistent caching and request throttling.
- AND/OR rule groups with report-count and yes-vote thresholds.
- Explicit users, username regex matching, all-user rules, and new-user defaults.
- Managed library tags and Jellyfin blocked-tag policies.
- Dashboard configuration, cache controls, and scheduled synchronization tasks.

Versions 0.1.0.0–0.1.3.0 were development milestones; public binary distribution begins with 0.1.4.0.
