# Contributing

Open an issue for a substantial change before implementation. Keep changes focused and include steps to reproduce bugs. Never attach API keys, access tokens, or unsanitized user data.

Use the .NET 10 SDK and Jellyfin 12.x dependencies:

```sh
python3 -m unittest discover -s scripts/tests -v
dotnet restore TriggerGuard.slnx
dotnet test TriggerGuard.slnx --configuration Release
python3 scripts/package.py --version 0.1.5.0
```

Exercise configuration and policy changes on a separate Jellyfin instance with test users. Check both episode and series scopes, unknown metadata behavior, and preservation of unrelated tags and blocked-tag preferences. Report checks actually performed in your pull request.

Release maintainers use a four-part version tag such as `v0.1.5.0`. Tagging runs tests, creates a ZIP, computes its MD5, and publishes the generated catalog as a release asset. Review those artifacts before sharing the catalog URL. `manifest.json` in the source tree retains only previously published versions with their authentic checksums. The packaging script adds the version being built to `dist/manifest.json`, leaving the source catalog unchanged. Preserve earlier published entries when preparing later releases; never invent or commit checksums for an unpublished package. No workflow pushes commits to the default branch.

Jellyfin displays each catalog version’s `changelog` directly. Add a `## <four-part-version>` section to `CHANGELOG.md` with the actual changes before packaging. The generator extracts that section as readable plain text and fails before building if it is missing, duplicated, empty, or a placeholder. It also refreshes notes for retained historical versions without changing their package URLs, checksums, timestamps, ABI, ordering, or other metadata. CI runs the extraction and preservation tests.
