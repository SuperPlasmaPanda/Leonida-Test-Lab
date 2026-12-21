@echo off
rem The same test as on Linux: the test game full screen at 1440p on the RTX, three loads, three times each (about 3 minutes).
rem PresentMon (the Test Lab's own copy) needs administrator rights to see the frames: Windows asks once.
rem Nothing is installed, changed or sent. The results are the .csv files in the "results" folder beside this file.
net session >nul 2>&1 || (powershell -NoProfile -Command "Start-Process -Verb RunAs -FilePath '%~f0'" & exit /b)
cd /d "%~dp0"
set "PM=%~d0\Games\GTA 6\Leonida Test Lab\Data\App\PresentMon\PresentMon-2.6.0-x64.exe"
if not exist "%PM%" (echo PresentMon was not found: "%PM%" & pause & exit /b 1)
if not exist results mkdir results
if not exist cache mkdir cache
set TESTGAME_CARD=NVIDIA
set TESTGAME_WIDTH=2560
set TESTGAME_HEIGHT=1440
set TESTGAME_FULLSCREEN=1
set TESTGAME_PASSES=1
set TESTGAME_AUTOSTART=1
set TESTGAME_COMPILE_S=1
set TESTGAME_LOAD_MB=300
set TESTGAME_PRESENT=0
set "TESTGAME_CACHE_DIR=%~dp0cache"
echo Leave the mouse and keyboard alone until this window says it is done. The game must be on the 1440p monitor, set as the main display.
for %%R in (1 2 3) do for %%T in (14000000 6000000 20000) do (
  set TESTGAME_TURNS=%%T
  call :one %%T %%R
)
powershell -NoProfile -Command "Get-CimInstance Win32_VideoController | Select-Object Name,DriverVersion,CurrentHorizontalResolution,CurrentVerticalResolution,CurrentRefreshRate | Format-List" > results\pc.txt
echo Done. The results are in "%~dp0results".
pause
exit /b
:one
echo load %1, run %2 of 3
start "" /b testgame.exe run none --execute > results\%1-%2-game.txt 2>&1
timeout /t 6 /nobreak >nul
"%PM%" --process_name testgame.exe --output_file "results\%1-%2.csv" --timed 7 --terminate_after_timed --no_console_stats --stop_existing_session --session_name LeonidaCrossCard > results\%1-%2-presentmon.txt 2>&1
taskkill /im testgame.exe /f >nul 2>&1
timeout /t 2 /nobreak >nul
exit /b
