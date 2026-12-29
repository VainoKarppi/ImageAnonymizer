#!/usr/bin/env python3
"""Check NuGet PackageReference versions and optionally update the project file."""
import argparse
import json
import os
import pathlib
import re
import sys
import time
import urllib.request

NUGET_INDEX = "https://api.nuget.org/v3-flatcontainer/{package}/index.json"
TAG_RE = re.compile(r"<PackageReference\b[^>]*>", re.IGNORECASE)
INCLUDE_RE = re.compile(r'\b(?:Include|Update)="([^"]+)"', re.IGNORECASE)
VERSION_RE = re.compile(r'\bVersion="([^"]+)"', re.IGNORECASE)


def version_key(value):
    core = value.split("-", 1)[0]
    parts = []
    for part in core.split("."):
        if not part.isdigit():
            break
        parts.append(int(part))
    if not parts:
        return None
    return tuple(parts + [0] * (4 - len(parts)))


def latest_stable(package):
    url = NUGET_INDEX.format(package=package.lower())
    last_error = None
    for attempt in range(3):
        try:
            with urllib.request.urlopen(url, timeout=30) as response:
                versions = json.load(response).get("versions", [])
            stable = [value for value in versions if re.fullmatch(r"\d+(?:\.\d+){1,3}", value)]
            if not stable:
                return None
            return max(stable, key=version_key)
        except Exception as error:  # noqa: BLE001 - network errors are warnings
            last_error = error
            if attempt < 2:
                time.sleep(2)
    print(f"warning: could not check {package}: {last_error}", file=sys.stderr)
    return None


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--project", default="src/ImageAnonymizer.csproj")
    parser.add_argument("--check", action="store_true", help="report updates without editing")
    parser.add_argument("--github-output", default=os.environ.get("GITHUB_OUTPUT", ""))
    args = parser.parse_args()

    project = pathlib.Path(args.project)
    text = project.read_text(encoding="utf-8")
    replacements = []
    updates = []

    for match in TAG_RE.finditer(text):
        tag = match.group(0)
        package_match = INCLUDE_RE.search(tag)
        version_match = VERSION_RE.search(tag)
        if not package_match or not version_match:
            continue
        package = package_match.group(1)
        current = version_match.group(1)
        latest = latest_stable(package)
        if latest is None:
            continue
        current_key = version_key(current)
        latest_key = version_key(latest)
        if current_key is None or latest_key is None or latest_key <= current_key:
            continue
        new_tag = tag.replace(f'Version="{current}"', f'Version="{latest}"', 1)
        replacements.append((match.start(), match.end(), new_tag))
        updates.append((package, current, latest))

    if not args.check:
        for start, end, new_tag in reversed(replacements):
            text = text[:start] + new_tag + text[end:]
        if updates:
            project.write_text(text, encoding="utf-8")

    if updates:
        for package, current, latest in updates:
            action = "Would update" if args.check else "Updated"
            print(f"{action} {package}: {current} -> {latest}")
    else:
        print("No NuGet package updates found.")

    if args.github_output:
        with open(args.github_output, "a", encoding="utf-8") as output:
            output.write(f"changed={'true' if updates else 'false'}\n")
            output.write("packages=" + ",".join(f"{p} {c}->{n}" for p, c, n in updates) + "\n")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
