<#
.SYNOPSIS
    Installs ImageAnonymizer as a Windows service.

.DESCRIPTION
    Run from an extracted Windows release folder in an elevated PowerShell session:
      powershell -ExecutionPolicy Bypass -File deploy\install-service.ps1

    The script shows the release folder, install folder and effective settings,
    and asks for confirmation before making changes. Use -Force to skip the
    prompt in non-interactive automation.

    The service runs as the virtual account NT SERVICE\ImageAnonymizer from
    %ProgramFiles%\ImageAnonymizer. Existing settings.json and downloaded model
    files are kept; other release files are replaced. Service recovery actions
    restart the process after a failure; no Task Scheduler entry is needed.

.PARAMETER InstallDir
    Installation folder. Defaults to %ProgramFiles%\ImageAnonymizer.

.PARAMETER Force
    Skip the confirmation prompt.

.EXAMPLE
    ./deploy/install-service.ps1

.EXAMPLE
    ./deploy/install-service.ps1 -InstallDir 'D:\Apps\ImageAnonymizer' -Force
#>
[CmdletBinding()]
param(
    [string]$InstallDir,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

$ServiceName = 'ImageAnonymizer'
$ServiceDisplayName = 'ImageAnonymizer'
$ServiceDescription = 'Masks faces and license plates in images through a local web UI and API.'
$ServiceAccount = "NT SERVICE\$ServiceName"

function Fail {
    param([string]$Message)
    [Console]::Error.WriteLine($Message)
    exit 1
}

function Invoke-Sc {
    param([string[]]$Arguments)
    & sc.exe @Arguments
    if ($LASTEXITCODE -ne 0) {
        Fail "sc.exe $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

$principal = New-Object System.Security.Principal.WindowsPrincipal([System.Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Fail 'Run as Administrator.'
}

# The script lives in deploy/, so the release folder is one level up.
$sourceRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path.TrimEnd('\')

if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot 'ImageAnonymizer.exe') -PathType Leaf)) {
    Fail 'Run from an extracted Windows release.'
}

if (-not $InstallDir) {
    $programFiles = $env:ProgramW6432
    if (-not $programFiles) { $programFiles = $env:ProgramFiles }
    $InstallDir = Join-Path $programFiles 'ImageAnonymizer'
}

$targetRoot = [System.IO.Path]::GetFullPath($InstallDir).TrimEnd('\')
$exe = Join-Path $targetRoot 'ImageAnonymizer.exe'
$logDir = Join-Path $targetRoot 'logs'
$logFile = Join-Path $logDir 'ImageAnonymizer.log'
$binPath = '"' + $exe + '" --server --skip-setup --log-file "' + $logFile + '"'

function Show-SettingsSummary {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        Write-Host 'Settings file : (none; defaults will be created: 127.0.0.1:5088, PNG output)'
        return
    }

    Write-Host "Settings file : $Path"
    try {
        $json = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    } catch {
        Write-Warning "Could not parse ${Path}: $($_.Exception.Message)"
        return
    }

    $defaults = @{
        Address = '127.0.0.1'; Port = 5088; Https = $false; DefaultLanguage = 'en'
        Faces = $true; Plates = $true; FaceConfidence = 0.7; PlateConfidence = 0.5
        MaxResolution = 1440; OutputFormat = 'png'; EnableOutputFormatSelection = $false
        AutoProcess = $true; AutoDownload = $false; MaxUploadMiB = 15; MaxParallelJobs = 0
    }
    foreach ($name in @(
        'Address', 'Port', 'Https', 'DefaultLanguage', 'Faces', 'Plates',
        'FaceConfidence', 'PlateConfidence', 'MaxResolution', 'OutputFormat',
        'EnableOutputFormatSelection', 'AutoProcess', 'AutoDownload', 'MaxUploadMiB', 'MaxParallelJobs')) {
        $property = $json.PSObject.Properties[$name]
        $value = if ($property) { $property.Value } else { $defaults[$name] }
        Write-Host ('  {0,-27} {1}' -f ($name + ':'), $value)
    }
}

$settingsSource = Join-Path $targetRoot 'settings.json'
if (-not (Test-Path -LiteralPath $settingsSource -PathType Leaf)) {
    $candidate = Join-Path $sourceRoot 'settings.json'
    if (Test-Path -LiteralPath $candidate -PathType Leaf) {
        $settingsSource = $candidate
    }
}

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue

Write-Host ''
Write-Host 'ImageAnonymizer Windows service installation'
Write-Host "  Release folder : $sourceRoot"
Write-Host "  Install folder : $targetRoot"
if ($service) {
    $serviceState = $service.Status.ToString()
    Write-Host "  Existing service: $ServiceName ($serviceState) - will be updated"
}
Write-Host "  Service account: $ServiceAccount"
Write-Host "  Service command: $binPath"
Write-Host "  Log file       : $logFile (max 2 MiB, rolled automatically)"
Show-SettingsSummary -Path $settingsSource
Write-Host ''

if ($Force) {
    Write-Host 'Continuing without confirmation (-Force).'
} else {
    if ([Console]::IsInputRedirected) {
        Fail 'Interactive confirmation is required. Re-run with -Force to install non-interactively.'
    }
    $answer = Read-Host "Use $targetRoot with these settings and install/update the service? (y/N)"
    if ($answer -notmatch '^(?i:y|yes)$') {
        Write-Host 'Installation cancelled.'
        exit 0
    }
}

# A small update archive is valid only on a compatible existing installation.
$hasModels = Test-Path -LiteralPath (Join-Path $sourceRoot 'models') -PathType Container
if (!$hasModels -and !(Test-Path -LiteralPath (Join-Path $targetRoot 'settings.json') -PathType Leaf)) {
    Fail 'Use the full archive for first installation.'
}
$modelRoot = if ($hasModels) { $sourceRoot } else { $targetRoot }
$config = Get-Content -LiteralPath (Join-Path $sourceRoot 'models.json') -Raw | ConvertFrom-Json
foreach ($model in @($config.face) + @($config.plate)) {
    $path = Join-Path (Join-Path $modelRoot 'models') $model.file
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $model.sha256) {
        Fail "Missing or incompatible model $($model.file). Use the full archive."
    }
}
New-Item -ItemType Directory -Force -Path $targetRoot | Out-Null

if ($service) {
    if ($service.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Stopped) {
        Write-Host "Stopping $ServiceName..."
        try {
            Stop-Service -Name $ServiceName -Force
            $service.Refresh()
            $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(60))
        } catch {
            Fail "Could not stop ${ServiceName}: $($_.Exception.Message)"
        }
    }
}

