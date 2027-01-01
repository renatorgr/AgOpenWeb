#!/usr/bin/env python3
# AgOpenWeb
# Copyright (C) 2024-2026 AgOpenWeb Contributors
# SPDX-License-Identifier: Apache-2.0
"""Everything of somebody else's that is in the app has its entry in THIRD-PARTY-NOTICES.txt.

The app goes out with the work of others in it, and their licences ask for their name and the
licence's text to go with it. None of it was there until January 2027. This check, run on every
pull request, fails when one of these has no entry:

  - a library: a PackageReference in a project that ships (Shared/, Platforms/), and, once the
    projects are built, every package that came in with one (obj/project.assets.json);
  - a file: everything in a vendor/ folder, and a compiled library, a minified script or a font
    anywhere else in what ships;
  - code: a source file with a link to another project on GitHub (or GitLab, Codeberg, ...), or
    that says it is "ported from", "adapted from" or "translated from" a project by its name.

An entry in THIRD-PARTY-NOTICES.txt is a name at the start of a line with its fields under it, two
spaces in: By, Link, Licence and What are needed; Packages (names, * for the rest of one), Files,
Code (paths) and Also (other names the source uses) say what it covers. A path that is not there
any more, or a file of Licences/ the notices do not name, fails too.

Usage:
  Tools/third-party-notices.py --check [--root DIR]    exit 1 when something has no entry (CI)
  Tools/third-party-notices.py --list  [--root DIR]    the entries, and the packages of each
"""
import argparse
import fnmatch
import json
import os
import re
import subprocess
import sys
from pathlib import Path
from xml.parsers import expat

NOTICES = "THIRD-PARTY-NOTICES.txt"
TEXTS = "Licences/"
# What goes into a download. Tests, tools, the simulator and the AgOpenGPS copy kept for reference do not.
SHIPS = ("Shared/", "Platforms/")
PROJECTS = (".csproj", ".props", ".targets")
SOURCE = (".cs", ".js", ".css", ".html", ".swift", ".java", ".kt", ".sksl")
BINARY = (".dll", ".so", ".dylib", ".a", ".aar", ".jar", ".wasm", ".min.js", ".ttf", ".otf", ".woff", ".woff2")
# The project's own repositories: a link to one is no credit owed.
OWN = ("renatorgr", "agopengps-official/agopenweb")

LINK = re.compile(r"https?://(?:www\.)?((?:github|gitlab|codeberg|bitbucket)\.(?:com|org)|sourceforge\.net/projects)/([\w.-]+)(?:/([\w.-]+))?", re.I)
PORTED = re.compile(r"\b(?:ported|adapted|translated) from (?:the )?([A-Z][\w.+-]*\w)", re.I)
# What may follow "ported from" and names no project: "upstream" is AgOpenGPS in this source.
NO_NAME = ("a", "an", "its", "our", "this", "that", "another", "upstream")
FIELD = re.compile(r"^  ([A-Z]\w+):\s+(.*\S)\s*$")
NEEDED = ("By", "Link", "Licence", "What")


def entries(text):
    """The entries before the licence texts: name -> {field: [values]}."""
    found, name, field = {}, None, None
    for line in text.split("\n"):
        if line.startswith("====") and found:
            break
        m = FIELD.match(line)
        if m and name:
            field = m.group(1)
            found.setdefault(name, {}).setdefault(field, []).append(m.group(2))
        elif line.startswith("    ") and name and field:
            found[name][field][-1] += " " + line.strip()
        elif line and not line.startswith((" ", "-")):
            name, field = line.strip(), None
    return found


def packages(entry):
    return [p.strip() for v in entry.get("Packages", []) for p in v.split(",") if p.strip()]


def tracked(root):
    """The files of the repository (git), or of a folder that is none (the tests' made-up ones)."""
    try:
        out = subprocess.run(["git", "ls-files", "-z"], cwd=root, capture_output=True, check=True).stdout.decode()
        names = [n for n in out.split("\0") if n]
        if names:
            return names
    except (subprocess.CalledProcessError, FileNotFoundError):
        pass
    return [p.relative_to(root).as_posix() for p in Path(root).rglob("*") if p.is_file() and "/obj/" not in p.as_posix()]


def read(path):
    try:
        return path.read_text(encoding="utf-8-sig")
    except (UnicodeDecodeError, FileNotFoundError):
        return ""


def references(text):
    """The PackageReferences of a project file: (package, line). Read as XML, so the quotes, the spaces and the lines of
    one make no difference, and one in a comment is none."""
    found = []
    parser = expat.ParserCreate()

    def start(name, attributes):
        if name == "PackageReference":
            packs = attributes.get("Include") or attributes.get("Update") or ""
            found.extend((p.strip(), parser.CurrentLineNumber) for p in packs.split(";") if p.strip())

    parser.StartElementHandler = start
    parser.Parse(text, True)
    return found


