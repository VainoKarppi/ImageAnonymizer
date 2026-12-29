# ImageAnonymizer

A small .NET 10 web app and API that blurs faces and license plates locally. It uses ONNX Runtime on the CPU.

## Status

[![Release](https://github.com/VainoKarppi/ImageAnonymizer/actions/workflows/release.yml/badge.svg?branch=main)](https://github.com/VainoKarppi/ImageAnonymizer/actions/workflows/release.yml)
- Latest release: [releases/latest](https://github.com/VainoKarppi/ImageAnonymizer/releases/latest).

## Run it

Run the executable. On first launch you’ll be asked a few setup questions; press Enter to accept the defaults. Use `--skip` to skip those questions.

```powershell
ImageAnonymizer.exe
ImageAnonymizer.exe --skip
```

On Linux:

```sh
chmod +x ImageAnonymizer
./ImageAnonymizer
```

The first launch downloads the models, so you’ll need internet access once. Model filenames, URLs, checksums, the download timeout and the model directory live in `models.json`. Set `path` to a relative path (resolved from the app folder; default `./`) or an absolute path. `face` and `plate` are ordered lists: the first entry is the preferred model and later entries are used automatically if downloading, loading or inference fails. An entry with `"url": null` uses only the local file and requires `sha256`. Change app settings in `settings.json`, then restart.

Launch modes:

- No arguments: opens a native desktop window showing the web app (falls back to the browser if the window cannot be created).
- `--web`: starts the server and opens the default browser.
- `--server`: starts the server only (no window or browser). `--skip` without a mode flag also runs server-only.
- `--skip`: skips the first-time setup wizard (for unattended launches).

Open `http://localhost:5088/` for the web app, `/docs` for help, or `/swagger` for the API explorer.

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
