param(
    [Parameter(Mandatory=$true)][string]$Python,
    [string]$Binary = 'C:\games\btnew\game1127.dll'
)
$ErrorActionPreference = 'Stop'
$expected = '1c652582b8f5273ced9578f5844db461ab8c4eb5c7e124b024689eef742465cb'
if ((Get-FileHash -LiteralPath $Binary -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expected) {
    throw 'Different client build: re-establish instruction boundaries and table addresses.'
}
$inspect = Join-Path $PSScriptRoot '..\client-loading-1127\inspect_client.py'
& $Python $inspect scan --binary $Binary --out (Join-Path $PSScriptRoot 'binary.json') --pattern 'socket|packet|connect|network|UDP|TCP|recv|send|disconnect|Direct3D|D3D|renderer|device|sound|audio|miles|Init.*System|main.dat|commandline|WinMain'
if ($LASTEXITCODE -ne 0) { throw 'Binary scan failed.' }
$groups = @(
    @{Name='network-disassembly.txt'; Ranges=@('44dae1:44dd60','443bf2:443f68','4443d3:444707','6df0b0:6df134')},
    @{Name='framing-disassembly.txt'; Ranges=@('427f4e:4280da','44d7c3:44d904','44d9d1:44dae1')},
    @{Name='dispatch-disassembly.txt'; Ranges=@('4280da:42828e','247c000:247c02a','7756ad:77585c')},
    @{Name='game-receive-disassembly.txt'; Ranges=@('419b45:419ca2','454024:4540f1')},
    @{Name='opcode-disassembly.txt'; Ranges=@('410556:4113ea')}
)
foreach ($group in $groups) {
    & $Python $inspect disasm --binary $Binary --out (Join-Path $PSScriptRoot $group.Name) --ranges $group.Ranges
    if ($LASTEXITCODE -ne 0) { throw "Disassembly failed: $($group.Name)" }
}
& $Python (Join-Path $PSScriptRoot 'extract_dispatch.py') --binary $Binary --out (Join-Path $PSScriptRoot 'dispatch-map.json')
if ($LASTEXITCODE -ne 0) { throw 'Dispatch table extraction failed.' }
