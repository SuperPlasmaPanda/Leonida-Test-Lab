# Builds capture-window.exe and puts it where the Test Lab looks for it: <Into>\Capture (Into = a Test Lab's Data\App).
# Used for releases and by the GitHub build; needs Rust (stable, MSVC).
param([Parameter(Mandatory = $true)][string]$Into, [string]$TargetDir)
$ErrorActionPreference = 'Stop'
# (here, not as the parameter's default: Windows PowerShell 5.1 has no $PSScriptRoot yet while it reads param())
if (-not $TargetDir) { $TargetDir = Join-Path $PSScriptRoot 'target' }
# (cargo writes its progress to stderr: Windows PowerShell 5.1 would take that for an error under 'Stop')
function Invoke-Cargo { $ErrorActionPreference = 'Continue'; & cargo @args 2>&1 | ForEach-Object { "$_" }; if ($LASTEXITCODE -ne 0) { throw "cargo $($args[0]) failed" } }
$env:CARGO_TARGET_DIR = $TargetDir
Invoke-Cargo build --release --locked --manifest-path (Join-Path $PSScriptRoot 'Cargo.toml')
$out = Join-Path $Into 'Capture'
$null = New-Item -ItemType Directory -Force -Path $out
Copy-Item (Join-Path $TargetDir 'release\capture-window.exe') (Join-Path $out 'capture-window.exe') -Force
Get-ChildItem $out -File | ForEach-Object { '{0,10}  {1}' -f $_.Length, $_.FullName }
