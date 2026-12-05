#!/usr/bin/env python3
"""Bumps the Major.Minor version in src/version.json without committing.

Usage: bump_version.py <bump type>

The version is written as Major.Minor, so nbgv computes the patch from the git height: the number of commits since
the version changed that touch the pathFilters. The bump also sets versionHeightOffset to -1 for the new version
(versionHeightOffsetAppliesTo), so the commit that changes the version builds as Major.Minor.0. Every other nbgv
setting is kept as it is. For the calling workflow, the GITHUB_OUTPUT key "summary" holds what was bumped
(e.g. "version to 1.1") and "slug" a branch-name-safe form of it.

Bump types:
    major   1.1 -> 2.0
    minor   1.1 -> 1.2
    stable  1.0.0-preview.{height} -> 1.0   (closes a preview line; refused on a stable version)

Every bump type drops a prerelease tag, so a preview line is closed with "stable" or moved on with major or minor.
"""
import json
import os
import sys

VERSION_FILE = os.path.join("src", "version.json")
VALID_BUMPS = ("major", "minor", "stable")


def next_version(raw, bump_type):
    """Returns the bumped version, or None for a stable bump of a version that is already stable."""
    core, _, prerelease = raw.partition("-")
    parts = core.split(".")
    major = int(parts[0]) if len(parts) > 0 and parts[0] else 0
    minor = int(parts[1]) if len(parts) > 1 and parts[1] else 0

    if bump_type == "major":
        return f"{major + 1}.0"
    if bump_type == "minor":
        return f"{major}.{minor + 1}"
    if not prerelease:
        return None
    return f"{major}.{minor}"


def bumped_options(options, new_version):
    result = {}
    for key, value in options.items():
        if key in ("versionHeightOffset", "versionHeightOffsetAppliesTo"):
            continue
        result[key] = value
        if key == "version":
            result["version"] = new_version
            result["versionHeightOffset"] = -1
            result["versionHeightOffsetAppliesTo"] = new_version
    return result


def main():
    if len(sys.argv) != 2:
        sys.exit("Usage: bump_version.py <major|minor|stable>")
    bump_type = sys.argv[1]
    if bump_type not in VALID_BUMPS:
        sys.exit(f"Unknown bump type '{bump_type}'; expected one of {', '.join(VALID_BUMPS)}.")

    with open(VERSION_FILE, encoding="utf-8-sig") as handle:
        options = json.load(handle)

    raw = str(options["version"])
    new_version = next_version(raw, bump_type)
    if new_version is None:
        sys.exit(f"Version {raw} is already stable; use major or minor.")

    with open(VERSION_FILE, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(bumped_options(options, new_version), handle, indent=2)
        handle.write("\n")

    summary = f"version to {new_version}"
    output = os.environ.get("GITHUB_OUTPUT")
    if output:
        with open(output, "a", encoding="utf-8") as handle:
            handle.write(f"summary={summary}\n")
            handle.write(f"slug={new_version}\n")
    print(f"Bumped {summary} (was {raw}).")


if __name__ == "__main__":
    main()
