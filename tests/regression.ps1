param([string]$Executable = (Join-Path $PSScriptRoot '..\src\bin\Lab\Leonida Test Lab.exe'), [string]$App = '')
$ErrorActionPreference = 'Stop'
$folder = Join-Path ([IO.Path]::GetTempPath()) ('ltl-check-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $folder
$copy = Join-Path $folder 'Leonida Test Lab.exe'
Copy-Item -LiteralPath $Executable -Destination $copy
if ($App) { $null = New-Item -ItemType Directory -Path (Join-Path $folder 'Data'); Copy-Item -LiteralPath $App -Destination (Join-Path $folder 'Data\App') -Recurse }   # (the parts a download has beside the program)
# The shared checks first, then those of the window (--selftest window). The rest of --selftest needs a graphics card and the whole download, so it is run on a PC.
$process = $null; $bad = @()   # (both parts always run: what fails in the first says nothing about the second)
try {
    foreach ($check in @(@('--regression', 'regression.txt', 300), @('--selftest window', 'selftest.txt', 420))) {
        $process = Start-Process -FilePath $copy -ArgumentList $check[0] -WorkingDirectory $folder -WindowStyle Hidden -PassThru
        $null = $process.Handle   # (without it the exit code stays empty)
        $in_time = $process.WaitForExit($check[2] * 1000); if (!$in_time) { $process.Kill(); $process.WaitForExit() }
        $said = Join-Path $folder ('Data\Results\Internal\' + $check[1])
        $lines = @(if (Test-Path -LiteralPath $said) { Get-Content -LiteralPath $said })
        $lines
        if (!$in_time) { $bad += "$($check[0]) timed out" }
        elseif ($process.ExitCode -ne 0 -or !$lines -or $lines[-1] -notmatch '^(ALL OK$|\d+ ok \(only the checks)') { $bad += "$($check[0]) failed" }
        $process.Dispose(); $process = $null
    }
    if ($bad) { throw "$($bad -join ', ') in $folder" }
    Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue   # (kept only when a check failed)
} finally {
    if ($process) { $process.Dispose() }
}
