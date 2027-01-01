# AgOpenWeb
# Copyright (C) 2024-2026 AgOpenWeb Contributors
# SPDX-License-Identifier: Apache-2.0
"""Tools/third-party-notices.py on made-up projects: what has no credit must be refused.

    python3 -m unittest discover -s Tools/tests
"""
import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

TOOL = Path(__file__).resolve().parents[1] / "third-party-notices.py"
spec = importlib.util.spec_from_file_location("third_party_notices", TOOL)
notices = importlib.util.module_from_spec(spec)
spec.loader.exec_module(notices)

GOOD = """Whose work it is
================

1. Libraries
------------

Good Library
  By:        Somebody and a name so long that it
             goes on here
  Link:      https://github.com/somebody/good
  Licence:   MIT (text A)
  Copyright: Copyright (c) 2020 Somebody
  What:      Counts cows. Its own notices: Licences/good.txt
  Packages:  Good.Library, Good.Native.*
  Files:     Shared/Web/vendor/good.js
  Also:      GoodLib

================================================================================
Text A. MIT
================================================================================

Not An Entry
  By:        nobody
"""


class Made(unittest.TestCase):
    """A made-up repository with one library, one vendored file and their entry."""

    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.write("THIRD-PARTY-NOTICES.txt", GOOD)
        self.write("Licences/good.txt", "the good library's own notices")
        self.write("Shared/Web/vendor/good.js", "//")
        self.project('<PackageReference Include="Good.Library" Version="1.0" />')

    def write(self, name, text):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8")

    def project(self, *references, name="Shared/App/App.csproj"):
        self.write(name, "<Project>\n" + "\n".join(references) + "\n</Project>")

    def found(self):
        return [f"{name}:{line}: {what}" for name, line, what in notices.problems(self.root)]

    def test_what_has_its_entry_passes(self):
        self.assertEqual(self.found(), [])

    def test_the_entries_stop_at_the_licence_texts(self):
        found = notices.entries(GOOD)
        self.assertEqual(list(found), ["Good Library"])
        self.assertEqual(found["Good Library"]["By"], ["Somebody and a name so long that it goes on here"])
        self.assertEqual(notices.packages(found["Good Library"]), ["Good.Library", "Good.Native.*"])

    def test_a_made_up_library_with_no_entry_is_refused(self):
        self.project('<PackageReference Include="Good.Library" Version="1.0" />',
                     '<PackageReference Include="Made.Up.Library" Version="9.9" />',
                     '<PackageReference', '  Include="Made.Up.Too" Version="9.9" />')
        self.assertEqual(self.found(), ["Shared/App/App.csproj:3: the library Made.Up.Library has no entry",
                                        "Shared/App/App.csproj:4: the library Made.Up.Too has no entry"])

    def test_a_library_is_found_however_its_line_is_written(self):
        self.project("<PackageReference Include='Made.Up.Single' Version='1' />",
                     '<PackageReference Include = "Made.Up.Spaced" Version = "1" />',
                     '<PackageReference Version="1" Update="Made.Up.Updated" />',
                     '<PackageReference Include="Good.Library; Made.Up.Listed"><Version>1</Version></PackageReference>',
                     '<!-- <PackageReference Include="Made.Up.Commented.Out" Version="1" /> -->')
        self.assertEqual(self.found(), ["Shared/App/App.csproj:2: the library Made.Up.Single has no entry",
                                        "Shared/App/App.csproj:3: the library Made.Up.Spaced has no entry",
                                        "Shared/App/App.csproj:4: the library Made.Up.Updated has no entry",
                                        "Shared/App/App.csproj:5: the library Made.Up.Listed has no entry"])

    def test_a_project_file_that_does_not_read_is_refused(self):
        self.write("Shared/App/App.csproj", '<Project>\n<PackageReference Include="Made.Up.Library">\n</Project>')
        self.assertEqual([f.split(",")[0] for f in self.found()], ["Shared/App/App.csproj:3: can't be read as XML"])

    def test_a_library_only_the_tests_use_needs_none(self):
        self.project('<PackageReference Include="Made.Up.Library" Version="9.9" />', name="Tests/App.Tests/App.Tests.csproj")
        self.assertEqual(self.found(), [])

    def test_a_star_covers_the_rest_of_a_name_and_no_other(self):
        self.project('<PackageReference Include="Good.Native.Linux" Version="1.0" />',
                     '<PackageReference Include="Good.Nativeness" Version="1.0" />')
        self.assertEqual(self.found(), ["Shared/App/App.csproj:3: the library Good.Nativeness has no entry"])

    def test_a_library_that_comes_in_with_another_is_refused(self):
        self.write("Shared/App/obj/project.assets.json", json.dumps({"targets": {"net10.0": {
            "Good.Library/1.0": {"type": "package", "runtime": {"lib/net10.0/Good.dll": {}}},
            "Comes.With.It/2.0": {"type": "package", "runtime": {"lib/net10.0/Comes.dll": {}}},
            "Only.A.Name/2.0": {"type": "package", "runtime": {"lib/net10.0/_._": {}}},
            "Our.Other.Project/1.0": {"type": "project", "runtime": {"bin/Other.dll": {}}},
        }}}))
        self.assertEqual(self.found(), ["Shared/App:1: the library Comes.With.It, which comes in with another, has no entry"])

    def test_a_vendored_file_with_no_entry_is_refused(self):
        self.write("Shared/Web/vendor/made-up.js", "//")
        self.write("Shared/Web/fonts/made-up.woff2", "")
        self.assertEqual(self.found(), ["Shared/Web/fonts/made-up.woff2:1: the file has no entry",
                                        "Shared/Web/vendor/made-up.js:1: the file has no entry"])

    def test_code_that_names_another_project_with_no_entry_is_refused(self):
        self.write("Shared/App/Cows.cs", "// Ported from GoodLib's counter (https://github.com/somebody/good).\n"
                                         "// Ported from Made-Up (https://github.com/madeup/cows).\n"
                                         "// Our own: https://github.com/renatorgr/Boards, https://github.com/AgOpenGPS-Official/AgOpenWeb/issues/1\n")
        self.assertEqual(self.found(), ["Shared/App/Cows.cs:2: https://github.com/madeup/cows has no entry",
                                        'Shared/App/Cows.cs:2: "Ported from Made-Up": Made-Up has no entry'])

    def test_a_project_named_in_small_letters_needs_its_entry_too(self):
        self.write("Shared/App/Cows.cs", "// Ported from uncredited-lib\n"
                                         "// Adapted from goodlib, ported from upstream CCow.cs, translated from an older file of ours.\n")
        self.assertEqual(self.found(), ['Shared/App/Cows.cs:1: "Ported from uncredited-lib": uncredited-lib has no entry'])

    def test_an_entry_that_says_too_little_or_names_a_file_gone_is_refused(self):
        self.write("THIRD-PARTY-NOTICES.txt", GOOD.replace("  Licence:   MIT (text A)\n", "").replace("vendor/good.js", "vendor/gone.js"))
        self.assertEqual(self.found(), ["THIRD-PARTY-NOTICES.txt:7: Good Library: no Licence",
                                        "THIRD-PARTY-NOTICES.txt:14: Shared/Web/vendor/gone.js is not in the repository",
                                        "Shared/Web/vendor/good.js:1: the file has no entry"])

    def test_the_texts_and_the_notices_name_each_other(self):
        self.write("Licences/made-up.txt", "")
        (self.root / "Licences/good.txt").unlink()
        self.assertEqual(self.found(), ["Licences/made-up.txt:1: not named in THIRD-PARTY-NOTICES.txt",
                                        "THIRD-PARTY-NOTICES.txt:13: Licences/good.txt is not in the repository"])

    def test_no_notices_at_all_is_refused(self):
        (self.root / "THIRD-PARTY-NOTICES.txt").unlink()
        self.assertEqual(self.found(), ["THIRD-PARTY-NOTICES.txt:1: not there"])


if __name__ == "__main__":
    unittest.main()
