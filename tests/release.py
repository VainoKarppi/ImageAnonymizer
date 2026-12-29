"""Offline release planning, packaging and update safety tests."""
import datetime
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile

ROOT = Path(__file__).resolve().parents[1]


def load(path):
    spec = importlib.util.spec_from_file_location(path.stem, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


release = load(ROOT / "scripts/release.py")
update = load(ROOT / "deploy/download-update.py")
TOOLS = dict(sdk="11.0.101", runtime="11.0.1", aspnet="11.0.1")
SHA = "a" * 40


class ReleaseTests(unittest.TestCase):
    def test_planning(self):
        tags = ["v1.0.9", "v1.0.10", "v2.0.0-beta"]
        previous = dict(commit=SHA, **TOOLS)
        self.assertEqual(release.next_tag([], None, SHA, TOOLS), "v1.0.0")
        self.assertEqual(release.next_tag(tags, previous, SHA, TOOLS), "")
        self.assertEqual(release.next_tag(tags, previous, "b" * 40, TOOLS), "v1.0.11")
        for key in TOOLS:
            newer = {**TOOLS, key: "11.0.102"}
            self.assertEqual(release.next_tag(tags, previous, SHA, newer), "v1.0.11")
        with self.assertRaises(ValueError):
            release.next_tag(tags, previous, SHA, dict(TOOLS, runtime="11.0.0"))

    def test_feed(self):
        feed = {"channel-version": "11.0", "latest-runtime": "11.0.1", "latest-sdk": "11.0.101",
                "support-phase": "active", "eol-date": "2028-11-14", "latest-release": "11.0.1",
                "releases": [{"release-version": "11.0.1", "runtime": {"version": "11.0.1"},
                              "aspnetcore-runtime": {"version": "11.0.1"}}]}
        today = datetime.date(2026, 12, 30)
        self.assertEqual(release.toolchain(feed, today), TOOLS)
        with self.assertRaises(ValueError):
            release.toolchain(feed, datetime.date(2028, 11, 14))
        for bad in ("12.0.100", "11.0.102-preview", "11.0.102\nversion=v0.0.0"):
            with self.assertRaises(ValueError):
                release.toolchain({**feed, "latest-sdk": bad}, today)

    def test_archives(self):
        with tempfile.TemporaryDirectory() as temp, unittest.mock.patch.dict(os.environ, GITHUB_SHA=SHA):
            from contextlib import chdir
            with chdir(temp), patch.object(release, "run", return_value=TOOLS["sdk"]):
                for rid in ("win-x64", "linux-arm64"):
                    self.check_archive(rid)

    def check_archive(self, rid):
        build = Path("src/bin/Release/net11.0") / rid
        build.mkdir(parents=True)
        frameworks = ["Microsoft.NETCore.App", "Microsoft.AspNetCore.App"]
        cfg = {"includedFrameworks": [{"name": n, "version": "11.0.1"} for n in frameworks]}
        (build / "ImageAnonymizer.runtimeconfig.json").write_text(json.dumps({"runtimeOptions": cfg}))
        libs = {f"runtimepack.{n}.Runtime.{rid}/11.0.1": {"type": "runtimepack"} for n in frameworks}
        libs["ImageAnonymizer/1.0.2"] = {"type": "project"}
        (build / "ImageAnonymizer.deps.json").write_text(json.dumps({"libraries": libs}))
        with self.assertRaises(ValueError):
            release.inventory(build, rid, "v1.0.2", dict(TOOLS, runtime="11.0.2"))
        root = Path("dist") / rid
        (root / "models").mkdir(parents=True)
        for filename in ["settings.json", "settings-local.json", "models.sha256", "private.pfx",
                         "ImageAnonymizer.exe" if rid.startswith("win") else "ImageAnonymizer"]:
            (root / filename).write_text("{}" if filename.startswith("settings") else "test")
        config = {}
        for kind in ("face", "plate"):
            name = kind + ".onnx"
            (root / "models" / name).write_bytes(b"weights")
            config[kind] = [dict(file=name, url=None, sha256=hashlib.sha256(b"weights").hexdigest())]
        (root / "models.json").write_text(json.dumps(config))
        release.package(rid, "v1.0.2", TOOLS)
        archive = next(Path("assets").glob(f"ImageAnonymizer-{rid}-update.*"))
        manifest, models = update.read_metadata(archive)
        self.assertEqual(manifest, dict(tag="v1.0.2", rid=rid, commit=SHA, **TOOLS))
        update.verify_models(models, root)
        if rid.startswith("win"):
            (root / "release.json").write_text(json.dumps(dict(manifest, tag="v1.0.1")))
            with patch.object(update, "ROOT", root), patch.object(update, "gh") as gh:
                def request(*args):
                    if args[:2] == ("release", "view"):
                        return "v1.0.2"
                    if args[0] == "api":
                        return SHA
                    if args[:2] == ("release", "download"):
                        (Path(args[-1]) / archive.name).write_bytes(archive.read_bytes())
                        return ""
                    self.assertEqual(args[:2], ("attestation", "verify"))
                    self.assertIn("refs/heads/main", args)
                    self.assertIn(SHA, args)
                    raise RuntimeError("unverified")
                gh.side_effect = request
                with self.assertRaisesRegex(RuntimeError, "unverified"):
                    update.main()
                self.assertFalse(Path("v1.0.2-" + archive.name).exists())
                gh.side_effect = lambda *args: "" if args[0] == "attestation" else request(*args)
                update.main()
                self.assertEqual(Path("v1.0.2-" + archive.name).read_bytes(), archive.read_bytes())
        if rid.startswith("win"):
            with zipfile.ZipFile(archive) as z, zipfile.ZipFile(Path("assets/ImageAnonymizer-win-x64.zip")) as full:
                self.assertEqual(set(full.namelist()) - set(z.namelist()),
                                 {"models/face.onnx", "models/plate.onnx", "settings.json", "settings-local.json"})
                self.assertNotIn("private.pfx", full.namelist())
                self.assertFalse(any(f.startswith("models/") or f.startswith("settings") for f in z.namelist()))
        (root / "models/face.onnx").write_bytes(b"bad")
        with self.assertRaises(ValueError):
            update.verify_models(models, root)
        with self.assertRaises(ValueError):
            release.package(rid, "v1.0.2", TOOLS)


if __name__ == "__main__":
    unittest.main()
