# Builds the camera-flight benchmark and puts what the Test Lab needs in <Into>\RouteBench (Into = a Test Lab's Data\App):
#   ltl-route-bench.dll, the routes, VISE's game profiles (script-host\profiles) and VISE's licence.
# Used for releases and by the GitHub build; needs Rust (stable, MSVC) and Visual Studio's C++ build tools.
param([Parameter(Mandatory = $true)][string]$Into, [string]$TargetDir, [switch]$Watch, [string]$Turn)
$ErrorActionPreference = 'Stop'
# (here, not as the parameter's default: Windows PowerShell 5.1 has no $PSScriptRoot yet while it reads param())
if (-not $TargetDir) { $TargetDir = Join-Path $PSScriptRoot 'target' }
# (cargo writes its progress to stderr: Windows PowerShell 5.1 would take that for an error under 'Stop')
function Invoke-Cargo { $ErrorActionPreference = 'Continue'; & cargo @args 2>&1 | ForEach-Object { "$_" }; if ($LASTEXITCODE -ne 0) { throw "cargo $($args[0]) failed" } }
# -Watch: only for our own tests, never for a Lab that others get: everybody and every vehicle near the camera is written down in
# every flight of a locked route (src/scene/watch.rs), for places/after.py. It costs fps: not for runs that count.
$features = if ($Watch) { '--features', 'watch' } else { @() }
# -Turn <pc-turn.txt>: only on a PC that flies our tests. Its second line says "timed" while a run's fps count: nothing is built then, it waits. Else it
# builds at normal priority, also when started by something that runs low (that took 450 s in place of 46 beside a game). The game beside it then runs slower:
# a run whose fps matter must say "timed", and not start in the middle of a build.
if ($Turn) {
    if (-not (Test-Path -LiteralPath $Turn)) { throw "-Turn: there is no $Turn" }
    while ("$(@(Get-Content -LiteralPath $Turn -TotalCount 2)[1])".Trim() -eq 'timed') { Start-Sleep -Seconds 2 }
    (Get-Process -Id $PID).PriorityClass = 'Normal'
}
$took = [Diagnostics.Stopwatch]::StartNew()
$env:CARGO_TARGET_DIR = $TargetDir
Invoke-Cargo build --release --locked --manifest-path (Join-Path $PSScriptRoot 'Cargo.toml') @features
Invoke-Cargo test --release --locked --manifest-path (Join-Path $PSScriptRoot 'Cargo.toml') @features
$out = Join-Path $Into 'RouteBench'
$profiles = Join-Path $out 'script-host\profiles'
$null = New-Item -ItemType Directory -Force -Path $profiles
Copy-Item (Join-Path $TargetDir 'release\ltl_route_bench.dll') (Join-Path $out 'ltl-route-bench.dll') -Force
Copy-Item (Join-Path $PSScriptRoot 'routes\*.txt') $out -Force
if ($Watch) {
    # (written as it was read: the text is plain, with line feeds)
    Get-ChildItem $out -Filter '*locked.txt' | ForEach-Object {
        $text = [IO.File]::ReadAllText($_.FullName)
        [IO.File]::WriteAllText($_.FullName, ([regex]'(?m)^traffic fixed\r?$').Replace($text, "traffic fixed`nwatch full", 1))
    }
}
Copy-Item (Join-Path $PSScriptRoot 'third-party\vise\profiles\*.json') $profiles -Force
$vise = Join-Path $PSScriptRoot 'third-party\vise'
Set-Content -Path (Join-Path $out 'VISE-LICENSE.txt') -Encoding utf8 -Value ((Get-Content (Join-Path $vise 'SOURCE.txt') -Raw).Trim() + "`r`n`r`n" + (Get-Content (Join-Path $vise 'LICENSE') -Raw))
Get-ChildItem $out -Recurse -File | ForEach-Object { '{0,10}  {1}' -f $_.Length, $_.FullName.Substring($out.Length + 1) }
'built, tested and put there in {0:0} s' -f $took.Elapsed.TotalSeconds
