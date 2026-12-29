# Security

Install the latest verified release to patch the bundled .NET and ASP.NET Core runtimes. See [Security updates](SECURITY-UPDATES.md). To report a vulnerability, use GitHub private vulnerability reporting if it’s enabled. Don’t attach real personal images.

Desktop mode uses `settings-local.json` and server mode uses `settings.json`. Both default to localhost. A LAN or wildcard bind exposes the API to the network. For remote access, use a reverse proxy with HTTPS, authentication, rate limiting and upload limits. Protect configuration files and logs from other users.

Review results before sharing and prefer solid masks for sensitive information. Multipart uploads may use temporary disk files. Async jobs retain results in memory for 30 minutes by default.
