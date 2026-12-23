@echo off
rem Builds Leonida Test Lab.exe (needs the .NET SDK: https://dotnet.microsoft.com/download).
cd /d "%~dp0src"
dotnet publish Ltl.App.Wpf -c Release
if errorlevel 1 (echo FAILED: nothing was built. & exit /b 1)
echo.
echo Built: src\bin\Lab\Leonida Test Lab.exe
