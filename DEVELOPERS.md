# ImageAnonymizer developer guide

This guide covers building, publishing, testing, configuring and extending ImageAnonymizer. For end-user instructions, see [README.md](README.md).

ImageAnonymizer is a .NET 11 ASP.NET Core app and API that blurs faces and license plates locally on the CPU using ONNX Runtime. The static UI lives in `src/web/`.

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
- All suites copy `dist/<rid>` to a temp folder. The published folder already includes verified model files.
- CI (`.github/workflows/ci.yml`) runs application integration tests on linux-x64, linux-arm64 and win-x64. Linux x64 also tests ZIP and release tools. Windows ARM64 and macOS targets are cross-built on Linux. On Linux use `-Runtime linux-x64` and the matching `dist/` path.
- For smoke tests on machines with a read-only certificate store, set `IMAGEANONYMIZER_TEST_PFX` to a temporary test PFX with password `test`. Otherwise the test harness uses `dotnet dev-certs`.

### Manual UI check

Run the published executable with `--server` using the default settings, open `http://127.0.0.1:5088/` and `/docs`, upload an `examples/` image, and check the masked result and `X-Faces-Detected` / `X-Plates-Detected` headers. `POST /blur?faces=false&plates=false` must return 422.

## Run from source

| Mode | Windows | Linux / macOS |
| --- | --- | --- |
| Local desktop | `./ImageAnonymizer.exe` | `./ImageAnonymizer` |
| Console server | `./ImageAnonymizer.exe --server` | `./ImageAnonymizer --server` |

On Linux and macOS, run `chmod +x ImageAnonymizer` if needed.

**Desktop** opens the native window without configuration prompts. It uses `settings-local.json`; if that file is missing, it is created as a copy of `settings.json` (or with defaults if neither exists). The web UI and API start on the address and port in that file and stop when the window closes. If the configured port is in use, the desktop window and its API use a free port for that launch only. `--server` fails on a port conflict. Both modes default to `http://127.0.0.1:5088`. A LAN or wildcard bind also exposes the desktop API to the network. The examples on `/docs` use the URL you opened.

**Server** runs in the console and serves both the web interface and the API. It never opens a window or browser. On first launch (no `settings.json`) press Enter to accept each default; later launches use saved settings directly. Press Ctrl+C to stop.

For access from a phone on the same network, choose the computer's LAN IP when prompted. For example, if you bind to `192.168.1.20` on port `5088`, open `http://192.168.1.20:5088/` on the phone. The default `127.0.0.1` only works on the host. See [SECURITY.md](SECURITY.md) before enabling network access.

Services and processes with redirected standard input reuse saved settings without prompting. If the file is missing, they create default settings bound to loopback.

### Command-line options

Run `ImageAnonymizer --help` for the full list. Every setting in `settings.json` has a matching option, for example `--port 5090`, `--address 0.0.0.0`, `--faces false`, `--max-upload-mib 25` or `--https true`. Options apply to that launch only and are not saved to `settings.json`; supplying any option skips the interactive settings prompt. Both `--option value` and `--option=value` work, and boolean options without a value mean `true`.

`--verbose` prints debug details about startup, settings, model loading, requests and image processing, and shows full exception details on failure. Without it, startup errors print only a short message and framework request logs are hidden. `--skip-setup` skips the first-run interactive prompts and writes default settings when `settings.json` is missing (used by the VS Code debug configurations).

`--log-file [path]` also writes console output (startup lines, errors and, with `--verbose`, debug/request logs) to a timestamped file. Without a path it uses `ImageAnonymizer.log` in the app folder; a relative path is resolved from the app folder. The file is capped at 2 MiB: when full, the oldest half is dropped on a line boundary. If the file or folder cannot be written, file logging is silently disabled without stopping the app. The service installers pass `--log-file`, while their native logs remain available too (`journalctl -u imageanonymizer` / Windows Event Viewer).

### CLI batch conversion

Convert one image or every supported image in a folder to masked PNGs without starting the server:

```sh
ImageAnonymizer --input photo.jpg --output masked.png
ImageAnonymizer --input images/ --output masked/
```

`--output` accepts an explicit PNG file (single input) or a directory. Folder input processes supported image files at the top level into `<name>-blurred.png`, printing `[n/total]` progress as work completes. Files are processed in parallel; by default batch conversion uses every CPU core (see `MaxParallelJobs`). The `--faces`, `--plates`, confidence and resolution options from `settings.json` apply, and `--mode blur|pixelate|solid` selects the mask. Exit codes: `0` success, `1` processing/input failure, `2` invalid arguments. `--input` and `--output` must be used together.

