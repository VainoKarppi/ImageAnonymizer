# ImageAnonymizer ideas

Open items only.

## Detection and masking

- [ ] **Detection overlay and review candidates.** Show boxes, target types and scores; allow toggling detections and reviewing low-confidence candidates.
- [ ] **Multi-pass detection.** Find smaller faces and plates in large images with tiled passes, coordinate mapping and cross-pass deduplication.
- [ ] **Detection caching.** Reuse inference results when changing masking method, resolution or confidence.
- [ ] **Post-mask verification pass.** Re-run detection after masking and warn if any target is still detected.
- [ ] **Detection sanity warnings.** Warn when counts look implausible or when enabled targets find zero results.
- [ ] **QR code and barcode masking.** Detect and conceal equipment labels, links and identifiers.
- [ ] **Sensitive text and OCR masking.** Find and mask names, IDs and addresses in documents and screenshots.
- [ ] **Full-person masking.** Offer optional body silhouettes for images where faces and plates are not enough.
- [ ] **Regional plate presets.** Provide country-specific plate confidence and sizing presets.
- [ ] **Model manager UI.** Show active model versions, checksum state, fallbacks and model folder settings.

## Mask editing

- [ ] **Independent mask methods and padding.** Choose blur, pixelation or solid per target, with configurable blur strength, pixel size and padding.
- [ ] **Freehand brush masking.** Paint irregular masks with adjustable brush size and soft edges.
- [ ] **Lasso and polygon masks.** Draw multi-point masks for objects that do not fit rectangles or circles.
- [ ] **Duplicate and copy/paste masks.** Reuse a mask across images or duplicate it quickly within one image.
- [ ] **Mask snapping and alignment guides.** Snap masks to edges, centers and other masks for tidy layouts.
- [ ] **Mask lock and hide toggles.** Temporarily hide or lock masks while editing others.
- [ ] **Fill colour and blur presets.** Offer a fill colour picker and named blur/pixelation strength presets.
- [ ] **Named privacy profiles.** Save reusable target, method, resolution and padding combinations.
- [ ] **Exclusion zones.** Define regions that must never be masked, visible during review.
- [ ] **Save editable mask project.** Persist masks and settings separately from the flattened output for later editing.

## Formats and privacy

- [ ] **Metadata inspection and cleaning.** Verify/remove GPS, EXIF, XMP and embedded thumbnails; add a metadata-only mode.
- [ ] **Anonymous filenames.** Sequential, random or custom names for single downloads, ZIP entries and CLI outputs.
- [ ] **HEIC input.** Support iPhone photos alongside JPEG, PNG, WebP, BMP, AVIF, TIFF and PDF.
- [ ] **Animated GIF and WebP support.** Mask every frame consistently or reject animations clearly.
- [ ] **Multi-page TIFF support.** Review and mask each page with a page picker.
- [ ] **Multi-page PDF review.** Render or extract all pages instead of only the largest embedded image.
- [ ] **Video input support.** Process short clips with frame sampling and target tracking, optional dependency.
- [ ] **Output quality controls.** Adjustable JPEG/WebP quality and lossless WebP toggle.
- [ ] **Filename templates.** Configurable output naming patterns for downloads and CLI.
- [ ] **Strict offline mode.** Fail clearly if any model download or remote request would occur.
- [ ] **Memory-only upload policy.** Avoid temporary multipart files for sensitive images where possible.

## Review and workflow

- [ ] **Synchronized zoom, pan and detection navigation.** Add 1:1 review and previous/next detection controls across the comparison.
- [ ] **Clear workspace and cache controls.** Release previews, results and temporary files on demand or after inactivity.
- [ ] **Recent files and sessions.** Reopen previous images, batches and mask projects.
- [ ] **Onboarding and sample images.** Short first-run guide with a safe example workflow.

## Batch processing

- [ ] **Batch gallery with thumbnails.** Browse, multi-select, remove, retry, cancel and reprocess individual images.
- [ ] **Per-image batch settings.** Override targets, method or confidence for selected images without resetting the batch.
- [ ] **Append images to a batch.** Add more files without discarding existing results.
- [ ] **Batch deduplication.** Reuse work for identical files with the same settings while keeping filenames separate.
- [ ] **Cancellation and retry controls.** Stop long batches cleanly and retry only failed items.
- [ ] **Watch folder mode.** Process new arrivals automatically with write-completion checks and output exclusion.

## CLI and automation

- [ ] **Protect existing files in CLI batches.** Reject input/output collisions and refuse overwrites unless explicitly allowed.
- [ ] **Recursive folder scanning.** Add `--recursive --preserve-structure` for nested input folders.
- [ ] **Safe CLI reruns.** Add `--dry-run`, `--skip-existing`, `--overwrite` and `--resume`.
- [ ] **CLI reports and pipelines.** Add `--json`/CSV reports and stdin/stdout support.
- [ ] **Batch benchmark and self-test.** Measure throughput, latency and peak memory and validate settings.

## Desktop and UI

- [ ] **Desktop integration and signing.** File associations/Open With, optional single-instance behavior and a signed installer.
- [ ] **Drag processed image to other apps.** Support native drag-out and clipboard paste on all desktops.
- [ ] **Dark mode and visual themes.** Add dark/system themes and higher-contrast styles.
- [ ] **Customisable keyboard shortcuts.** Configure shortcuts for export, edit, navigation and copy.
- [ ] **Accessibility audit.** Screen-reader labels, focus order and keyboard-only masking flows.
- [ ] **More UI languages.** Add languages such as Spanish and Polish, and localize API docs.
- [ ] **In-app diagnostics.** Show version, model status, effective settings, ports and log file location.
- [ ] **Settings validation in UI.** Show clear errors for invalid `settings.json` values with suggested fixes.
- [ ] **Import and export settings.** Share configuration files and validate them before applying.

## Performance and reliability

- [ ] **Apply the server thread setting.** Pass the computed `intraOpThreads` to `ModelLoader.Load` and verify it in logs.
- [ ] **GPU acceleration.** Evaluate optional DirectML, CUDA and CoreML providers with CPU fallback.
- [ ] **Memory-aware processing.** Bound preview/result memory, release workspace on demand and adapt workers to available RAM.
- [ ] **Bound async job memory.** Limit retained result bytes and queued uploads for server/API use.
- [ ] **Fix clean Linux service installs.** Copy bundled models and verify offline first startup.
