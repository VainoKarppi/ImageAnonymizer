# Security

Use the latest release and current ASP.NET Core 10 security patches. Report vulnerabilities privately using GitHub private vulnerability reporting if enabled by the repository owner. Do not include real personal images in reports.

The default listener is loopback only. Do not expose directly to the internet: configure HTTPS, authentication, rate limiting and upload limits at a reverse proxy. Detection is not guaranteed; manually review output before sharing. Solid masks are preferred for sensitive content. No image retention is intended by the application, but temporary multipart files may be created by ASP.NET Core.
