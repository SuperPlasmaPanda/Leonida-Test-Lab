# Builds capture-window.exe and puts it where the Test Lab looks for it: <Into>\Capture (Into = a Test Lab's Data\App).
# Used for releases and by the GitHub build; needs Rust (stable, MSVC).
param([Parameter(Mandatory = $true)][string]$Into, [string]$TargetDir)
$ErrorActionPreference = 'Stop'
# (here, not as the parameter's default: Windows PowerShell 5.1 has no $PSScriptRoot yet while it reads param())
if (-not $TargetDir) { $TargetDir = Join-Path $PSScriptRoot 'target' }
# (cargo writes its progress to stderr: Windows PowerShell 5.1 would take that for an error under 'Stop')
function Invoke-Cargo { $ErrorActionPreference = 'Continue'; & cargo @args 2>&1 | ForEach-Object { "$_" }; if ($LASTEXITCODE -ne 0) { throw "cargo $($args[0]) failed" } }
$env:CARGO_TARGET_DIR = $TargetDir
# (details.rc: whose program it is and what for, which Windows and virus scanners show. Put into it by Windows' own tool for that)
$rc = Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin\10.*\x64\rc.exe') | Sort-Object FullName | Select-Object -Last 1
if (-not $rc) { throw 'rc.exe is missing: it comes with the Windows SDK' }
$sdk = Join-Path ${env:ProgramFiles(x86)} ('Windows Kits\10\Include\' + $rc.Directory.Parent.Name)
$null = New-Item -ItemType Directory -Force -Path $TargetDir; $details = Join-Path $TargetDir 'details.res'
& $rc.FullName /nologo /i (Join-Path $sdk 'um') /i (Join-Path $sdk 'shared') /fo $details (Join-Path $PSScriptRoot 'details.rc'); if ($LASTEXITCODE -ne 0) { throw 'rc.exe failed' }
# (Microsoft's C library goes into the program: a PC without its "Visual C++" download, which many games bring, could not start it.
#  For this build alone: the camera flight is built the usual way.)
$flags = $env:RUSTFLAGS
try { $env:RUSTFLAGS = '-C target-feature=+crt-static'; Invoke-Cargo rustc --release --locked --bin capture-window --manifest-path (Join-Path $PSScriptRoot 'Cargo.toml') '--' '-C' "link-arg=$details" } finally { $env:RUSTFLAGS = $flags }
$built = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $TargetDir 'release\capture-window.exe')))
if ($built -match 'VCRUNTIME140') { throw 'capture-window.exe asks for the Visual C++ download (VCRUNTIME140.dll): many PCs do not have it' }
if ((Get-Item (Join-Path $TargetDir 'release\capture-window.exe')).VersionInfo.ProductName -ne 'Leonida Test Lab') { throw 'capture-window.exe lacks its details (details.rc)' }
$out = Join-Path $Into 'Capture'
$null = New-Item -ItemType Directory -Force -Path $out
Copy-Item (Join-Path $TargetDir 'release\capture-window.exe') (Join-Path $out 'capture-window.exe') -Force
Get-ChildItem $out -File | ForEach-Object { '{0,10}  {1}' -f $_.Length, $_.FullName }
