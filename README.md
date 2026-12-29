# ImageAnonymizer

Blur faces and license plates in photos — fast, offline and private. All processing happens on your own computer; images are never uploaded to the internet.

[![Release](https://github.com/VainoKarppi/ImageAnonymizer/actions/workflows/release.yml/badge.svg?branch=main)](https://github.com/VainoKarppi/ImageAnonymizer/actions/workflows/release.yml)

Works on Windows, Linux and macOS.

See [FEATURES.md](FEATURES.md) for the complete list of implemented features.

## Download and run

1. Download the **full archive** (without `-update`) from the latest release for your computer from [releases/latest](https://github.com/VainoKarppi/ImageAnonymizer/releases/latest) and extract it.
2. Start the app:
   - **Windows:** double-click `ImageAnonymizer.exe`.
   - **Linux / macOS:** open a terminal in the folder and run `./ImageAnonymizer` (run `chmod +x ImageAnonymizer` first if needed).
3. A window opens with the image tool. Full archives include the .NET runtime and both detection models. No first-run internet connection is needed.

Prefer a browser? Run `ImageAnonymizer --server` and open <http://localhost:5088/>.

## Security updates

Install new releases to receive bundled .NET and ASP.NET Core fixes. Existing installations can reuse their models with the smaller `-update` archive. The app stays offline. An optional [verified download helper and upgrade guide](SECURITY-UPDATES.md) covers desktop and service updates.

## Mask your photos

1. **Add images** — drop files onto the window, click to choose them, or paste from the clipboard. JPEG, PNG, WebP, BMP, AVIF, TIFF and PDF are supported (PDF uses the largest embedded image; AVIF is decoded in the app’s browser view).
2. **Pick what to hide** — faces and/or license plates, and choose **blur**, **pixelate** or **solid**.
3. **Compare** — drag the vertical divider to compare the original with the result.
4. **Touch up** — click **Edit**, pick a rectangle or circle and a masking method, then drag over anything detection missed. Automatic face and plate masks can be moved, resized or removed too. Drag an existing mask to move it, drag its corners to resize it, or hover over it and click the trash button (or press Delete) to remove it. **Undo** / **Redo** (Ctrl+Z / Ctrl+Y) step through your edits.
5. **Download** — save the masked image (PNG by default), or all results as a ZIP.

**Always check the result before sharing.** Detection is not perfect, and a solid mask is the safest choice for sensitive images.

## Batch convert from the command line

Mask a whole folder without opening the window:

```sh
ImageAnonymizer --input photo.jpg --output masked.png
ImageAnonymizer --input photos/ --output masked/
```

`--input` and `--output` paths can be absolute or relative to the current working directory. Add options such as `--mode solid`, `--faces false` or `--plates true` to control the result. Run `ImageAnonymizer --help` for all options.

## Use the API

```sh
curl -F "file=@photo.jpg" "http://localhost:5088/blur?plates=true" -o result.png
```

Start the app with `--server` and open <http://localhost:5088/docs> for the full API reference. The editor and API documentation share the same language selector (English, Finnish, German, French, Swedish and Spanish).

## Settings

Default settings live in `settings.json` next to the app. In the desktop window you can change them and click **Save as default**; restart the server after editing the file.

Set `EnableOutputFormatSelection` to `true` to show an **Output format** selector in **Mask settings** (PNG, JPEG or WebP) and allow the `output_format` API option. When it is off, output stays in the configured `OutputFormat` (PNG by default) and per-request overrides are ignored.

**Keep it safe:** the app is open to anyone who can reach it and has no login. Leave it on localhost for personal use. See [SECURITY.md](SECURITY.md) before exposing it to a network.

## Developers

Building, publishing, testing, configuration, services and the full API are documented in [DEVELOPERS.md](DEVELOPERS.md).

## License

Original code is MIT licensed. Third-party components have their own terms; see [THIRD-PARTY.md](THIRD-PARTY.md) and [licenses/](licenses/).
