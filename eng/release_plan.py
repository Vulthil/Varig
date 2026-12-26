#!/usr/bin/env python3
"""Plans and checks a release of the Varig packages.

Every package under src/ shares one version (src/version.json) and is released together.

plan (before the build):
    Computes the public release version with nbgv and the notes of the unreleased commits with git-cliff. The
    release goes ahead when the version has no tag yet AND the notes list at least one commit; the notes skip
    release-automation commits (cliff.toml), so the commit that marks a release's public API as shipped does not
    cause another release on its own, and eng/keep_version.py keeps that commit from moving the version. Writes the
    full notes to --notes (the GitHub Release body) and a copy capped to nuget.org's release notes limit to
    src/RELEASE_NOTES.md, which src/Directory.Build.props packs as the packages' release notes. Writes the
    GITHUB_OUTPUT keys "version", "tag", "title", "prerelease" and "notes". Fails when there is nothing to release.

verify (after the pack):
    Checks that every package in --artifacts was packed at the planned version, so a release never publishes a
    package with a version that has no tag.
"""
import argparse
import glob
import json
import os
import re
import subprocess
import sys
import zipfile

# nuget.org rejects a package whose release notes are longer than 35,000 characters.
PACKAGE_NOTES_LIMIT = 30000
DEFAULT_REPOSITORY = "Vulthil/Varig"
SRC_ROOT = "src"
VERSION_FILE = os.path.join(SRC_ROOT, "version.json")
PACKAGE_NOTES_FILE = os.path.join(SRC_ROOT, "RELEASE_NOTES.md")
REPO_ROOT_PREFIX = ":/"
STABLE_TAG_PATTERN = r"^v[0-9]+\.[0-9]+\.[0-9]+$"


def run(args):
    return subprocess.run(args, check=True, capture_output=True, text=True).stdout.strip()


def public_version():
    return run(["dotnet", "nbgv", "get-version", "-p", SRC_ROOT, "-v", "NuGetPackageVersion", "--public-release=true"])


def tag_exists(tag):
    return subprocess.run(["git", "rev-parse", "-q", "--verify", f"refs/tags/{tag}"], capture_output=True).returncode == 0


def change_paths():
    """Returns the repository-relative globs whose changes belong to the packages: the pathFilters of src/version.json."""
    with open(VERSION_FILE, encoding="utf-8-sig") as handle:
        path_filters = json.load(handle)["pathFilters"]
    paths = []
    for path_filter in path_filters:
        if path_filter.startswith(REPO_ROOT_PREFIX):
            paths.append(path_filter[len(REPO_ROOT_PREFIX):])
        elif path_filter == ".":
            paths.append(f"{SRC_ROOT}/**")
        else:
            paths.append(f"{SRC_ROOT}/{path_filter}")
    return paths


def unreleased_notes(git_cliff):
    args = [git_cliff, "--config", "cliff.toml", "--unreleased", "--strip", "header", "--tag-pattern", STABLE_TAG_PATTERN]
    for path in change_paths():
        args += ["--include-path", path]
    return run(args)


def cap_notes(notes, release_url):
    if len(notes) <= PACKAGE_NOTES_LIMIT:
        return notes
    footer = f"\n\nThe full release notes are at {release_url}"
    cut = notes.rfind("\n", 0, PACKAGE_NOTES_LIMIT - len(footer))
    return notes[:cut].rstrip() + footer


def write_output(values):
    output = os.environ.get("GITHUB_OUTPUT")
    if not output:
        return
    with open(output, "a", encoding="utf-8") as handle:
        for key, value in values.items():
            handle.write(f"{key}={value}\n")


def plan(args):
    if os.path.exists(PACKAGE_NOTES_FILE):
        os.remove(PACKAGE_NOTES_FILE)

    version = public_version()
    tag = f"v{version}"
    if tag_exists(tag):
        print(f"::error::{tag} already exists, so there is nothing to release.")
        return 1

    notes = unreleased_notes(args.git_cliff)
    if not notes:
        print("::error::No unreleased changes since the last release, so there is nothing to release.")
        return 1

    os.makedirs(os.path.dirname(args.notes) or ".", exist_ok=True)
    with open(args.notes, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(notes + "\n")
    release_url = f"https://github.com/{args.repository}/releases/tag/{tag}"
    with open(PACKAGE_NOTES_FILE, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(cap_notes(notes, release_url) + "\n")

    write_output(
        {
            "version": version,
            "tag": tag,
            "title": f"Varig {version}",
            "prerelease": "true" if "-" in version else "false",
            "notes": args.notes.replace(os.sep, "/"),
        }
    )
    print(f"Releasing {version} as {tag}.")
    return 0


def package_identity(path):
    with zipfile.ZipFile(path) as package:
        nuspec = next(name for name in package.namelist() if name.endswith(".nuspec") and "/" not in name)
        content = package.read(nuspec).decode("utf-8-sig")
    package_id = re.search(r"<id>([^<]+)</id>", content).group(1)
    version = re.search(r"<version>([^<]+)</version>", content).group(1)
    return package_id, version


def verify(args):
    packages = sorted(glob.glob(os.path.join(args.artifacts, "*.nupkg")))
    if not packages:
        print(f"::error::No packages in {args.artifacts}.")
        return 1
    errors = 0
    for path in packages:
        package_id, version = package_identity(path)
        if version != args.version:
            print(f"::error::{package_id} packed as {version}, but the release is {args.version}.")
            errors += 1
    print(f"Checked {len(packages)} package(s) at {args.version}.")
    return 1 if errors else 0


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)

    plan_parser = commands.add_parser("plan", help="Decide the release version and write its notes")
    plan_parser.add_argument("--notes", default="artifacts/release-notes.md", help="Full notes file to write (default: artifacts/release-notes.md)")
    plan_parser.add_argument("--git-cliff", default="git-cliff", help="git-cliff executable (default: git-cliff)")
    plan_parser.add_argument(
        "--repository",
        default=os.environ.get("GITHUB_REPOSITORY", DEFAULT_REPOSITORY),
        help="owner/name of the GitHub repository, for links to the releases",
    )

    verify_parser = commands.add_parser("verify", help="Check that every packed package has the release version")
    verify_parser.add_argument("--version", required=True, help="The planned release version")
    verify_parser.add_argument("--artifacts", default="artifacts", help="Folder with the packed packages (default: artifacts)")

    args = parser.parse_args()
    return plan(args) if args.command == "plan" else verify(args)


if __name__ == "__main__":
    sys.exit(main())
