#!/usr/bin/env python3
"""Keeps the version of the packages where it is across the commit of a release-automation PR.

nbgv counts every commit that touches the pathFilters of src/version.json into the patch number, and cliff.toml leaves
the release-automation commits out of the release notes. Without this script, such a commit uses up a patch number that
has nothing to release. Run it after the PR's other changes and before its commit: when the uncommitted changes touch
the pathFilters, it lowers versionHeightOffset in src/version.json by one, so the commit builds the version of its
parent. src/version.json is itself in the pathFilters, so the commit always counts when this script changes it.

The offset makes up for exactly one commit, so the PR must be squash-merged, which is the only merge method of the
repository.
"""
import json
import os
import subprocess

SRC_ROOT = "src"
VERSION_FILE = os.path.join(SRC_ROOT, "version.json")


def touch_path_filters(path_filters):
    """Returns whether an uncommitted change touches the pathFilters.

    git reads them as they are: they are pathspecs relative to the folder of version.json.
    """
    status = subprocess.run(
        ["git", "status", "--porcelain", "--untracked-files=all", "--", *path_filters],
        cwd=SRC_ROOT,
        check=True,
        capture_output=True,
        text=True,
    ).stdout
    return bool(status)


def lower_offset(options):
    applies_to = options.get("versionHeightOffsetAppliesTo")
    # nbgv ignores an offset that applies to another version, so such an offset counts as 0.
    offset = options.get("versionHeightOffset", 0) if applies_to in (None, options["version"]) else 0
    options["versionHeightOffset"] = offset - 1
    options["versionHeightOffsetAppliesTo"] = options["version"]


def main():
    with open(VERSION_FILE, encoding="utf-8-sig") as handle:
        options = json.load(handle)

    if not touch_path_filters(options["pathFilters"]):
        print("The changes touch no path that counts for the version.")
        return

    lower_offset(options)
    with open(VERSION_FILE, "w", encoding="utf-8", newline="\n") as handle:
        json.dump(options, handle, indent=2)
        handle.write("\n")
    print(f"versionHeightOffset lowered to {options['versionHeightOffset']}.")


if __name__ == "__main__":
    main()
