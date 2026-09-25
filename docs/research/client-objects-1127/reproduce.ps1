param(
    [Parameter(Mandatory=$true)][string]$Python,
    [string]$ClientRoot = 'C:\games\btnew',
    [Parameter(Mandatory=$true)][string]$Scratch
)
$ErrorActionPreference = 'Stop'
$binary = Join-Path $ClientRoot 'game1127.dll'
$expected = '1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb'
if ((Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) {
    throw 'Different client build: re-establish instruction boundaries before using these slices.'
}
$inspect = Join-Path $PSScriptRoot '..\client-loading-1127\inspect_client.py'
& $Python $inspect scan --binary $binary --pattern 'object|player|target|interact|pick|entity|spawn|figure|packet|attach|skeleton|weapon|cloak|collid' --out (Join-Path $PSScriptRoot 'binary.json')
if ($LASTEXITCODE -ne 0) { throw 'Binary scan failed.' }
& $Python $inspect disasm --binary $binary --out (Join-Path $PSScriptRoot 'objects-disassembly.txt') --ranges 470718:470921 466e3b:467030 4829f3:482eb0 492ad4:492e80 57a713:57aad0
if ($LASTEXITCODE -ne 0) { throw 'Object disassembly failed.' }
& $Python $inspect disasm --binary $binary --out (Join-Path $PSScriptRoot 'figure-lifecycle-disassembly.txt') --ranges 470921:470d63 416cbd:417070
if ($LASTEXITCODE -ne 0) { throw 'Figure lifecycle disassembly failed.' }
$tiny = 'D:\Projects\blackthorn\zoneeditor\tinympk\bin\Release\net8.0\mpk.dll'
if (-not (Test-Path -LiteralPath $tiny)) { throw 'Canonical tiny-mpk is missing.' }
$tables = Join-Path $Scratch 'tables'
dotnet --roll-forward Major $tiny extract (Join-Path $ClientRoot 'gamedata.mpk') objects.csv items.csv -o $tables
if ($LASTEXITCODE -ne 0) { throw 'Canonical tiny-mpk extraction failed.' }
& $Python (Join-Path $PSScriptRoot 'inspect_sources.py') --client $ClientRoot --tables $tables --out (Join-Path $PSScriptRoot 'sources.json')
if ($LASTEXITCODE -ne 0) { throw 'Source inspection failed.' }
