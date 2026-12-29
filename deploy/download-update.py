"""Opt-in verified download for an installed release. Never executes downloaded files."""
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import tarfile
import tempfile
import zipfile

REPO = "VainoKarppi/ImageAnonymizer"
ROOT = Path(__file__).resolve().parents[1]


def gh(*args):
    return subprocess.check_output(["gh", *args], text=True, timeout=300).strip()


def version(tag):
    if not re.fullmatch(r"v\d+\.\d+\.\d+", tag):
        raise ValueError("Expected a stable release tag")
    return tuple(map(int, tag[1:].split(".")))


def read_metadata(path):
    if path.suffix == ".zip":
        with zipfile.ZipFile(path) as archive:
            return [json.loads(archive.read(name)) for name in ("release.json", "models.json")]
    with tarfile.open(path, "r:gz") as archive:
        return [json.load(archive.extractfile(name)) for name in ("release.json", "models.json")]


def verify_models(config, root):
    for entry in config["face"] + config["plate"]:
        name = entry["file"]
        if not re.fullmatch(r"[\w.-]+\.onnx", name) or entry["url"]:
            raise ValueError("Invalid offline model configuration")
        with (root / "models" / name).open("rb") as stream:
            if hashlib.file_digest(stream, "sha256").hexdigest() != entry["sha256"].lower():
                raise ValueError(f"{name} does not match. Use a full release.")


def main():
    current = json.loads((ROOT / "release.json").read_bytes())
    rid = current["rid"]
    if not re.fullmatch(r"(linux|osx|win)-(arm64|x64)", rid):
        raise ValueError("Unknown installed platform")
    tag = gh("release", "view", "--repo", REPO, "--json", "tagName", "--jq", ".tagName")
    if version(tag) <= version(current["tag"]):
        print("No newer stable release.")
        return
    sha = gh("api", f"repos/{REPO}/commits/{tag}", "--jq", ".sha")
    if not re.fullmatch(r"[a-f0-9]{40}", sha):
        raise ValueError("Invalid release commit")
    ext = "zip" if rid.startswith("win-") else "tar.gz"
    name = f"ImageAnonymizer-{rid}-update.{ext}"
    destination = Path.cwd() / f"{tag}-{name}"
    with tempfile.TemporaryDirectory() as temp:
        path = Path(temp) / name
        gh("release", "download", tag, "--repo", REPO, "--pattern", name, "--dir", temp)
        gh("attestation", "verify", str(path), "--repo", REPO,
           "--signer-workflow", f"{REPO}/.github/workflows/release.yml",
           "--source-ref", "refs/heads/main", "--source-digest", sha, "--deny-self-hosted-runners")
        manifest, config = read_metadata(path)
        if (manifest["tag"], manifest["commit"], manifest["rid"]) != (tag, sha, rid):
            raise ValueError("Update does not match the requested release")
        verify_models(config, ROOT)
        with destination.open("xb") as output, path.open("rb") as source:
            shutil.copyfileobj(source, output)
    print(f"Verified {destination}. Installation has not been changed.")


if __name__ == "__main__":
    main()
