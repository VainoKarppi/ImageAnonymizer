# AGENTS.md

## Project
.NET 11 ASP.NET Core app/API in `src/` (`Program.cs`, `Detectors.cs`, `ImageOps.cs`) with a static UI in `src/web/`. Models are configured in `src/models.json` and downloaded at startup. Python integration tests live in `tests/`.

## Build and test (required before finishing)
From the repo root:

```powershell
./scripts/Publish.App.ps1 -Runtime win-x64
python tests/smoke.py dist/win-x64
python tests/examples.py dist/win-x64
python tests/cli.py dist/win-x64
```

- `scripts/Publish.App.ps1` builds offline desktop releases with bundled models into `dist/<rid>`; `smoke.py`/`examples.py` run against those folders (provision `models/` beforehand on an offline machine).
- `smoke.py`: startup, routes, option validation, PNG size/headers on a synthetic image.
- `examples.py`: real inference on `examples/*.png`; asserts faces/plates are found.
- Both copy `dist/<rid>` to a temp folder. First run downloads the models; later runs reuse copies already in the release folder.
- CI (`.github/workflows/ci.yml`) runs both suites on linux-x64, linux-arm64 and win-x64, and cross-publishes all six targets (including macOS) on Linux. On Linux use `-Runtime linux-x64` and the matching `dist/` path.

## Manual UI check
Run the published executable with `--server` using the default settings, open `http://127.0.0.1:5088/` and `/docs`, upload an `examples/` image, and check the masked result and `X-Faces-Detected` / `X-Plates-Detected` headers. `POST /blur?faces=false&plates=false` must return 422.

## Models
- `models.json` `path` is absolute or relative to the app folder (default `./`).
- `face` and `plate` are ordered lists: index 0 is preferred; later entries are fallbacks when download, model load or inference fails. Published config must contain only production models; do not add backup models.
- To test fallback, temporarily add a missing/invalid model as the first entry in a copy of `models.json`, verify the next model runs, then restore the file.

## Rules
- Never commit `settings.json`, `settings-local.json`, `dist/`, `bin/`, `obj/` or downloaded `*.onnx` files.
- Keep `src/web/index.html` docs, `DEVELOPERS.md` and `README.md` in sync when changing routes or options.
- On failure, report the exact command, output and whether the models downloaded successfully.
