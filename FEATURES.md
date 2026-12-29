# ImageAnonymizer features

Implemented behavior only. Open ideas live in [IDEAS.md](IDEAS.md).

## Input and output
- [x] Input formats: JPEG, PNG, WebP, BMP, TIFF and PDF, plus AVIF in the web/desktop UI (decoded by the browser before upload).
- [x] PDF input extracts the largest embedded raster image (DCTDecode, FlateDecode and ASCIIHexDecode with predictors).
- [x] TIFF decoding supports uncompressed, PackBits, LZW, Deflate and single-strip JPEG data; 1/8/16-bit samples; grayscale, RGB, RGBA, palette and CMYK; strips/tiles; predictors 1–2 and orientation.
- [x] Output formats: PNG by default, plus JPEG and WebP (quality 90) with an optional output-format selector.
- [x] Configurable maximum output resolution with presets, custom size and original size; aspect ratio preserved and images are never upscaled.
- [x] Re-encoded outputs omit the original image metadata.
- [x] Single-image download, batch ZIP download and output-filename extension matching the selected format.
- [x] Copy masked image to the clipboard as PNG, including a fallback for WebViews without clipboard write access.
- [x] Processed-image context menu: **Edit manually**, **Copy image** and **Save image as**.

## Detection and masking
- [x] Face detection (YuNet) and license-plate detection (RT-DETR) running locally with ONNX Runtime on the CPU.
- [x] Configurable face/plate targets and confidence thresholds.
- [x] Masking methods: Gaussian blur, pixelation and solid black mask.
- [x] Automatic masks are returned to the UI via the `X-Masks` header and can be moved, resized or deleted when the input is browser-decodable.
- [x] Manual masking editor: draw rectangles or circles using blur, pixelation or solid fill.
- [x] Mask editing: move masks, resize from corner handles, hover delete button, Delete/Backspace removal.
- [x] Undo/Redo with buttons and Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z; edit history persists across edit sessions until reprocessing.
- [x] Auto-process on upload and auto-download defaults.
- [x] Status warnings for zero detections, failures and changed settings; progress bar hides two seconds after completion.
- [x] Per-model fallback lists and SHA-256 verification configured in `models.json`.
- [x] Models are bundled in published releases; source/first-run setups can download them once.

## Workspace and review
- [x] Responsive desktop and browser UI with drag-and-drop, file picker and clipboard paste.
- [x] Original/processed comparison slider with keyboard support and enlarged lightbox preview.
- [x] Multi-image queue with previous/next navigation and per-image status.
- [x] Batch processing concurrency capped by `MaxParallelJobs`.
- [x] Save as default and Restore defaults in the desktop window (targets, resolution, thresholds, automation, language and output format).
- [x] UI languages: English, Finnish, German, French and Swedish, including automatic browser-language selection.
- [x] Built-in license browser and `GET /licenses` JSON endpoint.
- [x] Process image button disabled when settings are unchanged since the last run.

## CLI and automation
- [x] `--input`/`--output` batch conversion for one image or a folder, with parallel workers and `[n/total]` progress.
- [x] CLI accepts all input formats above and writes PNG, JPEG or WebP (`--output-format`).
- [x] Exit codes: `0` success, `1` processing/input error, `2` invalid arguments.
- [x] Launch options include `--help`, `--verbose`, `--skip-setup`, `--server`, `--log-file [path]` and every `settings.json` setting.
- [x] `--log-file` writes timestamped logs next to the executable (or a custom path), caps the file at 2 MiB, rolls from the top and never crashes on permission errors.
- [x] Verbose logs redact `--certificate-password` values.

## Settings and configuration
- [x] `settings.json` for server mode and `settings-local.json` for the desktop window; first-run interactive setup.
- [x] Settings: bind address, port, default language, auto-process, auto-download, HTTPS/certificates, max resolution, max upload size, face/plate targets and confidence, max parallel jobs, job retention, output format and output-format selection.
- [x] `EnableOutputFormatSelection` controls whether the UI selector and per-request `output_format` override are available.
- [x] CLI overrides apply to one run without saving to `settings.json`.

## API and server
- [x] `POST /blur` returns a processed image with detection counts, output dimensions and mask rectangles in response headers.
- [x] Async job API: `POST /jobs`, `GET /jobs/{id}` and per-item result downloads with in-memory retention.
- [x] Auxiliary routes: `/health`, `/config`, `/licenses`, desktop-only `/settings/defaults` and `/settings/defaults/reset`.
- [x] Built-in `/docs` API reference and optional HTTPS with PFX/PEM certificates.
- [x] Default localhost bind and no authentication; optional LAN/wildcard binding for network use.

## Desktop, deployment and logging
- [x] Native desktop window by default and console/browser mode with `--server`.
- [x] Desktop falls back to a free port on conflict; server mode fails on port conflict.
- [x] Windows service installer with settings/location confirmation, service recovery actions and `-Force` support.
- [x] Linux systemd installer with hardening and automatic restart on failure.
- [x] Windows Event Viewer and Linux journald logging, plus optional 2 MiB `ImageAnonymizer.log` in the app folder.
- [x] Offline publish script for Windows, Linux and macOS targets, with `DEVELOPERS.md` bundled in release docs.
- [x] Python integration suites for smoke/routes/options, example-image inference and CLI batch conversion.
