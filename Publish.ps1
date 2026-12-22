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
    [string]$Version = '1.0.0'
)

$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$project = Join-Path $root 'ImageAnonymizer.csproj'
$docsToCopy = @('README.md', 'THIRD-PARTY.md', 'SECURITY.md', 'LICENSE', 'licenses', 'deploy')
$userFilesToKeep = @('settings.json', 'models')

function Copy-ReleaseDocs {
    param([string]$Stage)

    foreach ($name in $docsToCopy) {
        Copy-Item -LiteralPath (Join-Path $root $name) -Destination $Stage -Recurse -Force
    }
}

function Copy-PackageLicenses {
    param([string]$Stage)

    # Collect license and notice files from the packages in the restored dependency graph.
    $assets = Get-Content (Join-Path $root 'obj/project.assets.json') -Raw | ConvertFrom-Json

    foreach ($library in $assets.libraries.PSObject.Properties) {
        if ($library.Value.type -ne 'package') { continue }

        foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
            $packagePath = Join-Path $folder $library.Value.path
            if (!(Test-Path -LiteralPath $packagePath)) { continue }

            $destination = Join-Path $Stage ('licenses/nuget/' + $library.Name)

            Get-ChildItem -LiteralPath $packagePath -Recurse -File |
                Where-Object { $_.Name -match '(?i)license|notice|copyright|\.nuspec$' } |
                ForEach-Object {
                    $relative = $_.FullName.Substring($packagePath.Length).TrimStart([char[]]@('/', '\'))
                    $target = Join-Path $destination $relative
                    New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
                    Copy-Item -LiteralPath $_.FullName -Destination $target -Force
                }

            break
        }
    }
}

function Copy-UserFiles {
    param([string]$Stage, [string]$ExistingOutput)

    # Keep deployment settings and downloaded models from a previous publish.
    foreach ($name in $userFilesToKeep) {
        $existing = Join-Path $ExistingOutput $name
        if (Test-Path -LiteralPath $existing) {
            Copy-Item -LiteralPath $existing -Destination $Stage -Recurse -Force
        }
    }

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
        -o $stage

    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $rid" }

    Copy-ReleaseDocs -Stage $stage
    Copy-PackageLicenses -Stage $stage
    Copy-UserFiles -Stage $stage -ExistingOutput $output

    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
    Move-Item -LiteralPath $stage -Destination $output

    Write-Host "Published $rid (self-contained: $selfContainedValue) to $output"
}
