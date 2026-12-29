<#
.SYNOPSIS
    Builds offline desktop releases with the models bundled inside.

.DESCRIPTION
    Publishes the app as a self-contained, single-file offline bundle into
    dist/<rid>. The release contains one executable, both ONNX models in a
    models/ folder, a checksum-verified models.json that never downloads, and a
    default settings.json.

    Launch modes of the published executable:
      (no arguments)  open the local desktop window
      --server        configure and serve the web interface and API from the console

.PARAMETER Runtime
    Runtime identifiers to build. Defaults to all supported targets.

.PARAMETER Version
    Application version written into the build, in x.y.z format.

.PARAMETER Address
    Server address written to the default settings.json (default 127.0.0.1).

.PARAMETER Port
    Server port written to the default settings.json (default 5088).

.EXAMPLE
    ./scripts/Publish.App.ps1 -Runtime win-x64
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

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectRoot = Join-Path $repoRoot 'src'
$project = Join-Path $projectRoot 'ImageAnonymizer.csproj'
function Copy-ReleaseDocs {
    param([string]$Root, [string]$Stage)

    $docsDirectory = Join-Path $Stage 'docs'
    $licensesDirectory = Join-Path $Stage 'licenses'
    New-Item -ItemType Directory -Force -Path $docsDirectory, $licensesDirectory | Out-Null

    foreach ($name in @('README.md', 'DEVELOPERS.md', 'THIRD-PARTY.md', 'SECURITY.md', 'SECURITY-UPDATES.md')) {
        Copy-Item -LiteralPath (Join-Path $Root $name) -Destination $docsDirectory -Force
    }

    Copy-Item -LiteralPath (Join-Path $Root 'LICENSE') -Destination (Join-Path $licensesDirectory 'LICENSE') -Force
    Copy-Item -LiteralPath (Join-Path $Root 'licenses') -Destination $Stage -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $Root 'deploy') -Destination $Stage -Recurse -Force
}

