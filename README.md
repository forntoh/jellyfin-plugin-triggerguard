# Trigger Guard

<p align="center"><img src="assets/trigger-guard-logo.png" alt="Trigger Guard logo" width="180"></p>

**Hide the surprise nudity in PG-13 movies.** Rule-based Jellyfin content filtering powered by DoesTheDogDie triggers, custom vote thresholds, and regex user targeting.

![Trigger Guard — Your library. Your boundaries.](assets/trigger-guard-plugin.png)

Trigger Guard turns community content reports into Jellyfin visibility rules for selected users, including the Jellyfin accounts behind Bonfire profiles. Choose topics, require enough reports to trust a result, and decide what percentage of “yes” votes should hide an item.

**Jellyfin 12.x · .NET 10 · Version 0.1.5.0**

[Download the latest release](https://github.com/forntoh/jellyfin-plugin-triggerguard/releases/latest) or add the catalog below to install and receive updates through Jellyfin.

## How it works

- Choose AND or OR for each added topic. AND binds before OR: `A OR B AND C` means `A OR (B AND C)`. Existing group and root operators remain supported; a condition without its own connector uses its group operator. Each condition has a minimum report count and minimum yes-vote percentage.
- Target explicit users, all users, or usernames matching a regular expression. Preview regex matches before saving; new-user defaults retain newly created user IDs.
- Apply rules to movies and either individual TV episodes or their parent series when an episode matches.
- Reconcile `triggerguard:rule:<rule-id>` library tags and matching Jellyfin blocked-tag preferences, preserving unrelated tags and preferences.
- Cache DoesTheDogDie item responses and the complete categorized topic catalogue persistently; search topics locally, throttle remote requests, and refresh metadata through a scheduled task.

Filtering hides whole library items using Jellyfin's access policies. It does not skip scenes, mute audio, or edit video. Community reports can be incomplete or incorrect; choose the unknown-data policy for each rule. A decisive known result takes precedence over unknown conditions; an unresolved result uses the rule's fail-open/fail-closed setting. Missing topics, unavailable metadata, and zero votes are unknown. A nonzero report count below the configured minimum is a known false result. Empty groups do not match.

## Install

Add this repository URL under **Dashboard → Plugins → Repositories**:

```text
https://github.com/forntoh/jellyfin-plugin-triggerguard/releases/latest/download/manifest.json
```

Install **Trigger Guard** from the catalog and restart Jellyfin. Alternatively build locally, extract the package into its own directory under Jellyfin's plugins directory, and restart the server.

## Configure

1. Open **Trigger Guard** in the dashboard. Its sidebar entry appears under **Plugins** in Jellyfin 12.4; placement can vary by web client.
2. In **Settings**, enter your DoesTheDogDie API key. Sign in to your [DTDD profile](https://www.doesthedogdie.com/profile) to obtain the key; see the [official API authentication instructions](https://www.doesthedogdie.com/api/3.0). Set the request rate to match your account tier.
3. In **Settings**, refresh the topic catalogue once after configuring your API key. In **Rules**, add a named rule, browse or search the locally cached topics, choose AND/OR as you add topics, and set report-count and yes-percentage thresholds. For example, require at least 10 total reports and at least 70% yes votes for a nudity topic. Choose grouping, TV scope, unknown-data behavior, and user targeting within the rule.
4. Use **Save and apply** to save changes and reconcile policies from cached metadata. Run **Sync DoesTheDogDie Metadata** under scheduled tasks to fetch metadata for your library; items need IMDb provider IDs for matching.
5. In **Items**, review items already tagged by applied rules and your ignored items. Landscape artwork uses Jellyfin thumbs, backdrops, or episode stills where available. Use **Ignore** to exclude that item from filtering or **Restore** to return it to rule evaluation. Ignored episodes also stop contributing to a series match; ignoring a series exempts its parent entry only. Confirm visibility while signed in as a targeted test user.
6. In **Cache**, inspect every stored IMDb entry, including titles with no applied rule tags or no current library match. Search by title, episode context, or IMDb ID and filter recently refreshed/refresh-due entries. Open an entry to see its stored timestamp, topic names from the local catalogue, yes/no totals, and yes percentage. Zero total reports have no percentage. These views read local data only and never fetch metadata or expose API credentials; use the existing refresh controls when you want new data.

For Bonfire, target the backing Jellyfin users; Trigger Guard does not maintain a separate Bonfire user directory.

The plugin defaults to **25 requests/minute**. Set this to **10 or fewer** for the DTDD v3 Free tier, whose current allowance is **10/minute and 1,000/month**; the plugin’s per-minute throttle does not enforce the monthly quota. See the [official DTDD API documentation](https://www.doesthedogdie.com/api/3.0).

Your API key is sent to DTDD in the `X-API-KEY` header and stored in Jellyfin’s plugin configuration XML without application-level encryption. Protect the server configuration directory and its backups.

The complete topic catalogue is stored locally with DTDD’s categories. Browsing and searching it, inspecting cached reports, and applying rules do not make DTDD requests. A failed or cancelled catalogue update preserves the last complete snapshot. Clearing title reports preserves the separate topic catalogue.

Cached reports and topics are retained indefinitely. Freshness follows Jellyfin Enhanced: found titles 30 days, confirmed misses 14 days, transient failures 1 hour, and the catalogue 30 days. Ordinary scheduled runs, manually started tasks, and newly added media reuse entries within those windows. Failures never erase previously successful data. Imported entries keep their original upstream timestamp. Explicit targeted force refresh bypasses age checks; manual clear is separate. Applying policies remains offline.

**Reuse Jellyfin Enhanced’s local DTDD cache when detected** is enabled by default; disable the saved setting to opt out. The integration reads schema-version-checked snapshots from `<Jellyfin plugins directory>/configurations/Jellyfin.Plugin.JellyfinEnhanced/ddd-cache.json` and never modifies that file or reads Enhanced’s API key. This is a one-way file import: it installs no reverse service and requires no changes to Jellyfin Enhanced. Movies match only `movie-<TMDB ID>` and series only `tv-<TMDB ID>`, using library provider IDs and retaining IMDb identity in Trigger Guard. Whole-series data is never substituted for episode statistics. Fresh local entries are checked first; shared data is read once per batch. Missing, unsupported, or invalid shared data leaves the normal DTDD fallback available. A stale shared result retains its true age.

Use **Import local cache** in Settings for a safe integration check: it imports eligible shared snapshots without external requests, applying rules, changing library tags, or writing user policies. Inspect **Cache** afterward for **Source**, stored response, and next-refresh fields. Import respects the saved opt-out. Normal synchronization imports shared data before considering a remote lookup and then reconciles policies.

**Sync DoesTheDogDie Metadata** defaults to **weekly, Sunday at 03:00 in the server’s local time**. Use Jellyfin’s scheduled-task editor to customize it. Running the task more often does not bypass freshness windows. Existing saved schedules survive upgrades; the legacy TTL setting is ignored. Rules, user targeting, item exclusions, and unrelated tags remain intact.

![Trigger Guard settings on an isolated Jellyfin test server](assets/settings.png)

![Expanded rule summary](assets/rules.png)

![Applied items with sample poster](assets/items.png)

![Offline cache inspector](assets/cache.png)

![Rule editor](assets/editor.png)

See [VERIFICATION.md](VERIFICATION.md) for release verification details.

## Build and package

Install the .NET 10 SDK and Python 3, then run:

```sh
dotnet test TriggerGuard.slnx --configuration Release
python3 scripts/package.py --version 0.1.5.0
```

The script publishes the plugin, creates `dist/triggerguard_0.1.5.0.zip`, computes its `.md5` sidecar, and writes a Jellyfin catalog to `dist/manifest.json` using that exact ZIP's checksum. The ZIP includes the plugin, its thumbnail, and license notices. Jellyfin assemblies remain supplied by the server. Release CI uses the same script. MD5 is provided for Jellyfin catalog compatibility.

## Removing rules or uninstalling

Disable or delete unwanted rules, save, then run **Apply TriggerGuard Rules & Policies** before uninstalling. This reconciles managed tags and blocked-tag preferences; simply removing the plugin does not remove previously written policies.

## Contribute

See [CONTRIBUTING.md](CONTRIBUTING.md), [CHANGELOG.md](CHANGELOG.md), and the [MIT license](LICENSE). File bugs with server/plugin versions, reproduction steps, and sanitized logs.
