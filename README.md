# ImageAnonymizer

A small .NET 10 web app and API that blurs faces and license plates locally. It uses ONNX Runtime on the CPU.

## Status

[![Release](https://github.com/VainoKarppi/ImageAnonymizer/actions/workflows/release.yml/badge.svg?branch=main)](https://github.com/VainoKarppi/ImageAnonymizer/actions/workflows/release.yml)
- Latest release: [releases/latest](https://github.com/VainoKarppi/ImageAnonymizer/releases/latest).

## Run it

| Mode | Windows | Linux / macOS |
| --- | --- | --- |
| Local desktop | `./ImageAnonymizer.exe` | `./ImageAnonymizer` |
| Console server | `./ImageAnonymizer.exe --server` | `./ImageAnonymizer --server` |

On Linux and macOS, run `chmod +x ImageAnonymizer` if needed.

**Desktop** opens the native window without configuration prompts. Its embedded web interface listens only on 127.0.0.1 using an automatically assigned port. Desktop mode uses built-in defaults, ignores server settings and stops when the window closes.

**Server** runs in the console and serves both the web interface and the API. It never opens a window or browser. Press Enter to accept each default. Subsequent launches let you reuse or edit the settings saved in `settings.json`. Press Ctrl+C to stop.

For access from a phone on the same network, choose the computer's LAN IP when prompted. For example, if you bind to `192.168.1.20` on port `5088`, open `http://192.168.1.20:5088/` on the phone. The default `127.0.0.1` only works on the host. See [SECURITY.md](SECURITY.md) before enabling network access.

Services and processes with redirected standard input reuse saved settings without prompting. If the file is missing, they create default settings bound to loopback.

The first launch downloads the models, so you’ll need internet access once. Model filenames, URLs, checksums, the download timeout and the model directory live in `models.json`. Set `path` to a relative path (resolved from the app folder; default `./`) or an absolute path. `face` and `plate` are ordered lists: the first entry is the preferred model and later entries are used automatically if downloading, loading or inference fails. An entry with `"url": null` uses only the local file and requires `sha256`. Change server settings in `settings.json`, then restart.

With default server settings, open `http://localhost:5088/` for the web app, `/docs` for help, or `/swagger` for the API explorer.

The desktop window and browser share a responsive interface. Choose, drop or paste one or more images. Set the masks once and process the batch. Each image is sent separately to `/blur`. Use the arrows or filename list to select an image. Drag the vertical bar left or right to compare the original on the left with the processed result on the right. Click the preview to enlarge it. The focused bar also supports arrow keys, Home and End.

Review each result before sharing. Download the selected PNG or save all successful PNGs in a ZIP built locally in the browser. Failed images are marked in the list and excluded from the ZIP. Changing settings clears all results. Choosing new files replaces the batch.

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
- When HTTPS is enabled, use `https://` in the web app, `/docs`, `/swagger` and API URLs.

## Publish

Install the .NET 10 SDK and PowerShell, then run `./Publish.ps1`. Add `-Runtime linux-arm64` for a single target, `-SelfContained` to include .NET, or `-IncludeModels` to bundle the checksum-verified models for offline use (in the release `models/` folder). Copy the whole publish folder. Publishing replaces old output but keeps `settings.json` and downloaded model files, and drops debug symbols, import libraries and other unused files.

For an offline desktop app, run `./Publish.App.ps1`. It builds self-contained single-file releases into `dist/<rid>`: one executable next to `models/`, `web/` and the config files, with a `models.json` that points at `models/` and never downloads, and a default `settings.json` (configurable with `-Address` and `-Port`). The executable opens the desktop window by default; see the launch modes above. Models are taken from `models/`, a previous release, `publish/<rid>`, or downloaded and verified on demand.

## API

```sh
curl -F "file=@photo.jpg" \
  "http://localhost:5088/blur?faces=true&plates=true&max_resolution=1440" \
  -o result.png
```

`POST /blur` takes a JPEG, PNG or WebP image under the `file` field. Limits are 15 MiB and 24 megapixels. The result is a PNG with detection counts in the response headers.

Useful options: `mode` (`blur`, `pixelate`, `solid`), `face_confidence` (0.1–1), `plate_confidence` (0.1–1, default 0.5; sent to the plate model divided by 10) and `max_resolution` (0–8192; 0 keeps the original size). API calls detect faces by default; the web UI enables faces and plates.

## Stay safe

The app listens on localhost by default and has no login. Built-in HTTPS (see [HTTPS](#https)) encrypts traffic but does not add authentication; don’t put it directly on the internet—use an HTTPS reverse proxy with authentication. Detectors can miss people or plates, so check every result. Solid masks are safest for sensitive images.

## Linux service

Install the ASP.NET Core 10 runtime and extract a Linux release. Then run `sudo bash deploy/install-service.sh`. Settings and models live in `/opt/imageanonymizer/`. Restart with `sudo systemctl restart imageanonymizer` and view logs with `journalctl -u imageanonymizer -f`.

## Test it

Publish a target and run both integration suites:

```sh
./Publish.ps1 -Runtime linux-arm64
python tests/smoke.py publish/linux-arm64
python tests/examples.py publish/linux-arm64
```

`tests/smoke.py` checks startup, routes, output format and size, and bad options on a synthetic image. `tests/examples.py` submits the images in `examples/` and asserts positive face and plate detections. Neither is an accuracy benchmark.

## Maintaining releases

Review [THIRD-PARTY.md](THIRD-PARTY.md) and run CI first. Protect `main` so pull requests need the `Required checks` result. Enable Dependabot security updates. Set `ENABLE_DEPENDABOT_AUTOMERGE=true` only after that protection is on. When you’re ready, set `ENABLE_RELEASES=true` and run the Release workflow once.

## License

Original code is MIT licensed. Third-party components have their own terms; see [THIRD-PARTY.md](THIRD-PARTY.md) and `licenses/`.

## Source layout

- `Program.cs` configures Kestrel, Swagger and application lifetime.
- `StartupSettings.cs` handles launch options, first-run setup and TLS certificates.
- `DesktopHost.cs` manages Photino and desktop shutdown. `WindowsConsole.cs` connects the Windows server to a console.
- `ModelLoader.cs` prepares verified models for `Detectors.cs`.
- `AppEndpoints.cs` maps the UI and API routes. `ImageOps.cs` handles image transformations.
- `web/index.html` contains the workspace and API reference. Each has its own CSS and JavaScript in `web/`. Restart the server after changing these files.

For smoke tests on machines with a read-only certificate store, set `IMAGEANONYMIZER_TEST_PFX` to a temporary test PFX with password `test`. Otherwise the test harness uses `dotnet dev-certs`.
