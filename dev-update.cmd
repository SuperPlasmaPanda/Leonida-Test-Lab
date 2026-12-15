@echo off
setlocal
rem Build (0 warnings), run --selftest in a scratch copy, and optionally deploy to the live Lab (--deploy).
set "REPO=%~dp0"
set "EXE=%REPO%src\bin\Release\net48\Leonida Test Lab.exe"
set "SCRATCH=%REPO%..\scratch"
set "TESTDIR=%SCRATCH%\selftest-dev"
if "%LTL_LIVE_DIR%"=="" set "LTL_LIVE_DIR=%REPO%..\..\Leonida Test Lab"
set "LIVE_REQ=%LTL_LIVE_DIR%\Data\Results\Internal\agent-requests"

echo [1/3] Building Release (warnings as errors)...
pushd "%REPO%src"
dotnet build -c Release /p:TreatWarningsAsErrors=true
if errorlevel 1 (
    popd
    echo FAILED: build error or warning.
    exit /b 1
)
popd

echo [2/3] Running --selftest in scratch copy...
if exist "%TESTDIR%" rmdir /s /q "%TESTDIR%"
mkdir "%TESTDIR%" >nul
copy /y "%EXE%" "%TESTDIR%\Leonida Test Lab.exe" >nul
if exist "%REPO%tests" xcopy /e /i /q /y "%REPO%tests" "%TESTDIR%\tests" >nul
pushd "%TESTDIR%"
"Leonida Test Lab.exe" --selftest
set "RC=%ERRORLEVEL%"
popd
if not "%RC%"=="0" (
    echo FAILED: --selftest exited with %RC%.
    type "%TESTDIR%\Data\Results\Internal\selftest.txt" 2>nul
    exit /b %RC%
)
findstr /c:"ALL OK" "%TESTDIR%\Data\Results\Internal\selftest.txt" >nul
if errorlevel 1 (
    echo FAILED: selftest.txt does not contain ALL OK.
    exit /b 1
)
echo Selftest: ALL OK.

if /i not "%~1"=="--deploy" (
    echo [3/3] Done. Pass --deploy to update the running Test Lab.
    exit /b 0
)

echo [3/3] Deploying to running Test Lab...
set "UPDDIR=%SCRATCH%\update-dev"
if not exist "%UPDDIR%" mkdir "%UPDDIR%" >nul
copy /y "%EXE%" "%UPDDIR%\Leonida Test Lab.exe" >nul
if not exist "%LIVE_REQ%" (
    echo Live Lab agent-requests folder not found: %LIVE_REQ%
    exit /b 1
)
set "UPDEXE=%UPDDIR%\Leonida Test Lab.exe"
powershell -NoProfile -Command "$r = @{ action = 'restart'; data = @{ with = (Resolve-Path '%UPDEXE%').Path } } | ConvertTo-Json -Compress; [IO.File]::WriteAllText('%LIVE_REQ%\upd-dev.json', $r)"
echo Restart request written. Check agent-log.txt to confirm.
exit /b 0
