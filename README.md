# ImageAnonymizer
C# / .NET 10 web application and API. CPU inference with ONNX Runtime. No Python required.

## Publish
Install .NET 10 SDK and PowerShell. Run `./Publish.ps1` to publish framework-dependent folders for Windows, Linux and macOS (x64 and ARM64). Or `./Publish.ps1 -Runtime linux-arm64` for Raspberry Pi 5. Use `./Publish.ps1 -SelfContained` to bundle the runtime instead. Framework-dependent deployments require the ASP.NET Core Runtime 10 on the target machine and normally use installed runtime patch updates after restart. Self-contained deployments require republishing to update the bundled runtime. Copy the entire publish folder, not just the executable. Publishing replaces the previous output folder, preserving settings.json and models/; keep other custom files elsewhere. Native runtime support must be verified for each target.

## Run
Windows: `ImageAnonymizer.exe` or `ImageAnonymizer.exe --skip`.
Linux: `chmod +x ImageAnonymizer` then `./ImageAnonymizer` or `./ImageAnonymizer --skip`.
First launch asks for settings; Enter accepts defaults. `--skip` creates default settings.json if missing. Edit settings.json and restart to change settings. Models download automatically on first launch (internet required); subsequent launches use local files. Linux may require system libraries such as libstdc++ and libgomp.

Open http://localhost:5088/ for the UI, /docs for API usage, /swagger for interactive Swagger. The web/index.html file also contains offline documentation. Default bind is loopback; use 0.0.0.0 only on a trusted network or behind authentication. No authentication is included.

## API
`curl -F "file=@photo.jpg" "http://localhost:5088/blur?faces=true&plates=true&max_resolution=1440" -o result.png`

Modes: blur, pixelate, solid. API defaults to faces only for compatibility; UI defaults to both. Optional confidence (0.1–1) and plate_confidence (0.01–1, default 0.5), max_resolution (0–8192; 0 preserves size). Output PNG with detection counts and dimensions in headers. Input JPEG, PNG, WebP; 24 megapixel limit. Resolution preserves aspect ratio within a rotated 16:9 bounding box.

## Licensing and limitations
YuNet and SkiaSharp: MIT. RT-DETRv2 plate model: Apache-2.0. Review licenses before distribution or commercial use. Models can miss faces and plates; review output before publishing. Solid masking is preferable for sensitive data. This port has not been compiled or inference-tested in the creation environment.

## GitHub setup (once)

Before enabling releases, complete the licensing checklist in [THIRD-PARTY.md](THIRD-PARTY.md). Original code is MIT licensed; the replacement plate model is Apache-2.0. Create a public repository with default branch `main`, push this directory, and enable Actions. Under Settings > General enable squash merging and auto-merge. Under Settings > Branches (or Rulesets), protect main, require pull requests and the CI check `Required checks`, and do not allow bypasses for automation. Do not require human approval if you want unattended Dependabot merges. Enable Dependabot security updates and private vulnerability reporting. Run CI first; only after the required check is configured, create repository Actions variable `ENABLE_DEPENDABOT_AUTOMERGE` with value `true`. Existing Dependabot PRs may need reopening to trigger the workflow. The auto-merge workflow relies on this protection and must not be used without it.

After reviewing licensing and CI results, create repository Actions variable `ENABLE_RELEASES` with value `true`, then manually run Release once. Release workflow publishes on main changes, manual dispatch and a six-hour reconciliation schedule (covers token-triggered merges). It starts at v1.0.0 and increments patch versions; manual higher semantic version tags on main can establish a new baseline. It tests the exact packaged commit on Linux x64/ARM64, Windows x64 and macOS ARM64, and cross-publishes Windows ARM64 and macOS x64. These latter two are not runtime-tested. GitHub-hosted runner availability and repository settings may vary. Releases include checksums and framework-dependent ZIP (Windows) or tar.gz (Unix) packages. Python is only used for CI tests, not deployment.

## Linux service installation

Install ASP.NET Core Runtime 10 using Microsoft's supported instructions for your distribution and architecture. Extract the Linux release and run `sudo bash deploy/install-service.sh`. The service starts at boot, defaults to loopback, and uses `/opt/imageanonymizer/settings.json`. Edit that file and run `sudo systemctl restart imageanonymizer`. Logs: `journalctl -u imageanonymizer -f`. For updates, extract a new release into a separate directory and rerun the installer; settings and models are retained. Back up the installation before updating. This installer does not automatically download releases or install system runtimes.

## Test locally

`./Publish.ps1 -Runtime linux-arm64` (choose your own RID), then `python tests/smoke.py publish/linux-arm64`. The test uses real model inference on a synthetic blank image and checks startup, routes, independent detection, PNG dimensions and invalid options. It does not measure detection accuracy or verify positive detections. Add licensed positive face and plate fixtures before relying on unattended releases for sensitive production workloads.

## License

Original ImageAnonymizer code is [MIT licensed](LICENSE), including commercial use. Third-party components retain their own terms; see [THIRD-PARTY.md](THIRD-PARTY.md) and `licenses/`. The direct dependencies and models use permissive licenses. Preserve notices and verify transitive/native terms.

## Upgrade from the previous detector
Set `PlateConfidence` to `0.5` in existing settings.json; remove the obsolete `models/license-plate-finetune-v1n.onnx` if no longer needed. The new model downloads automatically (~81 MB). Plate confidence is independent of face confidence. Raspberry Pi performance and positive detection accuracy require testing.
