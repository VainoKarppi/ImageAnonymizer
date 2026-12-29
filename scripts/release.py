"""Read-only release planning and packaging. Publication runs in a separate job."""
import datetime
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tarfile
import urllib.request
import zipfile

CHANNEL = "11.0"
FEED = f"https://builds.dotnet.microsoft.com/dotnet/release-metadata/{CHANNEL}/releases.json"
APP = "ImageAnonymizer"
TAG = re.compile(r"v(\d+)\.(\d+)\.(\d+)")


def run(*args):
    return subprocess.check_output(args, text=True, timeout=90).strip()


def toolchain(metadata, today):
    if (metadata["channel-version"] != CHANNEL or metadata["support-phase"] not in ("active", "maintenance")
            or today >= datetime.date.fromisoformat(metadata["eol-date"])):
        raise ValueError("Unsupported .NET channel. Review the target framework before releasing.")
    release = next(r for r in metadata["releases"] if r["release-version"] == metadata["latest-release"])
    versions = dict(sdk=metadata["latest-sdk"], runtime=metadata["latest-runtime"],
                    aspnet=release["aspnetcore-runtime"]["version"])
    if (release["runtime"]["version"] != versions["runtime"]
            or not all(re.fullmatch(r"11\.0\.\d+", v) for v in versions.values())):
        raise ValueError("Unexpected or inconsistent Microsoft release metadata")
    return versions


def next_tag(tags, previous, sha, versions):
    numbers = [tuple(map(int, match.groups())) for t in tags if (match := TAG.fullmatch(t))]
    if previous:
        for key, value in versions.items():
            if tuple(map(int, previous[key].split("."))) > tuple(map(int, value.split("."))):
                raise ValueError(f"Refusing a {key} downgrade")
        if previous["commit"] == sha and all(previous[k] == v for k, v in versions.items()):
            return ""
    if not numbers:
        return "v1.0.0"
    major, minor, patch = max(numbers)
    return f"v{major}.{minor}.{patch+1}"


def plan():
    with urllib.request.urlopen(FEED, timeout=30) as response:
        versions = toolchain(json.load(response), datetime.datetime.now(datetime.timezone.utc).date())
    tags = run("git", "tag", "--list", "v*").splitlines()
    releases = json.loads(run("gh", "release", "list", "--limit", "1", "--exclude-drafts",
                              "--exclude-pre-releases", "--json", "tagName"))
    previous = None
    if releases:
        tag = releases[0]["tagName"]
        if not TAG.fullmatch(tag) or tag not in tags:
            raise ValueError("Latest release is not a known stable tag")
        assets = json.loads(run("gh", "release", "view", tag, "--json", "assets"))["assets"]
        if any(a["name"] == "release.json" for a in assets):
            previous = json.loads(run("gh", "release", "download", tag, "--pattern", "release.json", "--output", "-"))
            if previous["tag"] != tag or previous["commit"] != run("git", "rev-list", "-n1", tag):
                raise ValueError("Previous release manifest and tag disagree")
    sha = os.environ["GITHUB_SHA"]
    if run("git", "rev-parse", "HEAD") != sha:
        raise ValueError("Unexpected checkout")
    version = next_tag(tags, previous, sha, versions)
    print(versions, version or "Already published")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print("version=" + version, file=output)
        print("toolchain=" + json.dumps(versions), file=output)


