@echo off
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul
cl /nologo /O2 /EHsc /std:c++17 /LD /MT /W3 cardtimer.cpp /Fe:ltl-cardtimer.dll /link d3d12.lib dxgi.lib dxguid.lib
if errorlevel 1 (echo FAILED: the card timer was not built, app\ltl-cardtimer.dll is still the old one. & exit /b 1)
copy /y ltl-cardtimer.dll ..\app\ltl-cardtimer.dll >nul || (echo FAILED: ltl-cardtimer.dll could not be put in app. & exit /b 1)
