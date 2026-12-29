<#
.SYNOPSIS
    Builds offline desktop releases with the models bundled inside.

.DESCRIPTION
    Publishes the app as a self-contained, single-file offline bundle into
    dist/<rid>. The release contains one executable, both ONNX models in a
    models/ folder, a checksum-verified models.json that never downloads, and a
    default settings.json so it runs without the setup wizard.

    Launch modes of the published executable:
      (no arguments)  open the native desktop window
      --web           start the server and open the default browser
      --server        start the server only (also implied by --skip)
      --skip          skip the first-run settings wizard

.PARAMETER Runtime
    Runtime identifiers to build. Defaults to all supported targets.

.PARAMETER Version
    Application version written into the build, in x.y.z format.

.PARAMETER Address
    Server address written to the default settings.json (default 127.0.0.1).

.PARAMETER Port
    Server port written to the default settings.json (default 5088).

.EXAMPLE
    ./Publish.App.ps1 -Runtime win-x64
    Build an offline Windows x64 desktop release into dist/win-x64.
#>
param(
    [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
    [string[]]$Runtime = @('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64'),

    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '1.0.0',

    [string]$Address = '127.0.0.1',

    [ValidateRange(1, 65535)]
    [int]$Port = 5088
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$project = Join-Path $root 'ImageAnonymizer.csproj'
. (Join-Path $root 'Publish.Common.ps1')

foreach ($rid in $Runtime) {
    Write-Host "Publishing desktop app for $rid..."

    $output = Join-Path $root "dist/$rid"
    $stage = Join-Path $root "dist/$rid.staging"
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }

    dotnet publish $project `
        -c Release `
        -r $rid `
        --self-contained true `
        -p:Version=$Version `
        -p:NuGetAudit=true `
        -p:NuGetAuditMode=all `
        '-p:WarningsAsErrors=NU1903%3BNU1904' `
        -p:UseAppHost=true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:PublishTrimmed=false `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $stage

    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $rid" }

    Remove-UnusedPublishFiles -Stage $stage
    Copy-ReleaseDocs -Root $root -Stage $stage
    Copy-PackageLicenses -Root $root -Stage $stage

    # Reuse models from a previous release or an existing Publish.ps1 output before downloading.
    Copy-BundledModels -Root $root -Stage $stage -SearchDirectories @(
        $output, (Join-Path $output 'models'),
        (Join-Path $root "publish/$rid"), (Join-Path $root "publish/$rid/models"))
    Write-BundledModelsConfig -Root $root -Stage $stage

    $previousSettings = Join-Path $output 'settings.json'
    if (Test-Path -LiteralPath $previousSettings) {
        Copy-Item -LiteralPath $previousSettings -Destination (Join-Path $stage 'settings.json') -Force
    } else {
        Write-DefaultSettings -Path (Join-Path $stage 'settings.json') -Address $Address -Port $Port
    }

    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
    Move-Item -LiteralPath $stage -Destination $output

    Write-Host "Published $rid to $output"
}
