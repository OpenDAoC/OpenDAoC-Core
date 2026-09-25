param(
    [Parameter(Mandatory=$true)][string]$Python,
    [string]$ClientRoot = 'C:\games\btnew',
    [Parameter(Mandatory=$true)][string]$Scratch
)
$ErrorActionPreference = 'Stop'
$inspect = Join-Path $PSScriptRoot 'inspect_client.py'
$binary = Join-Path $ClientRoot 'game1127.dll'
function Invoke-Inspection([string[]]$Arguments) {
    & $Python $inspect @Arguments
    if ($LASTEXITCODE -ne 0) { throw "PE inspection failed: $LASTEXITCODE" }
}
Invoke-Inspection @('scan','--binary',$binary,'--out',(Join-Path $PSScriptRoot 'binary.json'))
$groups = @{
    'loading' = @('441b90:44221c','4c6660:4c6a1f','4b9760:4b9a80',
        '474600:4748bf','475700:475b40','4927b0:492ac0','54e249:54e7a2',
        '454c04:454c44','4551cc:45527f','455946:455a3d','45625a:45626a','494044:49411c')
    'support' = @('7310da:731198','4d16de:4d1726','4e3f5f:4e400e',
        '4748a5:474a2e','475490:475600','668370:668530','669f00:66a0fa',
        '54bbbd:54c039','54c039:54c470','247c000:247c02a')
    'parsers' = @('731600:731bd0','4f7719:4f7b00','4c18a0:4c18fd',
        '772bc7:772c5f','46c191:46c5ff','455832:4558b1','45643f:4565c6','54d2c1:54e249')
}
foreach ($name in @('loading','support','parsers')) {
    Invoke-Inspection (@('disasm','--binary',$binary,'--out',
        (Join-Path $PSScriptRoot "$name-disassembly.txt"),'--ranges') + $groups[$name])
}
& $Python (Join-Path $PSScriptRoot 'inspect_assets.py') --client $ClientRoot --scratch $Scratch --out (Join-Path $PSScriptRoot 'assets.json')
if ($LASTEXITCODE -ne 0) { throw "Asset inspection failed: $LASTEXITCODE" }
