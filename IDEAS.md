# ImageAnonymizer roadmap and feature ideas

Open items are proposals. Checked items are implemented. **Partial** means the description identifies what already works and what remains. Proposed flags and routes are examples. See [README.md](README.md) for supported behaviour.

## Recommended order

Address the high-priority fixes below first. For new features, start with the ability to correct missed detections, then improve how users find and review them.

| Rank | Feature | Estimated effort | First useful outcome |
| --- | --- | --- | --- |
| 1 | Manual masking and detection overlay | Medium | Correct a missed face or plate before export |
| 2 | Multi-pass detection | Medium | Find smaller targets in large photographs |
| 3 | Detection caching | Medium | Change masks without repeating inference |
| 4 | Synchronized zoom, pan and detection navigation | Medium | Inspect each mask at full resolution |
| 5 | Independent mask methods and padding | Low | Blur faces and cover plates with solid masks |
| 6 | Memory-aware processing | Medium | Keep large batches within a host memory budget |
| 7 | Watched folders | Medium | Process incoming site photos automatically |
| 8 | Anonymous filenames | Low | Avoid exposing names through downloaded files |
| 9 | Batch gallery and selection | Medium | Review or reprocess selected images |
| 10 | QR code and barcode masking | Medium | Conceal readable equipment labels |
| 11 | Review approval and reports | Medium | Track which outputs a person checked |
| 12 | Benchmark and installation checks | Medium | Choose worker settings for the host |
| 13 | Clipboard export | Low | Paste a processed image directly into another app |

## Issues found during review

### High priority

- [ ] **Redact secrets in verbose logs.** `Program.cs` logs raw arguments and `StartupSettings.cs` logs override values. Test both forms of `--certificate-password` with a dummy secret.
- [ ] **Fix clean Linux service installs.** `deploy/install-service.sh` skips the bundled models directory. Copy missing models and test first startup offline with the published configuration, which has no download URLs.
- [ ] **Bound job memory.** `Jobs.cs` caps active jobs at 256, but completed PNGs remain in memory for 30 minutes by default. Budget queued uploads and retained results in bytes, limit items per job and reserve capacity atomically.
- [ ] **Protect existing files in CLI batches.** `BatchRunner.cs` writes directly to output paths. Check for collisions with all source files and existing outputs before starting. Require explicit permission to overwrite outputs.

### Correctness and maintenance

- [ ] **Apply the server thread setting.** In `Program.cs`, calculate and pass `intraOpThreads` to `ModelLoader.Load` before creating inference sessions. Check the logged value against the effective setting.
- [ ] **Report actual queue state.** In `Jobs.cs` and `ProcessingHub.cs`, mark an item as processing only after it acquires a worker. Test with one worker and several images.
- [ ] **Explain plate confidence.** `ImageProcessing.cs` converts a UI value of 50% to a model threshold of 0.05. Document the mapping and test it before changing the scale.
- [ ] **Verify service upgrades.** The Windows installer retains existing model files by name. Check them against the new manifest and replace mismatches with verified bundled copies. Test upgrades on both operating systems.
- [ ] **Refresh security documentation.** Update `SECURITY.md` for .NET 11, desktop `settings-local.json`, server `settings.json` and async result retention.

## Detection and masking

- [ ] **Manual region editor.** Draw rectangles or brush over missed targets, with undo and redo. Apply edits to the exported image at the correct coordinates after orientation and resizing.
- [ ] **Detection overlay.** Show boxes, target types and scores. Allow individual detections to be disabled and restored. Offer a separate review view for candidates just below the threshold.
- [ ] **Partial — zero-detection warning.** The workspace already uses warning styling when an enabled target returns zero. Identify the affected target explicitly and offer manual masking.
- [ ] **Independent controls.** Choose blur, pixelation or solid fill per target. Expose blur radius, pixel block size, fill colour and padding through the UI, API and settings. Current padding is 25% for faces and 15% for plates.
- [ ] **Presets and templates.** Save named privacy profiles and reusable mask regions for recurring layouts. Allow explicit exclusion zones and show them during review.
- [ ] **Additional detectors.** Evaluate QR codes and barcodes first, then local OCR for sensitive text, document and screen detection, and optional full-person masks.

