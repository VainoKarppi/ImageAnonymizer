<#
.SYNOPSIS
    Builds ImageAnonymizer release folders.

.DESCRIPTION
    Publishes the app for one or more runtime identifiers into publish/<rid>.
    Existing settings.json and downloaded model files in a published folder are
    kept between runs; everything else is replaced.

.PARAMETER Runtime
    Runtime identifiers to build. Defaults to all supported targets.

.PARAMETER SelfContained
    Include the .NET runtime in the release instead of requiring it on the target machine.

.PARAMETER Version
    Application version written into the build, in x.y.z format.

.PARAMETER IncludeModels
    Bundle the checksum-verified models into each release so it runs offline.
    Models are read from models/, a previous publish or downloaded on demand.

.EXAMPLE
    ./Publish.ps1
    Build framework-dependent releases for every target.

.EXAMPLE
    ./Publish.ps1 -Runtime linux-arm64 -SelfContained
    Build a self-contained Linux ARM64 release.
#>
param(
    [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64')]
    [string[]]$Runtime = @('win-x64', 'win-arm64', 'linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64'),

    [switch]$SelfContained,

    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '1.0.0',

    [switch]$IncludeModels
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$project = Join-Path $root 'ImageAnonymizer.csproj'
$userFilesToKeep = @('settings.json', 'models')
. (Join-Path $root 'Publish.Common.ps1')

function Copy-UserFiles {
    param([string]$Stage, [string]$ExistingOutput, [switch]$SkipModels)

    # Keep deployment settings and downloaded models from a previous publish.
    foreach ($name in $userFilesToKeep) {
        if ($SkipModels -and $name -eq 'models') { continue }
        $existing = Join-Path $ExistingOutput $name
        if (Test-Path -LiteralPath $existing) {
            Copy-Item -LiteralPath $existing -Destination $Stage -Recurse -Force
        }
    }

    if ($SkipModels) { return }

    # Keep model files stored in the directory configured by the previous models.json.
    $existingConfig = Join-Path $ExistingOutput 'models.json'
    if (!(Test-Path -LiteralPath $existingConfig)) { return }

    try {
        $config = Get-Content -LiteralPath $existingConfig -Raw | ConvertFrom-Json
        $relative = if ($config.path) { $config.path } else { './' }
        if ([System.IO.Path]::IsPathRooted($relative)) { return }

        $sourceDir = Join-Path $ExistingOutput $relative
        $targetDir = Join-Path $Stage $relative
        foreach ($model in @($config.face) + @($config.plate)) {
            if (!$model -or !$model.file) { continue }
            $source = Join-Path $sourceDir $model.file
            if (Test-Path -LiteralPath $source) {
                New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
                Copy-Item -LiteralPath $source -Destination $targetDir -Force
            }
        }
    } catch {
        Write-Warning "Could not preserve configured models: $($_.Exception.Message)"
    }
}

$selfContainedValue = if ($SelfContained) { 'true' } else { 'false' }

foreach ($rid in $Runtime) {
    Write-Host "Publishing $rid..."

    $output = Join-Path $root "publish/$rid"
    # Build into a fresh staging folder so leftover runtime files cannot survive
    # a switch between self-contained and framework-dependent builds.
    $stage = Join-Path $root "publish/$rid.staging"
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }

    dotnet publish $project `
        -c Release `
        -r $rid `
        --self-contained $selfContainedValue `
        -p:Version=$Version `
        -p:NuGetAudit=true `
        -p:NuGetAuditMode=all `
        '-p:WarningsAsErrors=NU1903%3BNU1904' `
        -p:UseAppHost=true `
        -p:PublishSingleFile=false `
        -p:PublishTrimmed=false `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $stage

    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $rid" }

    Remove-UnusedPublishFiles -Stage $stage
    Copy-ReleaseDocs -Root $root -Stage $stage
    Copy-PackageLicenses -Root $root -Stage $stage
    Copy-UserFiles -Stage $stage -ExistingOutput $output -SkipModels:$IncludeModels

    if ($IncludeModels) {
        Copy-BundledModels -Root $root -Stage $stage -SearchDirectories @(
            $output, (Join-Path $output 'models'),
            (Join-Path $root "dist/$rid"), (Join-Path $root "dist/$rid/models"))
        Write-BundledModelsConfig -Root $root -Stage $stage
    }

    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
    Move-Item -LiteralPath $stage -Destination $output

    Write-Host "Published $rid (self-contained: $selfContainedValue) to $output"
}
