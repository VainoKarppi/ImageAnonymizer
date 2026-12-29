# Security

Use the latest release and keep ASP.NET Core 10 patched. To report a vulnerability, use GitHub private vulnerability reporting if it’s enabled. Don’t attach real personal images.

Desktop and server modes both use the address in `settings.json`, which defaults to localhost. A LAN or wildcard address exposes the API even when starting the desktop window. For remote access, put it behind HTTPS, authentication, rate limiting and upload limits. Detection isn’t perfect—check results before sharing, and use solid masks for sensitive images. The app doesn’t intentionally retain images, but ASP.NET Core may create temporary multipart files.
