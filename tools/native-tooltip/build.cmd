@echo off
setlocal
cd /d "%~dp0\..\.."
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars32.bat" >nul
if errorlevel 1 exit /b 1
if not exist "_tmp\native-tooltip-build" mkdir "_tmp\native-tooltip-build"
cl /nologo /O2 /GS- /GR- /Zl /W4 /WX /c tools\native-tooltip\payload.cpp /Fo_tmp\native-tooltip-build\payload.obj
if errorlevel 1 exit /b 1
link /nologo /nodefaultlib /machine:x86 /fixed /dynamicbase:no /safeseh:no /base:0x4000000 /entry:PayloadEntry /subsystem:windows /out:_tmp\native-tooltip-build\payload.exe _tmp\native-tooltip-build\payload.obj
if errorlevel 1 exit /b 1
exit /b %errorlevel%