def restored(root):
    """Every package with a file that ships, from the projects that have been restored: (package, project)."""
    for top in SHIPS:
        for path in sorted((root / top).glob("*/obj/project.assets.json")):
            project = path.parent.parent.relative_to(root).as_posix()
            for target in json.loads(read(path) or "{}").get("targets", {}).values():
                for key, lib in target.items():
                    files = [f for kind in ("runtime", "native", "resource", "runtimeTargets") for f in lib.get(kind, {})]
                    if lib.get("type") == "package" and any(not f.endswith("_._") for f in files):
                        yield key.split("/")[0], project


def problems(root):
    """(file, line, what is wrong), for everything of others that ships without an entry."""
    text = read(root / NOTICES)
    if not text:
        yield NOTICES, 1, "not there"
        return
    found = entries(text)
    names = tracked(root)
    have = set(names)
    patterns = [p.lower() for e in found.values() for p in packages(e)]
    files = {f for e in found.values() for f in e.get("Files", []) + e.get("Code", [])}
    links = {m.group(0).lower().rstrip("/.").removesuffix(".git") for e in found.values() for v in e.values()
             for s in v for m in LINK.finditer(s)}
    called = {w.lower() for n, e in found.items() for w in [n] + [a.strip() for v in e.get("Also", []) for a in v.split(",")]}

    def line_of(needle):
        return next((i for i, l in enumerate(text.split("\n"), 1) if needle in l), 1)

    def covered(package):
        return any(fnmatch.fnmatchcase(package.lower(), p) for p in patterns)

    for name, entry in found.items():
        missing = [f for f in NEEDED if f not in entry]
        if missing:
            yield NOTICES, line_of(name), f"{name}: no {', '.join(missing)}"
    for path in sorted(files - have):
        yield NOTICES, line_of(path), f"{path} is not in the repository"
    for path in sorted(have):
        if path.startswith(TEXTS) and path not in text:
            yield path, 1, f"not named in {NOTICES}"
    for path in sorted(set(re.findall(re.escape(TEXTS) + r"[\w.-]+\.txt", text)) - have):
        yield NOTICES, line_of(path), f"{path} is not in the repository"

    for name in sorted(names):
        ships = name.startswith(SHIPS) or "/" not in name
        if not ships:
            continue
        low = name.lower()
        if name.endswith(PROJECTS):
            try:
                for package, line in references(read(root / name)):
                    if not covered(package):
                        yield name, line, f"the library {package} has no entry"
            except expat.ExpatError as e:
                yield name, e.lineno, f"can't be read as XML, so its libraries are not known ({e})"
        if ("/vendor/" in name or low.endswith(BINARY)) and name not in files:
            yield name, 1, "the file has no entry"
        elif low.endswith(SOURCE):
            for n, line in enumerate(read(root / name).split("\n"), 1):
                for m in LINK.finditer(line):
                    repo = f"{m.group(2)}/{m.group(3) or ''}".lower().rstrip("/.").removesuffix(".git")
                    if not m.group(3) or repo.split("/")[0] in OWN or repo in OWN:
                        continue
                    if m.group(0).lower().rstrip("/.").removesuffix(".git") not in links:
                        yield name, n, f"{m.group(0)} has no entry"
                for m in PORTED.finditer(line):
                    if m.group(1).lower() not in called and m.group(1).lower() not in NO_NAME:
                        yield name, n, f"\"{m.group(0)}\": {m.group(1)} has no entry"

    told = set()
    for package, project in restored(root):
        if not covered(package) and package not in told:
            told.add(package)
            yield project, 1, f"the library {package}, which comes in with another, has no entry"


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--list", action="store_true")
    ap.add_argument("--root", default=Path(__file__).resolve().parent.parent, type=Path)
    a = ap.parse_args()
    if a.list:
        for name, entry in entries(read(a.root / NOTICES)).items():
            print(f"{name}: {entry.get('Licence', ['?'])[0]}; {', '.join(packages(entry) or entry.get('Files', []) or entry.get('Code', [])) or '-'}")
    bad = 0
    for name, line, what in problems(a.root):
        bad += 1
        if os.environ.get("GITHUB_ACTIONS") == "true":
            print(f"::error file={name},line={line}::{what}")
        print(f"{name}:{line}: {what}")
    if bad:
        print(f"\n{bad} thing(s) of others without their credit. Add who made it, its link and its licence to {NOTICES} "
              "(Tools/third-party-notices.py says how), and check that the licence lets Apache 2.0 software use it. "
              "See CONTRIBUTING.md, \"The work of others\".")
        return 1
    built = {p for _, p in restored(a.root)}
    print(f"{NOTICES}: every library, file and project linked in what ships has its entry"
          + (f" (the packages of {len(built)} built projects too)." if built else "."))
    return 0


if __name__ == "__main__":
    sys.exit(main())