## Configuration

### Settings

Full releases include both models. Source builds can download missing pinned weights. Change server settings in `settings.json`, then restart.

`MaxParallelJobs` in `settings.json` caps how many images are processed at the same time. `0` (default) is automatic: half the available CPU cores for the HTTP server and desktop window, all cores for `--input`/`--output` batch conversion. Set a positive number to cap it explicitly. `JobRetentionMinutes` (default `30`) controls how long async job results stay in memory. The same values are available as `--max-parallel-jobs` and `--job-retention-minutes`.

`AutoProcess` (default `true`) and `AutoDownload` (default `false`) set the UI defaults. The UI toggles apply to the current page. `GET /config` exposes these as `auto_process` and `auto_download`, plus `can_save_defaults` when the app can write defaults. In the desktop window, **Save as default** stores the current detection targets, resolution, confidence thresholds, toggles and language in `settings-local.json` and applies them immediately, while **Restore defaults** resets those values to the built-in defaults; the `--server` mode keeps using `settings.json` (`POST /settings/defaults` and `POST /settings/defaults/reset` are available only in the desktop window).

### Models

Model filenames, URLs, checksums, the download timeout and the model directory live in `models.json` (source copy: `src/models.json`). Set `path` to a relative path (resolved from the app folder; default `./`) or an absolute path.

`face` and `plate` are ordered lists: index 0 is the preferred model and later entries are fallbacks used automatically if downloading, loading or inference fails. An entry with `"url": null` uses only the local file and requires `sha256`. Published config must contain only production models; do not add backup models. To test fallback, temporarily add a missing/invalid model as the first entry in a copy of `models.json`, verify the next model runs, then restore the file.

### Languages

Set `DefaultLanguage` in `settings.json` (or `settings-local.json` for the desktop window) to `"en"` (English, the default), `"fi"`, `"de"`, `"fr"`, `"sv"`, `"es"` or `"automatic"` and restart. Automatic mode checks the browser’s preferred languages in order, matches regional variants such as `fi-FI` and falls back to English. A manual selection takes precedence. The desktop app stores the selected language in the current user’s ImageAnonymizer profile (`%LOCALAPPDATA%\ImageAnonymizer\language.txt` on Windows). Browsers use a one-year cookie for the same host, shared across ports. Local storage provides a fallback for the same port when cookies are disabled.

The workspace and API documentation support English, Finnish, German, French, Swedish and Spanish. Translations live in `src/web/localizations/` as one JSON file per language (filename is the language code; the file contains `name`, optional `order`, and `messages`). Add a file there to add a language; missing message keys fall back to English, and the language menu is built from the folder automatically. Use **Licenses** in the top menu to read bundled notices. `GET /licenses` returns the documents as a JSON object keyed by filename or relative path. The license dialog opens with the application’s MIT license selected. In the API reference, `data-rich` messages use numbered placeholders such as `{0}` for inline `<code>` elements in their original HTML order. Keep each placeholder exactly once per translation. The order can change to fit the language.

### HTTPS

Set `Https` to `true` in `settings.json` to serve the app over HTTPS on the configured `Port` instead of HTTP:

```json
{
  "Https": true,
  "CertificatePath": "C:\\certs\\imageanonymizer.pfx",
  "CertificatePassword": "secret"
}
```

- Without `CertificatePath`, Kestrel uses the ASP.NET Core development certificate (create it with `dotnet dev-certs https`).
- `CertificatePath` accepts a PFX/P12 file (with optional `CertificatePassword`), or a PEM/CRT file. For a PEM certificate with a separate private key, also set `CertificateKeyPath`; a combined PEM file containing both can use `CertificatePath` alone.
- Certificate paths are resolved from the app folder unless absolute. Publishing removes extra files from the publish folder, so prefer an absolute path outside it.
- When HTTPS is enabled, use `https://` in the web app, `/docs` and API URLs.

## API

```sh
curl -F "file=@photo.jpg" \
  "http://localhost:5088/blur?faces=true&plates=true&max_resolution=1440" \
  -o result.png
```

`POST /blur` takes a JPEG, PNG or WebP image under the `file` field. Limits are 15 MiB and 24 megapixels. The result is a PNG with detection counts in the response headers.

Useful options: `mode` (`blur`, `pixelate`, `solid`), `output_format` (`png`, `jpeg`, `webp`), `face_confidence` (0.1–1), `plate_confidence` (0.1–1, default 0.5; sent to the plate model divided by 10) and `max_resolution` (0–8192; 0 keeps the original size). API calls detect faces by default; the web UI enables faces and plates.