if (-not [string]::Equals($sourceRoot, $targetRoot, [StringComparison]::OrdinalIgnoreCase)) {
    Write-Host "Installing to $targetRoot..."
    try {
        foreach ($item in Get-ChildItem -LiteralPath $sourceRoot -Force) {
            if ($item.Name -notin @('ImageAnonymizer.exe', 'models', 'models.json', 'models.sha256',
                'web', 'licenses', 'docs', 'deploy', 'settings.json', 'settings-local.json',
                'release.json', 'sbom.cdx.json')) { continue }
            $destination = Join-Path $targetRoot $item.Name

            if ($item.Name -ieq 'settings.json' -or $item.Name -ieq 'settings-local.json') {
                # Keep saved settings across upgrades.
                if (-not (Test-Path -LiteralPath $destination)) {
                    Copy-Item -LiteralPath $item.FullName -Destination $destination -Force
                }
            } elseif ($item.Name -ieq 'models') {
                # Only a full archive can repair missing or incompatible weights.
                New-Item -ItemType Directory -Force -Path $destination | Out-Null
                foreach ($model in Get-ChildItem -LiteralPath $item.FullName -Force) {
                    $modelDestination = Join-Path $destination $model.Name
                    if (!(Test-Path -LiteralPath $modelDestination) -or
                        (Get-FileHash -LiteralPath $modelDestination).Hash -ne (Get-FileHash -LiteralPath $model.FullName).Hash) {
                        Copy-Item -LiteralPath $model.FullName -Destination $modelDestination -Recurse -Force
                    }
                }
            } elseif ($item.PSIsContainer) {
                if (Test-Path -LiteralPath $destination) {
                    Remove-Item -LiteralPath $destination -Recurse -Force
                }
                Copy-Item -LiteralPath $item.FullName -Destination $destination -Recurse -Force
            } else {
                Copy-Item -LiteralPath $item.FullName -Destination $destination -Force
            }
        }
    } catch {
        Fail "Cannot update ${targetRoot}. Stop any running ImageAnonymizer and try again. $($_.Exception.Message)"
    }
}

