param(
    [Parameter(Mandatory = $true)] [string]$Version,
    [Parameter(Mandatory = $true)] [string]$RuntimeDir,
    [Parameter(Mandatory = $true)] [string]$WindowsHelper,
    [string]$OutputDir = "build/cef-runtime"
)

$ErrorActionPreference = "Stop"
if ($Version -notmatch '^[A-Za-z0-9._-]{1,80}$') {
    throw "Version contains invalid characters."
}

$runtimePath = (Resolve-Path -LiteralPath $RuntimeDir).Path
$helperPath = (Resolve-Path -LiteralPath $WindowsHelper).Path
$outputPath = [System.IO.Path]::GetFullPath($OutputDir)
$protocolHeaderPath = [System.IO.Path]::GetFullPath(
    (Join-Path $PSScriptRoot "..\native\btui-ingame\include\btui\protocol.h")
)
if (-not (Test-Path -LiteralPath $protocolHeaderPath -PathType Leaf)) {
    throw "Native BTUI protocol header was not found: $protocolHeaderPath"
}
$protocolHeader = Get-Content -LiteralPath $protocolHeaderPath -Raw
function Get-ProtocolConstant([string]$Name) {
    $match = [regex]::Match(
        $protocolHeader,
        "constexpr\s+std::uint32_t\s+$Name\s*=\s*(\d+)\s*;"
    )
    if (-not $match.Success) {
        throw "Could not resolve $Name from $protocolHeaderPath"
    }
    $value = [int]$match.Groups[1].Value
    if ($value -le 0) { throw "$Name must be positive, received $value" }
    return $value
}
$protocolVersion = Get-ProtocolConstant "kVersion"
$registryVersion = Get-ProtocolConstant "kRegistryVersion"
$stagingPath = Join-Path $outputPath "runtime-staging"
$archiveName = "btui-cef-linux-x64-$Version.zip"
$archivePath = Join-Path $outputPath $archiveName

Remove-Item -LiteralPath $outputPath -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $stagingPath | Out-Null

foreach ($file in @("btui_cef_host", "btui_window_control", "libcef.so", "resources.pak")) {
    $source = Join-Path $runtimePath $file
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "CEF runtime is missing required file: $file"
    }
}
if (-not (Test-Path -LiteralPath (Join-Path $runtimePath "locales") -PathType Container)) {
    throw "CEF runtime is missing locales directory."
}

Copy-Item -LiteralPath (Join-Path $runtimePath "btui_cef_host") -Destination $stagingPath
Copy-Item -LiteralPath (Join-Path $runtimePath "btui_window_control") -Destination $stagingPath
Copy-Item -LiteralPath $helperPath -Destination (Join-Path $stagingPath "btui_game_launcher.exe")
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../resources/third-party/libdeflate-LICENSE.txt") -Destination $stagingPath
# The helper loads the resizable Stats panel from its own directory.
$statsPanelPath = Join-Path (Split-Path -Parent $helperPath) "btui_stats_panel.dll"
if (Test-Path -LiteralPath $statsPanelPath -PathType Leaf) {
    Copy-Item -LiteralPath $statsPanelPath -Destination $stagingPath
} else {
    Write-Warning "btui_stats_panel.dll was not found beside the helper; the Stats panel scale will be unavailable."
}
Get-ChildItem -LiteralPath $runtimePath -File | Where-Object {
    $_.Name -notmatch '^btui[-_]' -and $_.Extension -notin '.a', '.o'
} | Copy-Item -Destination $stagingPath
Copy-Item -LiteralPath (Join-Path $runtimePath "locales") -Destination $stagingPath -Recurse
if (Test-Path -LiteralPath (Join-Path $runtimePath "Resources") -PathType Container) {
    Copy-Item -LiteralPath (Join-Path $runtimePath "Resources") -Destination $stagingPath -Recurse
}

Compress-Archive -Path (Join-Path $stagingPath "*") -DestinationPath $archivePath -CompressionLevel Optimal
Remove-Item -LiteralPath $stagingPath -Recurse -Force
$sha256 = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest = [ordered]@{
    version = $Version
    platform = "linux"
    architecture = "x64"
    protocolVersion = $protocolVersion
    registryVersion = $registryVersion
    archiveUrl = "https://embedded.invalid/$archiveName"
    archiveFile = $archiveName
    sha256 = $sha256
}
[System.IO.File]::WriteAllText(
    (Join-Path $outputPath "manifest.json"),
    ($manifest | ConvertTo-Json),
    [System.Text.UTF8Encoding]::new($false)
)
