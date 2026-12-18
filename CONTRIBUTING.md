# Contributing

Open an issue for a substantial change before implementation. Keep changes focused and include steps to reproduce bugs. Never attach API keys, access tokens, or unsanitized user data.

Use the .NET 10 SDK and Jellyfin 12.x dependencies:

```sh
dotnet restore TriggerGuard.slnx
dotnet test TriggerGuard.slnx --configuration Release
python3 scripts/package.py --version 0.1.4.0
```

Exercise configuration and policy changes on a separate Jellyfin instance with test users. Check both episode and series scopes, unknown metadata behavior, and preservation of unrelated tags and blocked-tag preferences. Report checks actually performed in your pull request.

Release maintainers use a four-part version tag such as `v0.1.4.0`. Tagging runs tests, creates a ZIP, computes its MD5, and publishes the generated catalog as a release asset. Review those artifacts before sharing the catalog URL. `manifest.json` in the source tree intentionally has no versions until a real package exists; the packaging script adds the current version to `dist/manifest.json`. Retain previous real version entries in the source catalog when preparing later releases. No workflow pushes commits to the default branch.