if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    Fail "ImageAnonymizer.exe not found in $targetRoot."
}

if (-not $service) {
    New-Service -Name $ServiceName -BinaryPathName $binPath -DisplayName $ServiceDisplayName -StartupType Automatic | Out-Null
}

$wmi = Get-CimInstance -ClassName Win32_Service -Filter "Name='$ServiceName'"
if (-not $wmi) {
    Fail "Service '$ServiceName' was not registered."
}

$result = Invoke-CimMethod -InputObject $wmi -MethodName Change -Arguments @{
    PathName = $binPath
    DisplayName = $ServiceDisplayName
    StartMode = 'Automatic'
    StartName = $ServiceAccount
    StartPassword = ''
}
if ($result.ReturnValue -ne 0) {
    Fail "Could not configure ${ServiceName} (Win32_Service.Change returned $($result.ReturnValue))."
}

Invoke-Sc -Arguments @('description', $ServiceName, $ServiceDescription)
Invoke-Sc -Arguments @('failure', $ServiceName, 'reset=', '86400', 'actions=', 'restart/10000/restart/10000/restart/30000')
Invoke-Sc -Arguments @('failureflag', $ServiceName, '1')

& icacls.exe $targetRoot /grant:r "${ServiceAccount}:(OI)(CI)RX" /Q | Out-Null
if ($LASTEXITCODE -ne 0) {
    Fail "Could not grant $ServiceAccount access to $targetRoot."
}
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
& icacls.exe $logDir /grant:r "${ServiceAccount}:(OI)(CI)M" /Q | Out-Null
if ($LASTEXITCODE -ne 0) { Fail "Could not grant write access to $logDir." }

try {
    Add-Type -AssemblyName System.Diagnostics.EventLog -ErrorAction SilentlyContinue
    if (-not [System.Diagnostics.EventLog]::SourceExists($ServiceName)) {
        [System.Diagnostics.EventLog]::CreateEventSource($ServiceName, 'Application')
    }
} catch {
    Write-Warning "Could not register the '$ServiceName' event log source: $($_.Exception.Message)"
}

Write-Host "Starting $ServiceName..."
try {
    Start-Service -Name $ServiceName
    $service = Get-Service -Name $ServiceName
    $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running, [TimeSpan]::FromSeconds(60))
    Start-Sleep -Milliseconds 500
    $service.Refresh()
    if ($service.Status -ne [System.ServiceProcess.ServiceControllerStatus]::Running) {
        Fail "Service '$ServiceName' stopped after starting. See Event Viewer > Windows Logs > Application (source '$ServiceName')."
    }
} catch {
    Fail "Service '$ServiceName' failed to start: $($_.Exception.Message) See Event Viewer > Windows Logs > Application (source '$ServiceName')."
}

Write-Host "$ServiceName is installed in $targetRoot and running."
Write-Host "Logs: $logFile (max 2 MiB) and Event Viewer > Windows Logs > Application (source '$ServiceName')."
Write-Host "Restart: Start-Service/Stop-Service or Restart-Service $ServiceName. Windows recovery actions restart it after failures."
