@echo off
rem Builds Leonida Test Lab.exe (needs the .NET SDK: https://dotnet.microsoft.com/download).
cd /d "%~dp0src"
dotnet build -c Release
echo.
echo Built: src\bin\Release\net10.0-windows\Leonida Test Lab.exe
