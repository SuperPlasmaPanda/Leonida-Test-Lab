@echo off
setlocal
rem Build (0 warnings), run --selftest in a scratch copy, and optionally deploy to the live Lab (--deploy).
rem Every step checks its own result and says what failed. Programs are started by their full path: where
rem NoDefaultCurrentDirectoryInExePath is set (as in agent shells), cmd does not look in the current folder,
rem so a bare "Leonida Test Lab.exe" after pushd was "not recognized" (error 9009) though the copy was there.
set "REPO=%~dp0"
set "EXE=%REPO%src\bin\Lab\Leonida Test Lab.exe"
set "SCRATCH=%REPO%..\scratch"
set "TESTDIR=%SCRATCH%\selftest-dev"
set "TESTEXE=%TESTDIR%\Leonida Test Lab.exe"
set "SELFTXT=%TESTDIR%\Data\Results\Internal\selftest.txt"
set "CAPSTAGE=%REPO%tools\ltl-capture\stage.ps1"
set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if "%LTL_LIVE_DIR%"=="" set "LTL_LIVE_DIR=%REPO%..\..\Leonida Test Lab"
set "LIVE_REQ=%LTL_LIVE_DIR%\Data\Results\Internal\agent-requests"

echo [1/3] Building Release (warnings as errors)...
pushd "%REPO%src" || (echo FAILED: cannot enter %REPO%src. & exit /b 1)
dotnet publish Ltl.App.Wpf -c Release /p:TreatWarningsAsErrors=true
if errorlevel 1 (
    popd
    echo FAILED: build error or warning.
    exit /b 1
)
popd
if not exist "%EXE%" (
    echo FAILED: the build reported success but there is no "%EXE%".
    exit /b 1
)

echo [2/3] Running --selftest in scratch copy...
if exist "%TESTDIR%" rmdir /s /q "%TESTDIR%"
if exist "%TESTDIR%" (
    echo FAILED: could not delete the old "%TESTDIR%": a file in it is in use. Close what uses it ^(an earlier self-test still running?^).
    exit /b 1
)
mkdir "%TESTDIR%" || (echo FAILED: could not create "%TESTDIR%". & exit /b 1)
copy /y "%EXE%" "%TESTEXE%" >nul || (echo FAILED: could not copy the program to "%TESTEXE%". & exit /b 1)
if not exist "%TESTEXE%" (
    echo FAILED: copy reported success but "%TESTEXE%" is not there.
    exit /b 1
)
if exist "%REPO%tests" (
    xcopy /e /i /q /y "%REPO%tests" "%TESTDIR%\tests" >nul || (echo FAILED: could not copy the tests folder to "%TESTDIR%\tests". & exit /b 1)
)
if exist "%REPO%app" (
    xcopy /e /i /q /y "%REPO%app" "%TESTDIR%\Data\App" >nul || (echo FAILED: could not copy the app folder to "%TESTDIR%\Data\App". & exit /b 1)
)
if exist "%REPO%tools\ltl-route-bench\routes" (
    xcopy /e /i /q /y "%REPO%tools\ltl-route-bench\routes" "%TESTDIR%\Data\App\RouteBench" >nul || (echo FAILED: could not copy routes to "%TESTDIR%\Data\App\RouteBench". & exit /b 1)
)
rem The window capture tool, as a release has it in Data\App\Capture (the self-test's "capture tool:" line).
"%PS%" -NoProfile -ExecutionPolicy Bypass -File "%CAPSTAGE%" -Into "%TESTDIR%\Data\App" || (echo FAILED: building or copying the capture tool ^(tools\ltl-capture\stage.ps1^) failed, see above. & exit /b 1)
if not exist "%TESTDIR%\Data\App\Capture\capture-window.exe" (
    echo FAILED: stage.ps1 ran but "%TESTDIR%\Data\App\Capture\capture-window.exe" is not there.
    exit /b 1
)
pushd "%TESTDIR%" || (echo FAILED: cannot enter "%TESTDIR%". & exit /b 1)
"%TESTEXE%" --selftest
set "RC=%ERRORLEVEL%"
popd
if not "%RC%"=="0" (
    echo FAILED: --selftest exited with %RC%.
    if exist "%SELFTXT%" (type "%SELFTXT%") else (echo ^(no selftest.txt was written^))
    exit /b %RC%
)
if not exist "%SELFTXT%" (
    echo FAILED: --selftest exited with 0 but wrote no "%SELFTXT%".
    exit /b 1
)
findstr /c:"ALL OK" "%SELFTXT%" >nul
if errorlevel 1 (
    echo FAILED: selftest.txt does not contain ALL OK:
    type "%SELFTXT%"
    exit /b 1
)
findstr /c:"capture tool: True" "%SELFTXT%" >nul
if errorlevel 1 (
    echo FAILED: the self-test did not find the capture tool in its Data\App\Capture:
    findstr /c:"capture tool:" "%SELFTXT%"
    exit /b 1
)
echo Selftest: ALL OK ^(capture tool: True^).

if /i not "%~1"=="--deploy" (
    echo [3/3] Done. Pass --deploy to update the running Test Lab.
    exit /b 0
)

echo [3/3] Deploying to running Test Lab...
if not exist "%LIVE_REQ%" (
    echo FAILED: live Lab agent-requests folder not found: %LIVE_REQ%
    exit /b 1
)
"%PS%" -NoProfile -ExecutionPolicy Bypass -File "%CAPSTAGE%" -Into "%LTL_LIVE_DIR%\Data\App" || (echo FAILED: putting the capture tool in "%LTL_LIVE_DIR%\Data\App\Capture" failed, see above ^(in use by a run?^). & exit /b 1)
if not exist "%LTL_LIVE_DIR%\Data\App\Capture\capture-window.exe" (
    echo FAILED: "%LTL_LIVE_DIR%\Data\App\Capture\capture-window.exe" is not there after stage.ps1.
    exit /b 1
)
set "UPDDIR=%SCRATCH%\update-dev"
if not exist "%UPDDIR%" mkdir "%UPDDIR%" || (echo FAILED: could not create "%UPDDIR%". & exit /b 1)
set "UPDEXE=%UPDDIR%\Leonida Test Lab.exe"
copy /y "%EXE%" "%UPDEXE%" >nul || (echo FAILED: could not copy the program to "%UPDEXE%" ^(in use?^). & exit /b 1)
"%PS%" -NoProfile -Command "$ErrorActionPreference='Stop'; $r = @{ action = 'restart'; data = @{ with = (Resolve-Path '%UPDEXE%').Path } } | ConvertTo-Json -Compress; [IO.File]::WriteAllText('%LIVE_REQ%\upd-dev.json', $r)" || (echo FAILED: could not write the restart request to "%LIVE_REQ%". & exit /b 1)
echo Restart request written. Check agent-log.txt to confirm.
exit /b 0
