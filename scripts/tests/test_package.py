import copy
import unittest
from scripts.package import GUID, release_notes, update_catalog_notes


class ReleaseNotesTests(unittest.TestCase):
    def test_exact_version_section_and_plain_text(self):
        changelog = """# Changelog
## 0.1.5.0 — 2026-12-19

- **Read-only** `cache` reuse; see [guide](https://example.com).

## 0.1.4.0 — 2026-12-18

First public release.
"""
        self.assertEqual(release_notes("0.1.5.0", changelog),
                         "- Read-only cache reuse; see guide (https://example.com).")
        self.assertEqual(release_notes("0.1.4.0", changelog), "First public release.")
        with self.assertRaises(ValueError):
            release_notes("0.1.5", changelog)

    def test_missing_empty_duplicate_and_placeholder_fail(self):
        for text in ("", "## 0.1.5.0\n", "## 0.1.5.0\nSee CHANGELOG.md and the release notes.",
                     "## 0.1.5.0\nTODO", "## 0.1.5.0\n**TODO**", "## 0.1.5.0\n``", "## 0.1.5.0\n- See the release notes.",
                     "## 0.1.5.0\nActual notes\n## 0.1.5.0\nDuplicate"):
            with self.subTest(text=text), self.assertRaises(ValueError):
                release_notes("0.1.5.0", text)

    def test_historical_metadata_and_other_plugins_preserved(self):
        original = [{"guid": GUID, "imageUrl": "image", "versions": [
            {"version": "0.1.5.0", "changelog": "placeholder", "checksum": "current", "timestamp": "now", "extra": 1},
            {"version": "0.1.4.0", "changelog": "placeholder", "checksum": "old", "sourceUrl": "old.zip"}]},
            {"guid": "other", "versions": [{"version": "1", "changelog": "Unrelated"}]}]
        updated = update_catalog_notes(copy.deepcopy(original), "## 0.1.5.0\nNew notes\n## 0.1.4.0\nOld notes")
        self.assertEqual([v["changelog"] for v in updated[0]["versions"]], ["New notes", "Old notes"])
        for before, after in zip(original[0]["versions"], updated[0]["versions"]):
            self.assertEqual({k: v for k, v in before.items() if k != "changelog"},
                             {k: v for k, v in after.items() if k != "changelog"})
        self.assertEqual(original[1], updated[1])
        self.assertEqual(original[0]["imageUrl"], updated[0]["imageUrl"])


if __name__ == "__main__":
    unittest.main()
