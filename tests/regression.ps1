param([string]$Executable = (Join-Path $PSScriptRoot '..\src\bin\Lab\Leonida Test Lab.exe'))
$ErrorActionPreference = 'Stop'
$folder = Join-Path ([IO.Path]::GetTempPath()) ('ltl-check-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $folder
$copy = Join-Path $folder 'Leonida Test Lab.exe'
Copy-Item -LiteralPath $Executable -Destination $copy
$process = Start-Process -FilePath $copy -ArgumentList '--regression' -WorkingDirectory $folder -WindowStyle Hidden -PassThru
try {
    if (!$process.WaitForExit(120000)) { $process.Kill(); throw 'Regression checks timed out' }
    $lines = Get-Content -LiteralPath (Join-Path $folder 'Data\Results\Internal\regression.txt')
    $lines
    if ($process.ExitCode -ne 0 -or $lines[-1] -ne 'ALL OK') { throw "Regression failure in $folder" }
    Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue   # (kept only when a check failed)
} finally {
    $process.Dispose()
}
