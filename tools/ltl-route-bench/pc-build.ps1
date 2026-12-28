# The one build script for the test PC, in place of a copy for each version: fetches a commit, builds and tests the flight add-on with its own
# stage.ps1, and leaves <Work>\stage-<Name>\RouteBench ready for series.sh, with commit.txt beside it.
#   powershell -NoProfile -ExecutionPolicy Bypass -File pc-build.ps1 -Commit <commit, or github/<branch>> -Name f63 [-Watch]
# -Work: the folder all of it stays in (nothing goes to C:). Its source folder "one-src" is a checkout of its own that nobody edits; one build at a time,
# the next waits. A build waits while a run's fps count (stage.ps1 -Turn). Ends with 0 only when every test passed.
param([Parameter(Mandatory = $true)][string]$Commit, [Parameter(Mandatory = $true)][ValidatePattern('^[A-Za-z0-9._-]+$')][string]$Name, [switch]$Watch,
      [string]$Work = 'E:\Games\GTA 6\repeatable-traffic\build-tmp', [string]$From = "$Work\looks-src", [string]$Turn = "$Work\..\trial\pc-turn.txt",
      [string]$Repo = 'https://github.com/SuperPlasmaPanda/Leonida-Test-Lab-dev')
$ErrorActionPreference = 'Stop'
$src = "$Work\one-src"; $into = "$Work\stage-$Name"; $log = "$Work\stage-$Name.log"
if (Test-Path -LiteralPath $into) { throw "stage-$Name is there already: another name, please" }
# (git and cargo say how far they are on stderr: Windows PowerShell 5.1 would take that for an error)
function Invoke-Git { $ErrorActionPreference = 'Continue'; $said = & git @args 2>&1 | ForEach-Object { "$_" }; if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' '): $($said -join ' ')" }; $said }
$env:TEMP = $env:TMP = "$Work\lab-temp"; $null = New-Item -ItemType Directory -Force -Path $env:TEMP
$env:CARGO_HOME = "$Work\..\cargo-home"; $env:CARGO_NET_OFFLINE = 'true'; $env:CARGO_BUILD_JOBS = '6'; $env:RUST_TEST_THREADS = '6'
$env:PATH = "$env:USERPROFILE\.cargo\bin;$env:PATH"
$env:GIT_TERMINAL_PROMPT = '0'; $env:GCM_INTERACTIVE = 'never'   # (no window that asks: it would wait for ever)
$one = New-Object Threading.Mutex($false, 'ltl-pc-build')
try { $null = $one.WaitOne() } catch [Threading.AbandonedMutexException] { }   # (the one before was ended halfway: the turn is ours all the same)
# (again: another one may have made it while this one waited)
if (Test-Path -LiteralPath $into) { $one.ReleaseMutex(); throw "stage-$Name is there already: another name, please" }
try {
    if (-not (Test-Path -LiteralPath "$src\.git")) { $null = Invoke-Git -C $From worktree add --detach $src }
    # (straight from GitHub, under a name of its own: the origin of $From is another folder on this PC, and its branches stay as they are)
    $null = Invoke-Git -C $src fetch -q $Repo '+refs/heads/*:refs/remotes/github/*'
    $null = Invoke-Git -C $src checkout -q --force --detach $Commit
    $is = "$(Invoke-Git -C $src log -1 '--format=%h %s')"; $is
    $stage = "$src\tools\ltl-route-bench\stage.ps1"; $more = @{}
    if ($Watch) { $more.Watch = $true }
    if ((Get-Command $stage).Parameters.ContainsKey('Turn')) { $more.Turn = $Turn }
    else { while ("$(@(Get-Content -LiteralPath $Turn -TotalCount 2)[1])".Trim() -eq 'timed') { Start-Sleep -Seconds 2 } }   # (older commits don't know it)
    & $stage -Into $into -TargetDir "$Work\one-target" @more *> $log
    Set-Content -LiteralPath "$into\commit.txt" -Encoding ascii -Value $is
    Select-String -LiteralPath $log -Pattern '^test result|^built, tested' | ForEach-Object { $_.Line }
    "stage-$Name is ready: $((Get-FileHash -LiteralPath "$into\RouteBench\ltl-route-bench.dll").Hash.Substring(0, 8).ToLower())"
} catch {
    # (a folder that is only half there must not be flown)
    if (Test-Path -LiteralPath $into) { Rename-Item -LiteralPath $into "failed-$Name-$(Get-Date -Format HHmmss)" }
    "FAILED: $_"
    if (Test-Path -LiteralPath $log) { Select-String -LiteralPath $log -Pattern '^error|FAILED|panicked' | Select-Object -First 10 | ForEach-Object { $_.Line } }
    exit 1
} finally { $one.ReleaseMutex() }
