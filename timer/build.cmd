@echo off
pushd "%~dp0"
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul
rem (details.rc: whose file it is and what it is for, shown by Windows and by virus scanners)
rc /nologo details.rc
cl /nologo /O2 /EHsc /std:c++17 /LD /MT /W3 cardtimer.cpp details.res /Fe:ltl-cardtimer.dll /link d3d12.lib dxgi.lib dxguid.lib
if errorlevel 1 (echo FAILED: the card timer was not built, app\ltl-cardtimer.dll is still the old one. & exit /b 1)
copy /y ltl-cardtimer.dll ..\app\ltl-cardtimer.dll >nul || (echo FAILED: ltl-cardtimer.dll could not be put in app. & exit /b 1)
rem What it was built from: the GitHub build and tools\pack-windows refuse a DLL whose source has changed since.
cd ..
git hash-object timer/cardtimer.cpp timer/crumbs.h timer/hook.h timer/picture.h timer/vtable.h timer/details.rc app/ltl-cardtimer.dll > timer\built-from.txt || (echo FAILED: timer\built-from.txt was not written. & exit /b 1)
popd
