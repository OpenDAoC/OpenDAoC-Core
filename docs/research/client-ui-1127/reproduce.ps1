param(
    [Parameter(Mandatory=$true)][string]$Python,
    [string]$ClientRoot = 'C:\games\btnew'
)
$ErrorActionPreference = 'Stop'
$binary = Join-Path $ClientRoot 'game1127.dll'
$expected = '3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833'
if ((Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) {
    throw 'Different build: re-establish UI addresses before reproduction.'
}
$inspect = Join-Path $PSScriptRoot '..\client-loading-1127\inspect_client.py'
& $Python $inspect scan --binary $binary --out (Join-Path $PSScriptRoot 'binary.json') --pattern 'uimain|template|include|ui/|ui\\|\.xml|\.ttf|\.fnt|default.*ini|custom|adapter|font'
if ($LASTEXITCODE -ne 0) { throw 'Scan failed.' }
$groups = @(
    @{Name='bootstrap.txt'; Ranges=@('441a63:441ddc','4b96bd:4b9b80','4e3ec0:4e400e')},
    @{Name='parser.txt'; Ranges=@('4f7719:4f7d94','4f2cff:4f33ba','6de056:6de086')},
    @{Name='windows.txt'; Ranges=@('4ed565:4ede30','4e442b:4e44cb')},
    @{Name='children.txt'; Ranges=@('53e7f5:53f6bd','53f95b:53fa88')},
    @{Name='lifecycle.txt'; Ranges=@('47e10f:47e1cc','47e632:47e64a','4b6de7:4b6eec','4c66ca:4c6b3e')},
    @{Name='texture.txt'; Ranges=@('576848:5768e2')}
)
foreach ($group in $groups) {
    & $Python $inspect disasm --binary $binary --out (Join-Path $PSScriptRoot $group.Name) --ranges $group.Ranges
    if ($LASTEXITCODE -ne 0) { throw "Disassembly failed: $($group.Name)" }
}
& $Python (Join-Path $PSScriptRoot 'inspect_ui.py') --client $ClientRoot --out (Join-Path $PSScriptRoot 'assets.json')
if ($LASTEXITCODE -ne 0) { throw 'UI inventory failed.' }
if ((Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) {
    throw 'Client changed during reproduction; discard the mixed evidence.'
}
