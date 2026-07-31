param(
    [Parameter(Mandatory = $true)]
    [string]$Version,

    [Parameter(Mandatory = $true)]
    [string]$ArchiveUrl,

    [string]$RuntimeDir = "native\btui-ingame\build-cef-win32\bin\Release",

    [string]$OutputDir = "dist\btui-cef"
)

$ErrorActionPreference = "Stop"

if ($Version -notmatch '^[A-Za-z0-9._-]{1,80}$') {
    throw "Version must contain only letters, numbers, dots, underscores, and hyphens."
}

$runtimePath = (Resolve-Path -LiteralPath $RuntimeDir).Path
$outputPath = [System.IO.Path]::GetFullPath($OutputDir)
$requiredFiles = @(
    "btui_cef_host.exe",
    "btui_game_bridge.dll",
    "btui_bridge_injector.exe",
    "btui_game_launcher.exe",
    "btui_window_control.exe",
    "libcef.dll"
)

foreach ($file in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $runtimePath $file) -PathType Leaf)) {
        throw "CEF runtime is missing required file: $file"
    }
}
if (-not (Test-Path -LiteralPath (Join-Path $runtimePath "locales") -PathType Container)) {
    throw "CEF runtime is missing locales directory."
}

New-Item -ItemType Directory -Force -Path $outputPath | Out-Null
$archivePath = Join-Path $outputPath "btui-cef-windows-x86-$Version.zip"
$manifestPath = Join-Path $outputPath "manifest.json"
$stagingPath = Join-Path $outputPath "runtime-staging"
Remove-Item -LiteralPath $archivePath -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $stagingPath -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $stagingPath | Out-Null

# Include the four Blackthorn native files and CEF runtime files only. Build
# directories often contain stale .surface/.registry files and experimental
# binaries; those must never become part of the player download.
foreach ($file in $requiredFiles) {
    Copy-Item -LiteralPath (Join-Path $runtimePath $file) -Destination $stagingPath
}
Get-ChildItem -LiteralPath $runtimePath -File | Where-Object {
    $_.Name -notmatch '^btui[-_]' -and $_.Extension -notin '.lib', '.pdb'
} | Copy-Item -Destination $stagingPath
Copy-Item -LiteralPath (Join-Path $runtimePath "locales") -Destination $stagingPath -Recurse
if (Test-Path -LiteralPath (Join-Path $runtimePath "Resources") -PathType Container) {
    Copy-Item -LiteralPath (Join-Path $runtimePath "Resources") -Destination $stagingPath -Recurse
}

# Archive the contents rather than the staging directory. The launcher extracts
# directly into %LOCALAPPDATA%\Blackthorn\btui-cef\<version>.
Compress-Archive -Path (Join-Path $stagingPath "*") -DestinationPath $archivePath -CompressionLevel Optimal
Remove-Item -LiteralPath $stagingPath -Recurse -Force
$sha256 = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()

$manifest = [ordered]@{
    version = $Version
    archiveUrl = $ArchiveUrl
    sha256 = $sha256
}
[System.IO.File]::WriteAllText(
    $manifestPath,
    ($manifest | ConvertTo-Json),
    [System.Text.UTF8Encoding]::new($false)
)

Write-Host "Created $archivePath"
Write-Host "Created $manifestPath"
Write-Host "SHA-256: $sha256"