### Multi-pass detection experiment

The plate model receives a 640 × 640 image. A distant plate may occupy only a few pixels after resizing. A trial processed each example once as a full image and again as four separate quadrants using the existing models.

| Example | Full image faces | Sum of quadrant faces | Full image plates | Sum of quadrant plates |
| --- | ---: | ---: | ---: | ---: |
| Crosswalk | 2 | 3 | 3 | 9 |
| Winter road | 0 | 0 | 3 | 8 |
| Crowd | 4 | 13 | 0 | 6 |
| City traffic | 0 | 0 | 6 | 15 |
| Multi-lane traffic | 0 | 1 | 5 | 10 |

These are raw detection counts. The trial had no labelled ground truth or cross-crop deduplication. The six plate candidates in the crowd image illustrate why higher counts alone cannot establish improved accuracy.

- [ ] **Fast.** Keep the current full-image pass as the baseline.
- [ ] **Balanced.** Add overlapping tiles for large images. Map boxes back to the original coordinates and suppress duplicates across passes separately for each target type.
- [ ] **Thorough.** Evaluate multiple scales and optional rotated passes for sideways targets after normal EXIF orientation correction.
- [ ] **Measure the trade-off.** Label small, distant and boundary-crossing targets. Compare recall, false positives, duplicate masks, processing time and peak memory on desktop and Raspberry Pi before choosing defaults.

## Review and export

- [ ] **Detailed comparison.** Synchronize zoom and pan across the divider. Add a 1:1 view and previous/next detection controls.
- [ ] **Partial — batch controls.** The picker already marks failures and shows an error for the selected item. Add thumbnails, append/remove, cancellation, retry, multi-select and per-image settings without discarding other results.
- [ ] **Review-required mode.** Track approval per output, invalidate it on reprocessing and prevent automatic downloads from bypassing review. Include review status in optional reports.
- [ ] **Real progress.** Replace simulated single-image progress with decode, detection, masking and encoding stages. Estimate batch time remaining from completed items.
- [ ] **Output details.** Show dimensions, bytes, size change and processing time. Copy the processed image to the clipboard or drag it into supported applications.
- [ ] **Anonymous filenames.** Offer sequential, random or custom names for single downloads, ZIP entries and CLI outputs. Avoid including original names in shared reports.
- [ ] **Formats.** Keep PNG as the default. Offer JPEG/WebP quality controls, HEIC/AVIF input or clear codec errors, and streaming or split archives for large batches.
- [ ] **Metadata cleaning.** Offer a metadata-only operation without loading models. Inspect and verify removal of GPS, EXIF, XMP and embedded thumbnails. Report categories without exposing sensitive values.

## Desktop and privacy

- [ ] **Partial — saved defaults.** Desktop users can save and reset targets, confidence, resolution, automation and language. Add masking method persistence and port editing with restart guidance.
- [ ] **Desktop integration.** Accept file paths through Open With, add file associations and tray controls. Make single-instance behaviour optional so the existing multi-window port fallback remains available.
- [ ] **Accessibility and languages.** Add dark mode, keyboard shortcuts, focus and screen-reader checks.
- [x] **Localized API documentation.** The API reference uses the same six languages as the editor.
- [ ] **Clear workspace.** Release previews, results and caches on demand or after inactivity. Keep server-side job deletion separate and explicit.
- [ ] **Processing location.** Show whether images go to a local or remote host. Add a strict offline setting for source installations. Published model configurations already disable downloads.
- [ ] **Private operation.** Omit filenames and identifying request details from logs. Document temporary multipart buffering and offer a bounded memory-only upload policy.

## Performance and resource use

- [ ] **Cache detection candidates.** Reuse results across mask and resolution changes. Reapply thresholds only when the cached candidate range supports them. Invalidate on image, model or detection-pass changes. Bound memory and isolate sessions.
- [ ] **Lazy loading and warm-up.** Load only required models for CLI operations and optionally warm up server models before accepting work.
- [ ] **Adaptive workers.** Account for decoded image dimensions, CPU limits and available RAM. Offer a low-memory mode that reduces concurrency and intermediate allocations.
- [ ] **Deduplicate batch inputs.** Reuse processing for identical images with matching options within one batch. Preserve separate filenames and review decisions.
- [ ] **GPU acceleration.** Evaluate optional DirectML, CUDA and CoreML providers with CPU fallback.