Input formats: JPEG, PNG, WebP and BMP decode through SkiaSharp; TIFF and PDF are decoded by `src/ImageFormats.cs` without extra libraries. The TIFF decoder supports uncompressed, PackBits, LZW, Deflate and single-strip JPEG data, 1/8/16-bit samples, grayscale, RGB, RGBA, palette and CMYK, predictors 1–2 and orientations. PDF input extracts the largest embedded raster image (DCTDecode, FlateDecode or ASCIIHexDecode, with PNG/TIFF predictors); vector or text-only PDFs are rejected. AVIF is transcoded to PNG in the browser UI; server-side AVIF depends on the SkiaSharp build exposing an AVIF codec.

Output formats: `output_format=png|jpeg|webp` (JPEG/WebP quality 90). Per-request selection requires `EnableOutputFormatSelection=true` (default `false`); otherwise requests use `OutputFormat` (default `png`) and ignore the query parameter. `GET /config` exposes both settings, and **Save as default** stores `output_format`. The response `Content-Type` matches the selected format, and CLI batch conversion uses `OutputFormat` (and the matching extension) unless `--output-format` overrides it.

Other routes: `/health` checks the server, `/config` returns UI defaults, `/licenses` returns bundled licenses and notices as JSON, and `POST /settings/defaults` / `POST /settings/defaults/reset` are available only in the desktop window.

Response headers include detection counts (`X-Faces-Detected`, `X-Plates-Detected`), output dimensions (`X-Output-Width`, `X-Output-Height`) and masked rectangles (`X-Masks`, semicolon-separated `x,y,w,h` values in output pixels). The body is PNG, JPEG or WebP matching `output_format`. Errors: `400` invalid image; `413` upload too large; `422` invalid options; `404` unknown job or item; `503` processing, model or queue failure. Errors usually include a JSON `detail`.

### Async jobs

For large images or batches that could outlast an HTTP timeout, upload with `POST /jobs` and poll `GET /jobs/{id}`. Each uploaded file is one `file` field; options use the same query parameters as `/blur`.

```sh
curl -F "file=@photo1.jpg" -F "file=@photo2.jpg" \
  "http://localhost:5088/jobs?faces=true&plates=true"
# -> 202 with {"id": "...", "status": "queued", "total": 2, "status_url": "/jobs/..."}

curl "http://localhost:5088/jobs/<id>"
curl "http://localhost:5088/jobs/<id>/items/0/result" -o result.png
```

`GET /jobs/{id}` returns counts (`total`, `completed`, `failed`), timestamps and an `items` array. Each item has `index`, `name`, `status` (`queued`, `processing`, `completed`, `failed`), detection counts, dimensions, `result_url` and `error`. The job status is `queued`, `processing`, `completed`, `partial` or `failed`. Results live in memory for `JobRetentionMinutes` (default 30); at most 256 jobs can be active, after which `POST /jobs` returns `503`. A `/jobs` request may carry up to eight times the per-file upload limit, capped at 256 MiB.

### Limits and privacy

Images must be JPEG, PNG, WebP, BMP, AVIF, TIFF or PDF, under 15 MiB each and 24 megapixels. A `/jobs` request may carry up to eight times the per-file upload limit, capped at 256 MiB. The app doesn’t intentionally retain images, but ASP.NET Core may create temporary multipart files.

## UI notes

The desktop window and browser share a responsive interface. Choose, drop or paste one or more images. Processing starts on upload by default. Turn off **Process on upload** to review the settings first. **Download automatically** saves a PNG for one image or a ZIP of successful results for a batch, including when you process manually. Browser download permissions apply.

Each image is sent separately to `/blur`, and batches run several requests concurrently up to `MaxParallelJobs` (`max_parallel_jobs` in `GET /config`). Use the arrows or filename list to select an image. Drag the vertical bar left or right to compare the original on the left with the processed result on the right. Click the preview to enlarge it. The focused bar also supports arrow keys, Home and End.

**Edit mask** enables manual masking on the processed image in the browser: drag a rectangle or circle and the region is blurred, pixelated or filled with solid black using the selected masking method (defaulting to the current method in `settings.json`). Automatic detections are returned in the `X-Masks` header and become editable masks too (moved, resized or deleted), with the canvas rebuilt from the original image when auto masks exist. Existing masks can be dragged to move them, resized from their corner handles, and hovering a mask shows a delete button above it (or press Delete/Backspace). Undo and Redo (Ctrl+Z / Ctrl+Y, plus Ctrl+Shift+Z) are kept per image across edit sessions until the image is processed again. The edit is applied to the result PNG used by the single download and ZIP, and the canvas implementation mirrors `Detectors.Mask` in `src/Detectors.cs`. The progress bar and elapsed time hide two seconds after processing completes.

