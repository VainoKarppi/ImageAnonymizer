# Shared helpers for Publish.ps1 and Publish.App.ps1.

function Copy-ReleaseDocs {
    param([string]$Root, [string]$Stage)

    foreach ($name in @('README.md', 'THIRD-PARTY.md', 'SECURITY.md', 'LICENSE', 'licenses', 'deploy')) {
        Copy-Item -LiteralPath (Join-Path $Root $name) -Destination $Stage -Recurse -Force
    }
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
        [string[]]$SearchDirectories = @()
    )

    $config = Get-Content -LiteralPath (Join-Path $Root 'models.json') -Raw | ConvertFrom-Json
    $cache = Join-Path $Root 'models'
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
        [string]$Stage,
        [string[]]$SearchDirectories = @()
    )

    $targetDirectory = Join-Path $Stage 'models'
    New-Item -ItemType Directory -Force -Path $targetDirectory | Out-Null

    foreach ($model in Get-VerifiedModelFiles -Root $Root -SearchDirectories $SearchDirectories) {
        Copy-Item -LiteralPath $model.Path -Destination (Join-Path $targetDirectory $model.File) -Force
    }
}

function Write-BundledModelsConfig {
    param([string]$Root, [string]$Stage)

    # Release config points at bundled files only; a missing file fails instead of downloading.
    $config = Get-Content -LiteralPath (Join-Path $Root 'models.json') -Raw | ConvertFrom-Json
    $config.path = 'models/'
    foreach ($model in @($config.face) + @($config.plate)) {
        if ($model) { $model.url = $null }
    }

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

function Write-DefaultSettings {
    param(
        [string]$Path,
        [string]$Address,
        [int]$Port
    )

    $settings = [ordered]@{
        Address            = $Address
        Port               = $Port
        Https              = $false
        CertificatePath    = $null
        CertificateKeyPath = $null
        CertificatePassword = $null
        MaxResolution      = 1440
        MaxUploadMiB       = 15
        FaceConfidence     = 0.7
        PlateConfidence    = 0.5
        Faces              = $true
        Plates             = $true
    }

    [System.IO.File]::WriteAllText(
        $Path,
        ($settings | ConvertTo-Json),
        [System.Text.UTF8Encoding]::new($false))
}