## CLI and automation

- [x] **Batch conversion.** `--input` and `--output` support files and top-level folders, progress and exit codes.
- [ ] **Folder automation.** Add `--recursive`, `--preserve-structure` and `--watch`. Wait for completed writes, exclude the output tree and report failures without stopping the watcher.
- [ ] **Safe reruns.** Add `--dry-run`, `--skip-existing`, `--overwrite` and `--resume`. Verify input and settings before reusing prior work.
- [ ] **Pipelines.** Support stdin/stdout through `--input - --output -`, send diagnostics to stderr and offer `--json` or `--report report.csv`.
- [ ] **Validation.** Add `--validate-config`, `--self-test` and optional minimum detection counts such as `--min-faces 1`. Counts alone cannot confirm complete masking.
- [ ] **Benchmark.** Use `--benchmark` to measure inference time, throughput and peak memory across worker counts using sample images.

## API and server

- [x] **Async jobs.** Submit through `POST /jobs`, poll `GET /jobs/{id}` and download individual PNG results.
- [ ] **Detection and editing.** Return boxes, scores, counts and coordinate conventions from `POST /detect`. Accept additional manual regions on `/blur`.
- [ ] **Input and output.** Consider `POST /validate` for image preflight and `POST /sanitize` for metadata cleaning. Add output format, quality and optional summary fields.
- [ ] **Job lifecycle.** Add `DELETE /jobs/{id}` for early removal and `/archive`, `/report` and `/events` under each job for ZIP downloads, reports and server-sent progress events.
- [ ] **Reliable integrations.** Add stable error codes, request IDs, `X-Processing-Time-Ms` and scoped `Idempotency-Key` support for retries.
- [ ] **Discovery and health.** Expose `/version` and `/capabilities`. Replace fixed `/health` booleans with model readiness, version, uptime and queue depth.
- [ ] **Access and policy.** Offer bearer authentication through `API_TOKEN`, warn on non-loopback binds without TLS or authentication and allow administrators to enforce targets, methods and thresholds.
- [ ] **Partial — concurrency.** `MaxParallelJobs` and an active-job cap exist. Add fair scheduling, per-client limits, HTTP 429 responses and maintenance mode that drains accepted work.

## Deployment and operations

- [x] **Service support.** Windows service and hardened systemd installers exist. See installation and upgrade issues above.
- [ ] **Separate writable data.** Add `--data-dir` for settings and models outside the installation directory, including ProgramData and per-user config locations.
- [ ] **Packaging.** Evaluate signed MSI/MSIX, DEB/RPM and notarized macOS app/DMG packages. Provide a headless Docker image with configuration and model volumes.
- [ ] **Observability.** Add `--log-file`, structured logs, levels, rotation and optional Prometheus `/metrics` for requests, detections, latency, queue depth and model state.
- [ ] **Partial — model management.** Model paths and checksum verification already exist. Show active versions, verification state and directory settings in the UI.
- [ ] **Reverse proxies.** Support a configurable base path and forwarded client address and protocol from explicitly trusted proxies.

## Development and CI

- [ ] **Partial — integration coverage.** CI exercises trimmed releases, CLI conversion, HTTPS, async jobs and example images. Run the existing `tests/zip.py` in CI and release checks. Add browser tests for language persistence, comparison, review and ZIP export.
- [ ] **NativeAOT feasibility.** Benchmark startup, memory and package size against the trimmed build. Check reflection and native dependencies before committing to a migration.

## Longer-term formats

- [ ] **Archives and multipage files.** Evaluate ZIP input with extraction limits, TIFF, multipage TIFF and PDFs. Require review of every page.
- [ ] **Moving images.** Evaluate animated GIF/WebP, then optional video, camera and surveillance streams. Track targets between frames and measure missed frames and mask flicker. Keep video dependencies optional.
