# Brand assets

Project display name: **Trigger Guard**. Internal assembly names, routes, GUIDs, and package filenames retain `TriggerGuard` / `triggerguard` for compatibility.

`doesthedogdie.svg` is the official DoesTheDogDie vector icon, sourced from [safari-pinned-tab.svg](https://www.doesthedogdie.com/safari-pinned-tab.svg), linked by the [official homepage](https://www.doesthedogdie.com/). The embedded copy removes the external SVG DTD and adds a white background rectangle with 24 SVG units of padding for contrast in light and dark themes. The original black artwork paths and transform are preserved. It identifies the data provider; it is third-party branding and is not covered by this repository’s MIT license. The dashboard should embed the local asset rather than depend on a remote image request.

Project artwork is described in [ARTWORK.md](ARTWORK.md):

- `trigger-guard-logo.png`: transparent project logo.
- `trigger-guard-logo.svg`: companion vector mark for scalable reuse.
- `trigger-guard-plugin.png`: catalog thumbnail and release banner.

The catalog’s `imageUrl` points to the versioned release PNG. Jellyfin’s plugin manager downloads this image and records the installed plugin thumbnail through its native manifest mechanism. The same PNG is included in the ZIP and supplied separately as a release asset. Manual DLL-only installations may need a catalog refresh to acquire the native thumbnail.

Screenshots use a test server with API keys and user details removed.

Repository description:

> Hide the surprise nudity in PG-13 movies. Rule-based Jellyfin content filtering powered by DoesTheDogDie triggers, custom vote thresholds, and regex user targeting.
