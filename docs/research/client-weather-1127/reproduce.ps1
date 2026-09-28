param(
    [Parameter(Mandatory=$true)][string]$Python,
    [string]$ClientRoot = 'C:\games\btnew',
    [string]$TinyMpkRoot = 'D:\Projects\blackthorn\zoneeditor\tinympk'
)
$ErrorActionPreference = 'Stop'
$binary = Join-Path $ClientRoot 'game1127.dll'
$expected = '3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833'
if ((Get-FileHash -LiteralPath $binary).Hash.ToLowerInvariant() -ne $expected) {
    throw 'Different client build: re-establish addresses first.'
}
$tiny = Join-Path $TinyMpkRoot 'bin\Release\net8.0\mpk.dll'
$inputs = @('TinyMpk.csproj', 'Program.cs', 'MpkArchive.cs') | ForEach-Object {
    Get-Item -LiteralPath (Join-Path $TinyMpkRoot $_)
}
if (!(Test-Path -LiteralPath $tiny) -or ($inputs | Where-Object LastWriteTimeUtc -gt (Get-Item -LiteralPath $tiny).LastWriteTimeUtc)) {
    & dotnet build (Join-Path $TinyMpkRoot 'TinyMpk.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw 'tiny-mpk build failed.' }
}
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('client-weather-' + [guid]::NewGuid())
[void](New-Item -ItemType Directory -Path $scratch)
$archive = Join-Path $ClientRoot 'zones\sky\sky.mpk'
$archiveHash = (Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant()
& dotnet --roll-forward Major $tiny extract $archive -o $scratch
if ($LASTEXITCODE -ne 0) { throw 'tiny-mpk extraction/CRC validation failed.' }
@{ Archive=$archive; SHA256=$archiveHash; Tool=$tiny; ToolSHA256=(Get-FileHash -LiteralPath $tiny).Hash.ToLowerInvariant(); Operation='extract all; load validates CRCs and sizes' } |
    ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $PSScriptRoot 'archive.json')
$inspect = Join-Path $PSScriptRoot '..\client-loading-1127\inspect_client.py'
& $Python $inspect scan --binary $binary --out (Join-Path $PSScriptRoot 'binary.json') --pattern 'sky|storm|rain|snow|fog|ambient|sun|moon|cloud|temperature|lights.csv'
if ($LASTEXITCODE -ne 0) { throw 'String scan failed.' }
$groups = @(
    @{Name='network.txt'; Ranges=@('41074e:410772','412acb:412bfd','428a38:428a92','48e5f2:48e694')},
    @{Name='front.txt'; Ranges=@('5895d7:5896b7','5981e8:598391')},
    @{Name='sky.txt'; Ranges=@('5888d4:589177','58ad59:58b091','58f7dd:58f84f')},
    @{Name='lighting.txt'; Ranges=@('58e5b2:58f7ab','58f84f:590afe','593d1d:593dc5','595b1e:596536')},
    @{Name='particles.txt'; Ranges=@('58c4f8:58ca11','597c70:5981c6')},
    @{Name='local-lights.txt'; Ranges=@('4965cd:496938')}
)
foreach ($group in $groups) {
    & $Python $inspect disasm --binary $binary --out (Join-Path $PSScriptRoot $group.Name) --ranges $group.Ranges
    if ($LASTEXITCODE -ne 0) { throw "Disassembly failed: $($group.Name)" }
}
& $Python (Join-Path $PSScriptRoot 'inspect_weather.py') --binary $binary --sky $scratch --out (Join-Path $PSScriptRoot 'data.json')
if ($LASTEXITCODE -ne 0) { throw 'Payload/constant inventory failed.' }
if ((Get-FileHash -LiteralPath $binary).Hash.ToLowerInvariant() -ne $expected -or
    (Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant() -ne $archiveHash) {
    throw 'Input changed during reproduction; discard mixed evidence.'
}
Write-Output "Extracted payloads retained at $scratch; no client/archive was modified."
