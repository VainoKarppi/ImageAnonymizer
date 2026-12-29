# Feature ideas

Ideas for ImageAnonymizer, split between the image tool and the host/deployment layer.
None of these are committed work; they are candidates for prioritisation.

## Safety-critical tool features

- [ ] **Manual masking / region editor** — let users draw rectangles or brush over missed faces/plates in the preview. Detectors can miss targets; this is the biggest safety gap.
- [ ] **Detection preview overlay** — show detected boxes and scores before masking, with per-box enable/disable for auditing.
- [ ] **Configurable mask strength** — expose blur radius, pixelate block size and solid-mask colour through the UI, API and `settings.json`.
- [ ] **No-detection warning** — when faces/plates are enabled but zero boxes are found, warn prominently and offer a manual-mask path.
- [ ] **Privacy presets** — named profiles such as “Sensitive (solid, faces+plates)” and “Internal (blur)”.

## Image workflow and desktop UX

- [ ] **JPEG/WebP output** — optional format and quality parameters for smaller batch results; keep lossless PNG default.
- [ ] **HEIC/AVIF input** — common on phones and company devices; add decoder support or a clear unsupported-codec message.
- [ ] **Batch controls** — cancel, per-item retry and per-item error details in addition to the existing batch preview and client-side ZIP.
- [ ] **Single-instance desktop app** — second launch focuses the existing window instead of starting another server; add tray support and file association.
- [ ] **In-app desktop settings** — edit defaults (language, port, mask defaults) without opening `settings.json` by hand.
- [ ] **Dark mode, keyboard shortcuts and accessibility pass**.
- [ ] **Localize `/docs` and API documentation** — the UI supports en/fi/de/fr/sv but the documentation pages are English-only.

## API and integration

- [ ] **`/detect` endpoint** — return JSON boxes, scores and counts without masking; also enables the UI detection overlay and client integrations.
- [ ] **Custom mask regions in API** — allow callers to add manual boxes to `/blur`.
- [ ] **Optional `API_TOKEN`** — opt-in bearer token for `--server`; keep localhost/desktop open and warn when bound non-loopback without TLS/token.
- [ ] **Async job API** — `POST /jobs` + `GET /jobs/{id}` for large images and batches so slow CPU inference does not hit HTTP timeouts.
- [ ] **Machine-readable error codes** — e.g. `invalid_image`, `too_large`, plus request IDs.
- [ ] **Output options in API** — format/quality parameters and optional summary metadata.
- [ ] **Richer `/health`** — model files/versions, loaded state, queue depth and uptime instead of fixed booleans.

## Host layer and deployment

- [ ] **Separate data/config directory** — move `settings.json` and models to `%ProgramData%` / `~/.config` (with `--data-dir`) so installs under Program Files work.
- [ ] **Installers and signing** — MSI/MSIX, `.deb`/`.rpm`, macOS `.app`/DMG; Windows code signing and macOS notarization for company machines.
- [x] **Windows service support** — mirror `deploy/install-service.sh`; harden the systemd unit as well.
- [ ] **Docker image** — headless `--server` container with volumes for config and models.
- [ ] **Logging options** — `--log-file`, structured JSON logs, log levels and rotation (currently console debug only).
- [ ] **Concurrency and rate limits** — configurable workers/queue, per-client limits and `429`/`503` backpressure. Inference is currently serialised by one semaphore.
- [ ] **Metrics** — optional Prometheus `/metrics` for requests, detections, timing, queue depth and model status.
- [ ] **Optional GPU execution providers** — DirectML/CUDA/CoreML with CPU fallback for faster inference on large images.
- [ ] **Model management** — status/version UI, checksum verification visibility and model-directory override.
- [ ] **Reverse-proxy support** — `X-Forwarded-For/Proto`, optional base path and proxy trust settings.

## Developer and CI

- [x] **CLI batch mode** — `ImageAnonymizer --input images/ --output masked/` with exit codes for automation.
- [ ] **Expanded end-to-end tests** — CLI options, languages, ZIP export, HTTPS and trimmed release builds.
- [ ] **NativeAOT experiment** — only if startup/memory matters; remaining reflection is the main blocker (JSON is already source-generated for trimming).

## Top five recommendations

1. Manual masking / region editor — safety win.
2. `/detect` endpoint and detection overlay — integration and UX value.
3. Configurable mask strength plus JPEG/WebP output — everyday usability.
4. Separate data directory and signed Windows/macOS packaging — company deployment.
5. Optional `API_TOKEN` plus non-loopback warnings — cheap security improvement for `--server`.
