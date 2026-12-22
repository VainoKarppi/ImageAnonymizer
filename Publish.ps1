param(
    [ValidateSet('win-x64','win-arm64','linux-x64','linux-arm64','osx-x64','osx-arm64')]
    [string[]]$Runtime = @('win-x64','win-arm64','linux-x64','linux-arm64','osx-x64','osx-arm64'),
    [switch]$SelfContained,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = "1.0.0"
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$contained = $SelfContained.IsPresent.ToString().ToLowerInvariant()
foreach ($rid in $Runtime) {
    $out = Join-Path $root "publish/$rid"
    # Stage a fresh build so old bundled runtime files cannot survive a mode change.
    $stage = Join-Path $root "publish/$rid.staging"
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    dotnet publish (Join-Path $root 'ImageAnonymizer.csproj') -c Release -r $rid --self-contained $contained -p:Version=$Version -p:NuGetAudit=true -p:NuGetAuditMode=all '-p:WarningsAsErrors=NU1903%3BNU1904' -p:UseAppHost=true -p:PublishSingleFile=false -p:PublishTrimmed=false -o $stage
    if ($LASTEXITCODE -ne 0) { throw "Publish failed: $rid" }
    foreach ($name in @('README.md','THIRD-PARTY.md','SECURITY.md','LICENSE','licenses','deploy')) { Copy-Item (Join-Path $root $name) $stage -Recurse -Force }
    # Collect available notices from the exact restored package graph.
    $assets = Get-Content (Join-Path $root 'obj/project.assets.json') -Raw | ConvertFrom-Json
    foreach ($lib in $assets.libraries.PSObject.Properties) {
        if ($lib.Value.type -ne 'package') { continue }
        foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
            $package = Join-Path $folder $lib.Value.path
            if (!(Test-Path -LiteralPath $package)) { continue }
            $dest = Join-Path $stage ('licenses/nuget/' + $lib.Name)
            Get-ChildItem -LiteralPath $package -Recurse -File | Where-Object { $_.Name -match '(?i)license|notice|copyright|\.nuspec$' } | ForEach-Object {
                $relative = $_.FullName.Substring($package.Length).TrimStart([char[]]@('/','\'))
                $target = Join-Path $dest $relative
                New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
                Copy-Item -LiteralPath $_.FullName -Destination $target -Force
            }
            break
        }
    }
    # Preserve deployment settings and downloaded models if present.
    foreach ($name in @('settings.json','models')) {
        $existing = Join-Path $out $name
        if (Test-Path -LiteralPath $existing) { Copy-Item -LiteralPath $existing -Destination $stage -Recurse -Force }
    }
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
    Move-Item -LiteralPath $stage -Destination $out
    Write-Host "Published $rid (self-contained: $contained) to $out"
}
