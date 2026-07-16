$ErrorActionPreference = "Stop"

$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Out = Join-Path $Root "bin\x86"
New-Item -ItemType Directory -Force -Path $Out | Out-Null

$VcVarsCandidates = @(
    "${env:ProgramFiles}\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvarsall.bat",
    "${env:ProgramFiles}\Microsoft Visual Studio\18\Insiders\VC\Auxiliary\Build\vcvarsall.bat",
    "${env:ProgramFiles}\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvarsall.bat",
    "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvarsall.bat",
    "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvarsall.bat"
)

$VcVars = $VcVarsCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (!$VcVars) {
    throw "Could not find vcvarsall.bat. Checked: $($VcVarsCandidates -join ', ')"
}

$Cmd = @"
call "$VcVars" x86
cd /d "$Root"
cl /nologo /std:c++17 /EHsc /O2 /MT /W4 /LD specini_dispatch.cpp /link user32.lib /OUT:"$Out\specini_dispatch_v2.dll" /PDB:"$Out\specini_dispatch_v2.pdb" /IMPLIB:"$Out\specini_dispatch_v2.lib"
"@

$Bat = Join-Path $Out "build.bat"
Set-Content -LiteralPath $Bat -Value $Cmd -Encoding ASCII
cmd.exe /c "`"$Bat`""
if ($LASTEXITCODE -ne 0) {
    throw "specini_dispatch x86 build failed with exit code $LASTEXITCODE"
}
