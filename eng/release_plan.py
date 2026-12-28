#!/usr/bin/env python3
"""Plans and checks a release of the Varig packages.

Every package under src/ shares one version (src/version.json) and is released together.

plan (before the build):
    Computes the public release version with nbgv and the notes of the unreleased commits with git-cliff. The
    release goes ahead when the version has no tag yet AND the notes list at least one commit; the notes skip
    release-automation commits (cliff.toml), so the commit that marks a release's public API as shipped does not
    cause another release on its own, and eng/keep_version.py keeps that commit from moving the version. Writes the
    full notes to --notes (the GitHub Release body) and a copy capped to nuget.org's release notes limit to
    src/RELEASE_NOTES.md, which src/Directory.Build.props packs as the packages' release notes. The plan, with the
    package ids, is written as JSON to --output: a list with one entry, the format of the plan in the
    Vulthil.SharedKernel repository, which releases several families of packages. Writes the GITHUB_OUTPUT keys
    "version", "tag", "title", "prerelease" and "notes". Fails when there is nothing to release.

verify (after the pack):
    Checks that the packages in --artifacts are the planned ones, at the planned version, so a release never publishes
    a package with a version that has no tag, and "wait" never waits for a package that was not published.

wait (after the publish):
    Waits until nuget.org lists every package in --plan at its planned version. A pull request that raises the package
    validation baseline restores the baseline packages from nuget.org, and the restore fails with NU1102 until
    nuget.org lists them. nuget.org lists the packages of one release minutes apart, so every package is checked.
    Fails when a package is still not listed after --timeout-minutes.
"""
import argparse
import glob
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.request
import zipfile

# nuget.org rejects a package whose release notes are longer than 35,000 characters.
PACKAGE_NOTES_LIMIT = 30000
NUGET_FLAT_CONTAINER = "https://api.nuget.org/v3-flatcontainer"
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


def package_ids():
    """Returns the package ids: every project folder directly under src/ is one package, named after the folder."""
    return sorted(entry for entry in os.listdir(SRC_ROOT) if os.path.isfile(os.path.join(SRC_ROOT, entry, f"{entry}.csproj")))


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

    release = {
        "version": version,
        "tag": tag,
        "title": f"Varig {version}",
        "prerelease": "-" in version,
        "notes": args.notes.replace(os.sep, "/"),
        "packages": package_ids(),
    }
    os.makedirs(os.path.dirname(args.output) or ".", exist_ok=True)
    with open(args.output, "w", encoding="utf-8", newline="\n") as handle:
        json.dump([release], handle, indent=2)
        handle.write("\n")

    write_output(
        {
            "version": version,
            "tag": tag,
            "title": release["title"],
            "prerelease": "true" if release["prerelease"] else "false",
            "notes": release["notes"],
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
    with open(args.plan, encoding="utf-8") as handle:
        planned = json.load(handle)
    planned_versions = {
        package: entry["version"] for entry in planned for package in entry["packages"]
    }

    found = set()
    errors = 0
    for path in sorted(glob.glob(os.path.join(args.artifacts, "*.nupkg"))):
        package_id, version = package_identity(path)
        if package_id not in planned_versions:
            print(f"::error::{package_id} was packed, but the plan does not list it.")
            errors += 1
            continue
        if version != planned_versions[package_id]:
            print(f"::error::{package_id} packed as {version}, but the plan releases {planned_versions[package_id]}.")
            errors += 1
        found.add(package_id)

    for package_id in sorted(set(planned_versions) - found):
        print(f"::error::{package_id} is planned for release, but no package was packed for it.")
        errors += 1

    print(f"Checked {len(found)} package(s).")
    return 1 if errors else 0


def is_listed(package_id, version):
    url = f"{NUGET_FLAT_CONTAINER}/{package_id.lower()}/index.json"
    try:
        with urllib.request.urlopen(url, timeout=30) as response:
            return version.lower() in json.load(response)["versions"]
    except urllib.error.HTTPError as error:
        # The index of a package that nuget.org does not list yet is a 404.
        if error.code == 404:
            return False
        print(f"::warning::nuget.org answered {error.code} for {url}; trying again.")
        return False
    except (urllib.error.URLError, TimeoutError, ValueError) as error:
        print(f"::warning::Could not read {url} ({error}); trying again.")
        return False


def wait(args):
    with open(args.plan, encoding="utf-8") as handle:
        planned = json.load(handle)
    pending = [(package, entry["version"]) for entry in planned for package in entry["packages"]]
    deadline = time.monotonic() + args.timeout_minutes * 60
    while True:
        still_pending = []
        for package, version in pending:
            if is_listed(package, version):
                print(f"nuget.org lists {package} {version}.")
            else:
                still_pending.append((package, version))
        pending = still_pending
        if not pending:
            print("nuget.org lists every released package.")
            return 0
        if time.monotonic() >= deadline:
            for package, version in pending:
                print(
                    f"::error::nuget.org does not list {package} {version} after {args.timeout_minutes:g} minutes. "
                    "A pull request that raises its baseline fails with NU1102 until it does; re-run the failed "
                    "check then."
                )
            return 1
        print(f"Waiting {args.interval_seconds:g}s for nuget.org to list {len(pending)} more package(s).")
        time.sleep(args.interval_seconds)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)

    plan_parser = commands.add_parser("plan", help="Decide the release version and write its notes")
    plan_parser.add_argument("--output", default="artifacts/release-plan.json", help="Plan file to write (default: artifacts/release-plan.json)")
    plan_parser.add_argument("--notes", default="artifacts/release-notes.md", help="Full notes file to write (default: artifacts/release-notes.md)")
    plan_parser.add_argument("--git-cliff", default="git-cliff", help="git-cliff executable (default: git-cliff)")
    plan_parser.add_argument(
        "--repository",
        default=os.environ.get("GITHUB_REPOSITORY", DEFAULT_REPOSITORY),
        help="owner/name of the GitHub repository, for links to the releases",
    )

    verify_parser = commands.add_parser("verify", help="Check that the packed packages are the planned ones")
    verify_parser.add_argument("--plan", default="artifacts/release-plan.json", help="Plan file to read (default: artifacts/release-plan.json)")
    verify_parser.add_argument("--artifacts", default="artifacts", help="Folder with the packed packages (default: artifacts)")

    wait_parser = commands.add_parser("wait", help="Wait until nuget.org lists every planned package")
    wait_parser.add_argument("--plan", default="artifacts/release-plan.json", help="Plan file to read (default: artifacts/release-plan.json)")
    wait_parser.add_argument("--timeout-minutes", type=float, default=30, help="Longest time to wait in total (default: 30)")
    wait_parser.add_argument("--interval-seconds", type=float, default=30, help="Time between two checks (default: 30)")

    args = parser.parse_args()
    commands_by_name = {"plan": plan, "verify": verify, "wait": wait}
    return commands_by_name[args.command](args)


if __name__ == "__main__":
    sys.exit(main())
