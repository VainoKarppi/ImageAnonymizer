# Security updates and release operations

ImageAnonymizer ships its own .NET and ASP.NET Core runtimes. Installing a system runtime patch does not change an existing copy. A fixed release protects a computer only after the installed copy is replaced and restarted. Keep the operating system, desktop WebView and other system libraries patched separately.

## Choose a download

| File | Use | Contents |
| --- | --- | --- |
| `ImageAnonymizer-<rid>.zip` or `.tar.gz` | First install or repair | Application, bundled runtimes, web assets, notices, service scripts, default settings and both models |
| `ImageAnonymizer-<rid>-update.zip` or `.tar.gz` | Existing compatible installation | Same application and runtimes, without the model weights or settings files |
| `release.json` | Check what was published | Tag, source commit, SDK, .NET and ASP.NET Core versions |
| `ImageAnonymizer-<rid>.cdx.json` | Dependency inventory | CycloneDX inventory of NuGet packages and runtime packs from the build dependency file |
| `SHA256SUMS.txt` | Detect damaged downloads | Digests of the release archives and metadata |

Choose Windows ZIPs or Linux and macOS tarballs for x64 or ARM64. Both variants are self-contained. There is no separate runtime-dependent edition. The application executable, web assets and native dependencies must stay together.

The application makes no automatic update requests. The release system never searches for new AI models. Publishing uses only the files and hashes pinned in `src/models.json`. A builder with an empty cache may fetch those exact files. The packaged configuration has no model download URLs. Hash verification checks local integrity and compatibility.

## Download a verified update

For installations that include `release.json`, run the optional helper from a private, writable download directory. It requires Python 3.11 or newer and an authenticated GitHub CLI with attestation verification support. Use a standard user account.

```sh
python /path/to/ImageAnonymizer/deploy/download-update.py
```

The helper checks the latest stable release of `VainoKarppi/ImageAnonymizer`. It downloads only a newer update for the installed platform. It verifies the GitHub-hosted release workflow, source branch and commit, embedded version, platform and locally installed model hashes before saving the archive. It never executes the download, replaces files or stops a service. An existing output file is not overwritten.

For older installations or manual downloads, verify the archive before extraction. Run this with the actual archive filename and the commit SHA for the selected release tag.

```sh
gh attestation verify ImageAnonymizer-win-x64.zip \
  --repo VainoKarppi/ImageAnonymizer \
  --signer-workflow VainoKarppi/ImageAnonymizer/.github/workflows/release.yml \
  --source-ref refs/heads/main --source-digest <commit-sha> --deny-self-hosted-runners
```

Stop on any verification failure. Releases made before this workflow may lack attestations. A checksum downloaded from the same location alone does not establish who built the file. The attestation covers the archive, not an operating-system code signature on the executable.

## Install and recover

1. Back up the current installation and configuration to a restricted location. Keep certificates outside the application directory. Allow active jobs to finish. Restarting clears in-memory results.
2. Extract into a clean, separate directory. For a desktop or standalone server update, copy the installed `models/`, `settings.json` and `settings-local.json` into that directory. Preserve any custom certificate paths. Start the new copy after closing the old one.
3. For installed services, run the verified archive's installer from the separate directory. Windows uses elevated PowerShell with `./deploy/install-service.ps1` and the same `-InstallDir` if customized. Linux uses `sudo bash deploy/install-service.sh`. Update installers check existing weights before stopping the service. A missing or incompatible model requires a verified full archive. Review installation paths before elevating.
4. Check `/health`, process a known image, inspect the output and confirm the expected settings. Retire the previous copy after verification. If the upgrade fails, keep the service isolated while restoring a known safe backup. Do not silently roll back to a known vulnerable version.

## Repository setup

- Protect `main` with mandatory pull requests and the **Required checks** status. Require an up-to-date branch or use a merge queue. Prevent force pushes, restrict release tag creation and protect workflow changes. Keep default workflow permissions read-only.
- Enable the dependency graph, Dependabot alerts and security updates. Allow the pinned actions, GitHub-hosted runners and artifact attestations. Enable immutable releases where available. Do not grant the bot a branch protection bypass.
- After testing a pull request, set the Actions repository variable `ENABLE_RELEASES=true` to enable publishing on main pushes, daily checks and manual dispatch. The workflow needs no personal release token.
- For unattended eligible NuGet merges, first enable squash merging and GitHub auto-merge, enforce **Required checks**, then set `ENABLE_DEPENDABOT_AUTOMERGE=true`. Leave it unset for manual approval. Required human reviews still apply. GitHub may merge immediately if there are no required checks.
- Subscribe to failed workflow runs and Dependabot alerts. Monitor the daily run independently. GitHub can disable public repository schedules after 60 days without activity. Missing an expected run needs investigation.

## Automation policy

Dependabot checks NuGet at 04:17 and Actions at 04:47 Helsinki time daily. Routine NuGet versions have a seven-day cooldown, shortened to three days for patches. Security updates are separate from routine version cooldowns. Only verified Dependabot NuGet patch or minor changes confined to the project file are eligible for auto-merge. Major versions, Actions changes and other edits require review. The privileged workflow never checks out pull request code.

CI publishes six targets. Linux x64, Linux ARM64 and Windows x64 run the integration, example and CLI suites. Windows ARM64 and both macOS targets are cross-built on Linux. Linux x64 also checks browser ZIP compatibility and the release tooling. Builds audit direct and transitive NuGet packages. Missing advisory data and moderate, high or critical findings block publication. Low severity findings remain warnings.

At 05:37 UTC each day the Release workflow audits dependencies, even on an unchanged commit. When publishing is enabled, it checks Microsoft's supported .NET 11 channel. A changed commit, a newer SDK or a newer .NET or ASP.NET Core runtime triggers a release. This also covers merges that did not trigger a push workflow. The first release starts at v1.0.0. Subsequent tags increment the highest stable patch, including runtime-only rebuilds from the same commit. A legacy release without a manifest gets a one-time rebuild.

Each target checks the SDK and the build's included framework versions and runtime pack identities. The publishing job requires all full and update archives, inventories and release metadata, attests the files and checks the current main commit before publication. Build jobs have read-only repository access. Use **Actions → Release → Run workflow** on main to retry after resolving a failure. Inspect any unfinished draft before retrying.

## Limits and escalation

No tool can guarantee a fix exists. An unavailable feed, unsupported channel, unresolved transitive dependency, breaking major upgrade, failed check or incompatible model stops the affected path. Review alerts and update the parent package or framework manually if needed. The inventory covers resolved packages and runtime packs, not every statically linked native component. The scheduled job does not patch already installed clients. For unattended fleets, use device management to verify, stage, restart and health-check deployments in waves.

## References

- [Microsoft self-contained runtime servicing](https://learn.microsoft.com/en-us/dotnet/core/deploying/runtime-patch-selection)
- [Microsoft .NET 11 release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/11.0/releases.json)
- [NuGet vulnerability auditing](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages)
- [Dependabot configuration](https://docs.github.com/en/code-security/reference/supply-chain-security/dependabot-options-reference)
- [GitHub artifact verification](https://cli.github.com/manual/gh_attestation_verify)
- [Scheduled workflow inactivity](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/disable-and-enable-workflows)
