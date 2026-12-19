# Changelog

## 0.1.5.0 — 2026-12-19

- Optional default-on read-only reuse of a detected Jellyfin Enhanced DTDD cache with a saved opt-out.
- Exact movie/series TMDB matching, original timestamps, and no whole-series data for episodes.
- Administrator import-only action performs no external requests or library/user policy writes.
- Per-title source display and shared freshness: found 30 days, confirmed misses 14 days, transient failures 1 hour, catalogue 30 days.
- Preserve weekly scheduled checks, saved custom schedules, successful retained data, and explicit force refresh.

## 0.1.4.0 — 2026-12-18

First public release. Earlier entries record development milestones.

- Retain cached metadata indefinitely; age only determines refresh eligibility and never removes data.
- Skip ordinary title and catalogue refreshes until seven days after the last successful update, across scheduled runs, manual task runs, and added-item synchronization.
- Default metadata task to a native weekly Sunday 03:00 trigger; preserve existing saved Jellyfin schedules and allow editing through scheduled tasks.
- Ignore legacy 24-hour TTL configuration during migration; keep explicit targeted force refresh and clear actions available.
- Show next refresh eligibility alongside cached timestamps.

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
