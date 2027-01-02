# The Windows checks of a joined version on a PC (tools/together/together.py here makes the folder this lies in). No game starts. About 5 minutes, untimed.
# Everything stays in this folder. Its answer is the last line of windows-checks.txt: ALL GOOD, or what failed.
$ErrorActionPreference = 'Stop'; $here = $PSScriptRoot; $said = Join-Path $here 'windows-checks.txt'
$env:TEMP = $env:TMP = Join-Path $here 'temp'; $null = New-Item -ItemType Directory -Force -Path $env:TEMP
try {
    if (!(Test-Path "$here\with-checks.exe")) { Expand-Archive "$here\with-checks.zip" $here }
    & "$here\regression.ps1" -Executable "$here\with-checks.exe" -App "$here\App" *>&1 | Out-File -Encoding utf8 $said
    'ALL GOOD' | Out-File -Append -Encoding utf8 $said
} catch { "FAILED: $_" | Out-File -Append -Encoding utf8 $said }
Get-Content $said | Select-String '^FAIL|^ALL|timed out' | ForEach-Object { $_.Line }
