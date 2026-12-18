# Trigger Guard 0.1.4.0

The first public release of Trigger Guard brings rule-based content filtering to Jellyfin 12.x using DoesTheDogDie community reports.

- Build topic rules with AND/OR logic, minimum report counts, and yes-vote percentages.
- Apply rules to selected users, username patterns, all users, or new users by default.
- Filter movies, individual episodes, or series using Jellyfin’s native blocked-tag policies.
- Browse tagged items, ignore individual exceptions, and restore them to rule evaluation.
- Inspect retained reports and categorized topics offline. Ordinary metadata checks refresh data only after seven days; failures preserve the previous successful data.
- Use Jellyfin’s native scheduled-task editor to customize the default weekly Sunday 03:00 check.

## Install

Add this catalog URL in **Dashboard → Plugins → Repositories**, install **Trigger Guard**, and restart Jellyfin:

```text
https://github.com/forntoh/jellyfin-plugin-triggerguard/releases/latest/download/manifest.json
```

A DoesTheDogDie API key is required. Obtain it from your [DTDD profile](https://www.doesthedogdie.com/profile), then configure it in the plugin’s Settings. The plugin defaults to 25 requests/minute; Free-tier users should set 10 or fewer. See the [API documentation](https://www.doesthedogdie.com/api/3.0) for current limits.

Requires Jellyfin 12.x and .NET 10. The plugin hides whole items; it does not skip scenes or alter video. Community reports can be incomplete, so choose the unknown-data policy and confirm visibility with a targeted account.

## Existing installations

The plugin GUID, configuration filename, rule tags, task keys, and exclusions retain their identity. Cache data is retained indefinitely; the old TTL setting is ignored. Existing saved task schedules remain unchanged. New installations without a saved schedule use the weekly default.

See [README](https://github.com/forntoh/jellyfin-plugin-triggerguard#readme) for setup and [verification](https://github.com/forntoh/jellyfin-plugin-triggerguard/blob/main/VERIFICATION.md) for validation details. The ZIP’s MD5 is provided for Jellyfin catalog compatibility; the published catalog is generated from the actual ZIP.
