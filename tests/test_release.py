"""Fast release contract tests. No SDK or registry required."""
from pathlib import Path
import tempfile
import unittest
import xml.etree.ElementTree as ET

import release


class ReleaseTest(unittest.TestCase):
    def test_source_catalog_and_versions(self):
        projects = release.catalog()
        self.assertIn("DotBlaze", projects)
        self.assertIn(release.cli, projects)
        self.assertIn(release.templates.stem, projects)

    def test_versions_must_match_source(self):
        for suffix in ("", "-beta.1", "-ci.13.2", "-rc1"):
            version = release.prefix + suffix
            self.assertEqual(release.release_version(version), version)
        for suffix in ("-", "-beta..1", "-rc.01", "+local", "/extra", "\n", ".0"):
            with self.subTest(suffix=suffix), self.assertRaises(ValueError):
                release.release_version(release.prefix + suffix)
        with self.assertRaises(ValueError):
            release.release_version("0." + release.prefix)

    def test_staging_updates_app_package_and_tests(self):
        version = release.prefix + "-rc.1"
        with tempfile.TemporaryDirectory() as temp:
            root = release.stage_templates(Path(temp), version).parent
            refs = {p.name: release.references(ET.parse(p)) for p in release.template_projects(root)}
            self.assertEqual(refs["DotBlazeApp.csproj"], {"DotBlaze": version})
            self.assertEqual(refs["ExamplePackage.csproj"], {"DotBlaze": version})
            self.assertEqual(refs["ExamplePackage.Tests.csproj"], {"DotBlaze.Testing": version})
            self.assertFalse((root / "Directory.Build.targets").exists())

    def test_incomplete_or_mixed_feed_fails_before_restore(self):
        with tempfile.TemporaryDirectory() as temp:
            feed = Path(temp)
            (feed / "DotBlaze.old.nupkg").touch()
            with self.assertRaises(ValueError) as error:
                release.verify(feed, release.prefix, release.catalog())
            self.assertIn("DotBlaze.old.nupkg", str(error.exception))
            self.assertIn(f"DotBlaze.{release.prefix}.snupkg", str(error.exception))
            self.assertIn(f"DotBlaze.Templates.{release.prefix}.nupkg", str(error.exception))


if __name__ == "__main__":
    unittest.main()