function Copy-PackageLicenses {
    param([string]$Root, [string]$Stage)

    # Collect license and notice files from the packages in the restored dependency graph.
    $assets = Get-Content (Join-Path $Root 'obj/project.assets.json') -Raw | ConvertFrom-Json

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

function Get-VerifiedModelFiles {
    param(
        [string]$Root,
        [string]$CacheRoot = $Root,
        [string[]]$SearchDirectories = @()
    )

    $config = Get-Content -LiteralPath (Join-Path $Root 'models.json') -Raw | ConvertFrom-Json
    $cache = Join-Path $CacheRoot 'models'
    New-Item -ItemType Directory -Force -Path $cache | Out-Null

    $results = @()
    foreach ($model in @($config.face) + @($config.plate)) {
        if (!$model -or !$model.file) { continue }

        if (!$model.sha256) {
            throw "models.json must pin sha256 for $($model.file) to bundle models."
        }

        $destination = Join-Path $cache $model.file

        if (!(Test-Path -LiteralPath $destination)) {
            $source = $null
            foreach ($directory in $SearchDirectories) {
                $candidate = Join-Path $directory $model.file
                if (Test-Path -LiteralPath $candidate) { $source = $candidate; break }
            }

            if ($source) {
                Copy-Item -LiteralPath $source -Destination $destination -Force
            } else {
                if (!$model.url) {
                    throw "Model $($model.file) was not found locally and has no download URL."
                }

                Write-Host "Downloading $($model.file)..."
                $temporary = "$destination.tmp"
                try {
                    Invoke-WebRequest -Uri $model.url -OutFile $temporary -UseBasicParsing
                    Move-Item -LiteralPath $temporary -Destination $destination -Force
                } finally {
                    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
                }
            }
        }

        $hash = (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash
        if ($hash -ne $model.sha256.ToUpperInvariant()) {
            Remove-Item -LiteralPath $destination -Force
            throw "Checksum mismatch for $($model.file)."
        }

        $results += [pscustomobject]@{ File = $model.file; Path = $destination }
    }

    return $results
}

function Copy-BundledModels {
    param(
        [string]$Root,
        [string]$CacheRoot = $Root,
        [string]$Stage,
        [string[]]$SearchDirectories = @()
    )

    $targetDirectory = Join-Path $Stage 'models'
    New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null

    foreach ($model in Get-VerifiedModelFiles -Root $Root -CacheRoot $CacheRoot -SearchDirectories $SearchDirectories) {
        Copy-Item -LiteralPath $model.Path -Destination (Join-Path $targetDirectory $model.File) -Force
    }
}

function Write-BundledModelsConfig {
    param([string]$Root, [string]$Stage)

    # Release config points at bundled files only; a missing file fails instead of downloading.
    $config = Get-Content -LiteralPath (Join-Path $Root 'models.json') -Raw | ConvertFrom-Json
    $config.path = 'models/'
    $checksums = @()
    foreach ($model in @($config.face) + @($config.plate)) {
        if ($model) {
            $model.url = $null
            $checksums += "$($model.sha256)  models/$($model.file)"
        }
    }
    [System.IO.File]::WriteAllText((Join-Path $Stage 'models.sha256'),
        ($checksums -join "`n") + "`n", [System.Text.UTF8Encoding]::new($false))

    [System.IO.File]::WriteAllText(
        (Join-Path $Stage 'models.json'),
        ($config | ConvertTo-Json -Depth 10),
        [System.Text.UTF8Encoding]::new($false))
}

function Remove-UnusedPublishFiles {
    param([string]$Stage)

    # Debug symbols, C++ import libraries and hosting files that Kestrel never loads.
    $patterns = @('*.pdb', '*.lib', 'createdump', 'createdump.exe', 'web.config', '*.staticwebassets.endpoints.json')
    foreach ($pattern in $patterns) {
        Get-ChildItem -LiteralPath $Stage -Recurse -File -Filter $pattern -ErrorAction SilentlyContinue |
            Remove-Item -Force -ErrorAction SilentlyContinue
    }
}

function Sync-ReleaseDirectory {
    param([string]$Stage, [string]$Output)

    # Replace files in place so a running app or open folder does not block the
    # whole release from being updated.
    New-Item -ItemType Directory -Force -Path $Output | Out-Null
    $stageRoot = (Resolve-Path -LiteralPath $Stage).Path.TrimEnd('\', '/')
    $outputRoot = (Resolve-Path -LiteralPath $Output).Path.TrimEnd('\', '/')

    $staged = @{}
    foreach ($file in Get-ChildItem -LiteralPath $stageRoot -Recurse -File) {
        $relative = $file.FullName.Substring($stageRoot.Length + 1)
        $staged[$relative.ToLowerInvariant()] = $true
        $target = Join-Path $outputRoot $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null

        try {
            Copy-Item -LiteralPath $file.FullName -Destination $target -Force
        } catch {
            throw "Cannot update $target. Close any running ImageAnonymizer or open file and try again. $($_.Exception.Message)"
        }
    }

    # Remove files that are no longer part of the release.
    foreach ($file in Get-ChildItem -LiteralPath $outputRoot -Recurse -File) {
        $relative = $file.FullName.Substring($outputRoot.Length + 1)
        if ($staged.ContainsKey($relative.ToLowerInvariant())) { continue }

        try {
            Remove-Item -LiteralPath $file.FullName -Force
        } catch {
            Write-Warning "Could not remove obsolete file $($file.FullName): $($_.Exception.Message)"
        }
    }

    foreach ($directory in Get-ChildItem -LiteralPath $outputRoot -Recurse -Directory |
            Sort-Object { $_.FullName.Length } -Descending) {
        if (!(Get-ChildItem -LiteralPath $directory.FullName -Force | Select-Object -First 1)) {
            Remove-Item -LiteralPath $directory.FullName -Force -ErrorAction SilentlyContinue
        }
    }
}

function ConvertTo-PrettyJson {
    param([object]$Value, [int]$Level = 0)

    $indent = ' ' * ($Level * 2)
    $childIndent = ' ' * (($Level + 1) * 2)

    if ($null -eq $Value) { return 'null' }
    if ($Value -is [bool]) { return $(if ($Value) { 'true' } else { 'false' }) }
    if ($Value -is [string]) { return ('"' + ($Value -replace '\\', '\\' -replace '"', '\"' -replace "`r", '\r' -replace "`n", '\n' -replace "`t", '\t') + '"') }
    if ($Value -is [int] -or $Value -is [long] -or $Value -is [double] -or $Value -is [float] -or $Value -is [decimal]) {
        return [System.Convert]::ToString($Value, [System.Globalization.CultureInfo]::InvariantCulture)
    }

    if ($Value -is [System.Collections.IDictionary]) {
        $keys = @($Value.Keys)
        $lines = @()
        foreach ($key in $keys) {
            $lines += "$childIndent$((ConvertTo-PrettyJson -Value ([string]$key) -Level 0)): $(ConvertTo-PrettyJson -Value $Value[$key] -Level ($Level + 1))"
        }
        if ($lines.Count -eq 0) { return '{}' }
        return "{`n" + ($lines -join ",`n") + "`n$indent}"
    }

    if ($Value -is [System.Management.Automation.PSCustomObject]) {
        $lines = @()
        foreach ($property in $Value.PSObject.Properties) {
            $lines += "$childIndent$((ConvertTo-PrettyJson -Value $property.Name -Level 0)): $(ConvertTo-PrettyJson -Value $property.Value -Level ($Level + 1))"
        }
        if ($lines.Count -eq 0) { return '{}' }
        return "{`n" + ($lines -join ",`n") + "`n$indent}"
    }

    if ($Value -is [System.Collections.IEnumerable]) {
        $lines = @()
        foreach ($item in $Value) {
            $lines += $childIndent + (ConvertTo-PrettyJson -Value $item -Level ($Level + 1))
        }
        if ($lines.Count -eq 0) { return '[]' }
        return "[`n" + ($lines -join ",`n") + "`n$indent]"
    }

    return (ConvertTo-PrettyJson -Value ([string]$Value) -Level $Level)
}

function Write-PrettyJsonFile {
    param([string]$Path, [object]$Value)

    [System.IO.File]::WriteAllText(
        $Path,
        (ConvertTo-PrettyJson -Value $Value) + "`n",
        [System.Text.UTF8Encoding]::new($false))
}

function Update-SettingsFile {
    param([string]$SettingsPath, [string]$LegacyOptionsPath)

    if (!(Test-Path -LiteralPath $SettingsPath)) { return }

    $settings = Get-Content -LiteralPath $SettingsPath -Raw | ConvertFrom-Json

    $legacy = $null
    if ($LegacyOptionsPath -and (Test-Path -LiteralPath $LegacyOptionsPath)) {
        $legacy = Get-Content -LiteralPath $LegacyOptionsPath -Raw | ConvertFrom-Json
    }

    foreach ($entry in @(@('AutoProcess', $true), @('AutoDownload', $false))) {
        if ($settings.PSObject.Properties.Name -contains $entry[0]) { continue }

        $value = $entry[1]
        if ($legacy -and $legacy.PSObject.Properties.Name -contains $entry[0]) {
            $value = [bool]$legacy.($entry[0])
        }

        $settings | Add-Member -NotePropertyName $entry[0] -NotePropertyValue $value
    }

    Write-PrettyJsonFile -Path $SettingsPath -Value $settings
}

function Write-DefaultSettings {
    param(
        [string]$Path,
        [string]$Address,
        [int]$Port
    )

    $settings = [ordered]@{
        Address             = $Address
        Port                = $Port
        DefaultLanguage     = 'en'
        AutoProcess         = $true
        AutoDownload        = $false
        Https               = $false
        CertificatePath     = $null
        CertificateKeyPath  = $null
        CertificatePassword = $null
        MaxResolution       = 1440
        MaxUploadMiB        = 15
        FaceConfidence      = 0.7
        PlateConfidence     = 0.5
        Faces               = $true
        Plates              = $true
        MaxParallelJobs     = 0
        JobRetentionMinutes = 30
    }

    Write-PrettyJsonFile -Path $Path -Value $settings
}


foreach ($rid in $Runtime) {
    Write-Host "Publishing desktop app for $rid..."

    $output = Join-Path $repoRoot "dist/$rid"
    $stage = Join-Path $repoRoot "dist/$rid.staging"
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }

    # Explicit audit sources make a missing vulnerability feed a detectable error.
    $restoreOptions = @()
    if ($env:GITHUB_ACTIONS -eq 'true') {
        $restoreOptions += "-p:RestoreConfigFile=$(Join-Path $PSScriptRoot 'NuGet.Release.Config')"
    }
    dotnet publish $project @restoreOptions `
        -c Release `
        -r $rid `
        --self-contained true `
        -p:Version=$Version `
        -p:NuGetAudit=true `
        -p:NuGetAuditMode=all `
        '-p:WarningsAsErrors=NU1900%3BNU1902%3BNU1903%3BNU1904%3BNU1905' `
        -p:UseAppHost=true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true `
        -p:PublishTrimmed=true `
        -p:TrimMode=partial `
        -p:DebugType=none `
        -p:DebugSymbols=false `
        -o $stage

    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $rid" }

    Remove-UnusedPublishFiles -Stage $stage
    Copy-ReleaseDocs -Root $repoRoot -Stage $stage
    Copy-PackageLicenses -Root $projectRoot -Stage $stage

    # Reuse models from a previous release before downloading.
    Copy-BundledModels -Root $projectRoot -CacheRoot $repoRoot -Stage $stage -SearchDirectories @(
        $output, (Join-Path $output 'models'))
    Write-BundledModelsConfig -Root $projectRoot -Stage $stage

    $previousSettings = Join-Path $output 'settings.json'
    if (Test-Path -LiteralPath $previousSettings) {
        Copy-Item -LiteralPath $previousSettings -Destination (Join-Path $stage 'settings.json') -Force
    } else {
        Write-DefaultSettings -Path (Join-Path $stage 'settings.json') -Address $Address -Port $Port
    }
    Update-SettingsFile -SettingsPath (Join-Path $stage 'settings.json') -LegacyOptionsPath (Join-Path $output 'options.json')

    # The desktop window uses settings-local.json; seed it from the default settings.
    $previousLocalSettings = Join-Path $output 'settings-local.json'
    if (Test-Path -LiteralPath $previousLocalSettings) {
        Copy-Item -LiteralPath $previousLocalSettings -Destination (Join-Path $stage 'settings-local.json') -Force
    } else {
        Copy-Item -LiteralPath (Join-Path $stage 'settings.json') -Destination (Join-Path $stage 'settings-local.json') -Force
    }

    Sync-ReleaseDirectory -Stage $stage -Output $output
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue

    # Remove folders left by older publish layouts.
    foreach ($suffix in '.persist', '.ports') {
        $legacy = Join-Path $repoRoot "dist/$rid$suffix"
        if (Test-Path -LiteralPath $legacy) {
            Remove-Item -LiteralPath $legacy -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    Write-Host "Published $rid to $output"
}