def inventory(build, rid, tag, expected):
    config = json.loads((build / f"{APP}.runtimeconfig.json").read_text(encoding="utf-8-sig"))
    frameworks = {f["name"]: f["version"] for f in config["runtimeOptions"]["includedFrameworks"]}
    deps = json.loads((build / f"{APP}.deps.json").read_text(encoding="utf-8-sig"))
    libs = deps["libraries"]
    versions = dict(sdk=run("dotnet", "--version"), runtime=frameworks["Microsoft.NETCore.App"],
                    aspnet=frameworks["Microsoft.AspNetCore.App"])
    if expected and versions != expected:
        raise ValueError(f"SDK or bundled runtime mismatch: {versions} != {expected}")
    if not TAG.fullmatch(tag) or f"{APP}/{tag[1:]}" not in libs:
        raise ValueError("Application version does not match release tag")
    components = []
    for name, version in frameworks.items():
        pack = f"{name}.Runtime.{rid}"
        if f"runtimepack.{pack}/{version}" not in libs:
            raise ValueError(f"Missing runtime pack {pack}/{version}")
    for key, info in sorted(libs.items()):
        if info["type"] not in ("package", "runtimepack"):
            continue
        name, version = key.removeprefix("runtimepack.").split("/")
        components.append(dict(type="library", name=name, version=version,
                               purl=f"pkg:nuget/{name}@{version}"))
    if not components:
        raise ValueError("No dependencies found")
    return versions, {"bomFormat": "CycloneDX", "specVersion": "1.5", "version": 1,
                      "metadata": {"component": dict(type="application", name=APP, version=tag[1:])},
                      "components": components}


def package(rid, tag, expected):
    root = Path("dist") / rid
    assets = Path("assets")
    assets.mkdir(exist_ok=True)
    build = Path("src/bin/Release/net11.0") / rid
    versions, bom = inventory(build, rid, tag, expected)
    windows = rid.startswith("win-")
    exe = root / (APP + ".exe" if windows else APP)
    if not windows:
        exe.chmod(0o755)
    manifest = dict(tag=tag, rid=rid, commit=os.environ["GITHUB_SHA"], **versions)
    (root / "release.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    if rid == "linux-x64":
        (assets / "release.json").write_text(json.dumps({k: v for k, v in manifest.items() if k != "rid"}), encoding="utf-8")
    sbom = json.dumps(bom, indent=2)
    (assets / f"{APP}-{rid}.cdx.json").write_text(sbom, encoding="utf-8")
    (root / "sbom.cdx.json").write_text(sbom, encoding="utf-8")
    models = json.loads((root / "models.json").read_text(encoding="utf-8-sig"))
    for entry in models["face"] + models["plate"]:
        path = root / "models" / entry["file"]
        with path.open("rb") as stream:
            if entry["url"] or hashlib.file_digest(stream, "sha256").hexdigest() != entry["sha256"].lower():
                raise ValueError("Invalid offline model bundle")
    # Never distribute a developer's settings, logs, certificates or unrelated files.
    files = [exe, root / "release.json", root / "sbom.cdx.json", root / "models.json", root / "models.sha256"]
    for folder in ("web", "docs", "deploy", "licenses"):
        files.extend(sorted(f for f in (root / folder).rglob("*")
                            if f.is_file() and "__pycache__" not in f.parts))
    for filename in ("settings.json", "settings-local.json"):
        settings = json.loads((root / filename).read_text(encoding="utf-8-sig"))
        if any(value for k, value in settings.items() if k.lower().startswith("certificate")):
            raise ValueError("Refusing to distribute configured certificate settings")
    for suffix in ("-update", ""):
        if not suffix:
            files.extend(root / "models" / m["file"] for m in models["face"] + models["plate"])
            files.extend([root / "settings.json", root / "settings-local.json"])
        base = f"{APP}-{rid}{suffix}"
        if windows:
            with zipfile.ZipFile(assets / (base + ".zip"), "w", zipfile.ZIP_DEFLATED) as archive:
                for f in files:
                    archive.write(f, f.relative_to(root))
        else:
            with tarfile.open(assets / (base + ".tar.gz"), "w:gz", compresslevel=5) as archive:
                for f in files:
                    archive.add(f, f.relative_to(root).as_posix(), recursive=False)


if __name__ == "__main__":
    if sys.argv[1:] == ["plan"]:
        plan()
    elif len(sys.argv) == 3 and sys.argv[1] == "package":
        package(sys.argv[2], os.environ["VERSION"], json.loads(os.environ["TOOLCHAIN"]))
    else:
        sys.exit("Expected plan or package <rid>")
