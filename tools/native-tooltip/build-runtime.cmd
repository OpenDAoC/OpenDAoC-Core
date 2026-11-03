@echo off
setlocal
cd /d "%~dp0\..\.."
call tools\native-tooltip\build.cmd
if errorlevel 1 exit /b 1
python tools\export_game1127_tooltips.py
if errorlevel 1 exit /b 1
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars32.bat" >nul
if errorlevel 1 exit /b 1
cl /nologo /std:c++20 /EHsc /O2 /W4 /WX /DWIN32_LEAN_AND_MEAN /DNOMINMAX tools\native-tooltip\runtime_test.cpp /Fe_tmp\native-tooltip-build\runtime_test.exe /Fo_tmp\native-tooltip-build\runtime_test.obj
if errorlevel 1 exit /b 1
cl /nologo /std:c++20 /EHsc /O2 /W4 /WX /DWIN32_LEAN_AND_MEAN /DNOMINMAX tools\native-tooltip\diagnostics_test.cpp /Fe_tmp\native-tooltip-build\diagnostics_test.exe /Fo_tmp\native-tooltip-build\diagnostics_test.obj
if errorlevel 1 exit /b 1
cl /nologo /std:c++20 /EHsc /O2 /W4 /DWIN32_LEAN_AND_MEAN /DNOMINMAX /DUNICODE /D_UNICODE apps\launcher\native\btui-ingame\src\game_launcher_win.cpp /Fe_tmp\native-tooltip-build\btui_game_launcher.exe /Fo_tmp\native-tooltip-build\game_launcher_win.obj
exit /b %errorlevel%
