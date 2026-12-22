# Builds the camera-flight benchmark and puts what the Test Lab needs in <Into>\RouteBench (Into = a Test Lab's Data\App):
#   ltl-route-bench.dll, the routes, VISE's game profiles (script-host\profiles) and VISE's licence.
# Used for releases and by the GitHub build; needs Rust (stable, MSVC) and Visual Studio's C++ build tools.
param([Parameter(Mandatory = $true)][string]$Into, [string]$TargetDir)
$ErrorActionPreference = 'Stop'
# (here, not as the parameter's default: Windows PowerShell 5.1 has no $PSScriptRoot yet while it reads param())
if (-not $TargetDir) { $TargetDir = Join-Path $PSScriptRoot 'target' }
# (cargo writes its progress to stderr: Windows PowerShell 5.1 would take that for an error under 'Stop')
function Invoke-Cargo { $ErrorActionPreference = 'Continue'; & cargo @args 2>&1 | ForEach-Object { "$_" }; if ($LASTEXITCODE -ne 0) { throw "cargo $($args[0]) failed" } }
$env:CARGO_TARGET_DIR = $TargetDir
Invoke-Cargo build --release --locked --manifest-path (Join-Path $PSScriptRoot 'Cargo.toml')
Invoke-Cargo test --release --locked --manifest-path (Join-Path $PSScriptRoot 'Cargo.toml')
$out = Join-Path $Into 'RouteBench'
$profiles = Join-Path $out 'script-host\profiles'
$null = New-Item -ItemType Directory -Force -Path $profiles
Copy-Item (Join-Path $TargetDir 'release\ltl_route_bench.dll') (Join-Path $out 'ltl-route-bench.dll') -Force
Copy-Item (Join-Path $PSScriptRoot 'routes\*.txt') $out -Force
Copy-Item (Join-Path $PSScriptRoot 'third-party\vise\profiles\*.json') $profiles -Force
$vise = Join-Path $PSScriptRoot 'third-party\vise'
Set-Content -Path (Join-Path $out 'VISE-LICENSE.txt') -Encoding utf8 -Value ((Get-Content (Join-Path $vise 'SOURCE.txt') -Raw).Trim() + "`r`n`r`n" + (Get-Content (Join-Path $vise 'LICENSE') -Raw))
Get-ChildItem $out -Recurse -File | ForEach-Object { '{0,10}  {1}' -f $_.Length, $_.FullName.Substring($out.Length + 1) }
