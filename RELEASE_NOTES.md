# Trigger Guard 0.1.5.0

Reuse local DoesTheDogDie reports from Jellyfin Enhanced before making another API request.

- Default-on, read-only reuse of a detected supported Jellyfin Enhanced cache, with a saved opt-out in Settings.
- Exact movie/series matching by TMDB provider IDs, original cache timestamps, and no whole-series reports substituted for episodes.
- **Import local cache** imports eligible reports without external requests, applying rules, changing library tags, or writing user policies.
- Cache inspection shows each entry’s source, stored response, and next-refresh time.
- Refresh windows now match Enhanced: found titles **30 days**, confirmed misses **14 days**, transient failures **1 hour**, and the topic catalogue **30 days**.

This is a one-way file import. It does not install a reverse service, modify Jellyfin Enhanced, write its cache, or read its API key. Fresh local entries take priority; missing or invalid shared data leaves the normal DoesTheDogDie fallback available. Imported entries keep their true upstream age, and failed refreshes preserve previous successful reports.

## Install or update

Use Jellyfin’s plugin catalog with this repository URL, install or update **Trigger Guard**, and restart Jellyfin:

```text
https://github.com/forntoh/jellyfin-plugin-triggerguard/releases/latest/download/manifest.json
```

Requires Jellyfin 12.x and .NET 10. Normal DoesTheDogDie requests still require your own API key. The plugin defaults to 25 requests/minute; Free-tier users should set 10 or fewer. See the [API documentation](https://www.doesthedogdie.com/api/3.0) for current limits.

The weekly Sunday 03:00 task default, saved custom schedules, rules, targeting, exclusions, cache retention, and unrelated policies remain intact. Applying rules stays offline; a normal metadata synchronization may import shared data, fetch due reports, and then reconcile policies. The import-only button does not apply policies.

See the [README](https://github.com/forntoh/jellyfin-plugin-triggerguard#readme) and [verification record](https://github.com/forntoh/jellyfin-plugin-triggerguard/blob/main/VERIFICATION.md) for details. The release catalog is generated from the actual ZIP checksum and retains the previous public release.