Review each result before sharing. Download the selected PNG or save all successful PNGs in a ZIP built locally in the browser. Failed images are marked in the list and excluded from the ZIP. Changing mask settings keeps the current comparison and downloads available. Press **Process image** again to apply the new settings to the selection. Choosing new files replaces the batch.

## Publish

Releases are built with `./scripts/Publish.App.ps1`. It builds self-contained, compressed and trimmed single-file releases into `dist/<rid>`: one executable next to `models/`, `web/` and the config files, with a `models.json` that points at `models/` and never downloads, and default `settings.json` and `settings-local.json` files (configurable with `-Address` and `-Port`). The executable opens the desktop window by default. Models are taken from the model cache, a previous release, or downloaded and verified on demand. The release workflow attaches these offline archives (models included) to GitHub Releases.

## Services

### Linux service

Extract a Linux release. Then run `sudo bash deploy/install-service.sh`. Settings and models live in `/opt/imageanonymizer/`. Restart with `sudo systemctl restart imageanonymizer` and view logs with `journalctl -u imageanonymizer -f` (systemd `Restart=on-failure` restarts crashes). The unit also passes `--log-file`, writing `/var/log/imageanonymizer/ImageAnonymizer.log` (2 MiB capped).

### Windows service

Extract a Windows release. From an elevated PowerShell prompt run `powershell -ExecutionPolicy Bypass -File deploy\install-service.ps1`. The installer shows the release folder, install folder, effective settings, service account, command and log file, and asks for confirmation before making changes; pass `-InstallDir` to choose another folder or `-Force` to skip the prompt. Settings and models live in `%ProgramFiles%\ImageAnonymizer\`, and the service runs as the virtual account `NT SERVICE\ImageAnonymizer`. Restart with `Restart-Service ImageAnonymizer`. Windows service recovery actions restart the process after failures (reset daily; 10s, 10s, 30s delays); Task Scheduler is not used. Logs are written to `logs/ImageAnonymizer.log` in the install folder (2 MiB capped) and errors go to Event Viewer under Windows Logs > Application (source `ImageAnonymizer`).

## Security

The app listens on localhost by default and has no login. Built-in HTTPS encrypts traffic but does not add authentication; don’t put it directly on the internet—use an HTTPS reverse proxy with authentication. Detectors can miss people or plates, so check every result. Solid masks are safest for sensitive images. See [SECURITY.md](SECURITY.md).

## Maintaining releases

See [Security updates and release operations](SECURITY-UPDATES.md) for branch protection, release variables, dependency policy, daily runtime servicing, attestation verification and installation. The hosted release job publishes a self-contained offline archive and a smaller update per platform. Both use the same binary.

Run `python tests/release.py` with Python 3.11 or newer for offline planner, packaging and integrity tests. The GitHub Actions build uses `scripts/NuGet.Release.Config` to audit against nuget.org. Local builds respect the developer's configured package sources.

## Source layout

- `src/` contains the .NET project: `Program.cs` configures Kestrel and application lifetime; `StartupSettings.cs` handles launch options, first-run setup and TLS certificates; `DesktopHost.cs` manages Photino and desktop shutdown; `WindowsConsole.cs` connects the Windows server to a console; `ModelLoader.cs` prepares verified models for `Detectors.cs`; `AppEndpoints.cs` maps the UI and `/blur`; `Jobs.cs` implements the async `/jobs` API; `ProcessingHub.cs` bounds concurrent image inference; `ImageOps.cs` handles image transformations.
- `src/web/` contains the workspace, API reference, CSS, JavaScript and `localizations/`. Restart the server after changing these files.
- `scripts/` contains `Publish.App.ps1`, the release builder used locally and in CI, and `release.py` for planning, runtime checks and packaging.

## Rules

- Never commit `settings.json`, `settings-local.json`, `dist/`, `bin/`, `obj/` or downloaded `*.onnx` files.
- Keep `src/web/index.html` docs and `README.md`/`DEVELOPERS.md` in sync when changing routes or options.
- On failure, report the exact command, output and whether the models downloaded successfully.

## License

Original code is MIT licensed. Third-party components have their own terms; see [THIRD-PARTY.md](THIRD-PARTY.md) and `licenses/`.
