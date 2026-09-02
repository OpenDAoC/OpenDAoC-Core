param(
    [ValidateSet('Enable', 'Disable', 'Status')]
    [string]$Action = 'Status',
    [string]$DumpFolder = "$env:LOCALAPPDATA\Blackthorn\crash-dumps"
)

$ErrorActionPreference = 'Stop'
$dumpKey = 'HKCU:\Software\Microsoft\Windows\Windows Error Reporting\LocalDumps\game1127.dll'

if ($Action -eq 'Status') {
    if (-not (Test-Path -LiteralPath $dumpKey)) {
        Write-Output 'Crash dumps are disabled for game1127.dll.'
        exit 0
    }

    Get-ItemProperty -LiteralPath $dumpKey |
        Select-Object DumpFolder, DumpType, DumpCount
    exit 0
}

if ($Action -eq 'Disable') {
    if (Test-Path -LiteralPath $dumpKey) {
        Remove-Item -LiteralPath $dumpKey
    }
    Write-Output 'Crash dumps are disabled for game1127.dll. Existing dump files were not removed.'
    exit 0
}

$resolvedDumpFolder = [System.IO.Path]::GetFullPath($DumpFolder)
New-Item -ItemType Directory -Path $resolvedDumpFolder -Force | Out-Null
New-Item -Path $dumpKey -Force | Out-Null
New-ItemProperty -LiteralPath $dumpKey -Name DumpFolder -PropertyType ExpandString -Value $resolvedDumpFolder -Force | Out-Null
New-ItemProperty -LiteralPath $dumpKey -Name DumpType -PropertyType DWord -Value 2 -Force | Out-Null
New-ItemProperty -LiteralPath $dumpKey -Name DumpCount -PropertyType DWord -Value 5 -Force | Out-Null

Write-Output "Full crash dumps are enabled for game1127.dll in: $resolvedDumpFolder"
Write-Output "Disable with: $($MyInvocation.MyCommand.Name) -Action Disable"
