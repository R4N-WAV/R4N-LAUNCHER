# One upgrade path on a clean Windows machine: the shipped launcher -From, a made-up profile, then this build over it,
# twice. Checks the program, its shortcuts and its one Apps & Features entry, every prompt and setting, the window
# rules, and compares start-up and idle with the shipped version on this same machine.
# -From clean: a first installation. Windows PowerShell 5.1. Output: <Out>\*.txt, *.json, *.png
param([Parameter(Mandatory)] [string] $From, [Parameter(Mandatory)] [string] $Setup, [Parameter(Mandatory)] [string] $Version, [Parameter(Mandatory)] [string] $FileVersion,
      [Parameter(Mandatory)] [string] $Out, [int] $WarmRuns = 20, [int] $IdleSeconds = 120)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
$log = Join-Path $Out "upgrade-$From.txt"
function Say($t) { Write-Host $t; Add-Content $log $t -Encoding UTF8 }
$silent = '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'
$new = "$env:LOCALAPPDATA\Programs\4 Audio\Launcher\4 Audio Launcher.exe"
$data = "$env:LOCALAPPDATA\4 Audio\Launcher"; $oldData = "$env:LOCALAPPDATA\R4N\Launcher"
$snap = Join-Path $env:TEMP 'profile-snapshot.json'

function Install($file) { $p = Start-Process $file -ArgumentList $silent -Wait -PassThru; if ($p.ExitCode -ne 0) { throw "$file ended with $($p.ExitCode)" } }
function Run-Once($exe, $name) {
  $m = Join-Path $Out "$name.json"; if (Test-Path $m) { Remove-Item $m }
  $env:R4N_LAUNCHER_METRICS = $m
  $l = Start-Process $exe -PassThru
  for ($i = 0; $i -lt 360 -and -not (Test-Path $m); $i++) { Start-Sleep -Milliseconds 500 }
  Start-Sleep -Seconds 1
  if (-not (Test-Path $m)) { throw "$name did not report ready" }
  $l.CloseMainWindow() | Out-Null; if (-not $l.WaitForExit(15000)) { throw "$name did not close" }
  return Get-Content $m -Raw | ConvertFrom-Json
}
function Run-Python { python.exe @args; if ($LASTEXITCODE -ne 0) { throw "python $($args[0]) $($args[1]) failed" } }

if ($From -ne 'clean') {
  $old = Get-ChildItem old\*.exe
  if (@($old).Count -ne 1) { throw 'expected one shipped setup' }
  Say "shipped $From, SHA-256 $((Get-FileHash $old.FullName -Algorithm SHA256).Hash)"
  Install $old.FullName
  $oldExe = @("$env:LOCALAPPDATA\Programs\R4N Launcher\R4N Launcher.exe", $new) | Where-Object { Test-Path $_ } | Select-Object -First 1
  Run-Once $oldExe "run-$From-first" | Out-Null
  $src = if (Test-Path "$data\prompts.db") { $data } else { $oldData }
  Run-Python ci\profile.py seed $src $snap
  Run-Once $oldExe "run-$From-seeded" | Out-Null
  Run-Python ci\profile.py settle $src $snap        # the shipped version itself leaves the seed alone, but for its window size
  $window = (Get-Content $snap -Raw -Encoding UTF8 | ConvertFrom-Json).settings
  & .\ci\measure.ps1 -Exe $oldExe -Out (Join-Path $Out "measure-$From") -BaselineOnly -WarmRuns $WarmRuns -SettleSeconds 30 -IdleSeconds $IdleSeconds | Out-Null
}

foreach ($round in 1, 2) {
  Install $Setup
  $v = (Get-Item $new).VersionInfo
  Say "round ${round}: installed ProductVersion $($v.ProductVersion), FileVersion $($v.FileVersion), ProductName $($v.ProductName)"
  if ($v.ProductVersion -notlike "$Version*" -or $v.FileVersion -ne $FileVersion -or $v.ProductName -ne '4 Audio Launcher') { throw 'wrong version resources' }
  foreach ($gone in "$env:LOCALAPPDATA\Programs\R4N Launcher\R4N Launcher.exe", "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\R4N Launcher.lnk") { if (Test-Path $gone) { throw "left behind: $gone" } }
  $lnk = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\4 Audio Launcher.lnk"
  $target = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk).TargetPath
  if ($target -ne $new) { throw "the Start menu entry opens $target" }
  $keys = @(Get-ChildItem HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall | ForEach-Object { Get-ItemProperty $_.PSPath } | Where-Object { $_.DisplayName -like '*Launcher*' })
  if ($keys.Count -ne 1 -or $keys[0].DisplayName -ne '4 Audio Launcher' -or $keys[0].DisplayVersion -ne $Version -or $keys[0].PSChildName -ne '{3F6A2C1E-8B47-4D2A-9E5B-7C1D4F8A2B60}_is1') {
    throw "Apps & Features: $(($keys | ForEach-Object { "$($_.PSChildName) $($_.DisplayName) $($_.DisplayVersion)" }) -join '; ')" }
  Say "round ${round}: one Apps & Features entry, $($keys[0].DisplayName) $($keys[0].DisplayVersion); Start menu opens the new program"
  $m = Run-Once $new "run-$Version-over-$From-$round"
  Say "round ${round}: reports $($m.version), window $($m.windowState), restore $($m.normal), view '$($m.view)', $($m.entries) entries"
  if ($m.version -ne $Version) { throw "the launcher calls itself $($m.version)" }
  if ($m.windowState -ne 'Maximized') { throw 'it did not open maximized' }
  if ($From -ne 'clean') {
    Run-Python ci\profile.py verify $data $snap
    if (Test-Path $oldData) { throw 'the old data folder is still there' }
    $view = Get-Content "$data\library-view.json" -Raw | ConvertFrom-Json
    # 2.0 had applied the placement policy already, before this profile was written
    if ($From -like '1.*' -and ($view.placement -ne 1 -or $view.previousWindow[0] -ne $window.windowWidth -or $view.previousWindow[1] -ne $window.windowHeight)) { throw 'the old window size was not kept as a record' }
    Say "round ${round}: profile exact; the restore size is $($m.normal)"
  }
}
& .\ci\measure.ps1 -Exe $new -Out (Join-Path $Out "measure-$Version") -BaselineOnly -WarmRuns $WarmRuns -SettleSeconds 30 -IdleSeconds $IdleSeconds | Out-Null
if ($From -ne 'clean') {
  $a = Get-Content (Join-Path $Out "measure-$From\metrics.json") -Raw | ConvertFrom-Json; $b = Get-Content (Join-Path $Out "measure-$Version\metrics.json") -Raw | ConvertFrom-Json
  $rows = "| Same machine, same profile (500 prompts) | $From | $Version |", '|---|---|---|'
  foreach ($k in 'firstFrameMedianMs', 'firstFrameP95Ms', 'catalogReadyMedianMs', 'catalogReadyP95Ms') { $rows += "| warm $k | $($a.warm.$k) | $($b.warm.$k) |" }
  foreach ($s in 'idleVisible', 'idleMinimized') { foreach ($k in 'cpuPercentOfOneCore', 'privateMiBMedian', 'workingSetMiBMedian') { $rows += "| $s $k | $($a.$s.$k) | $($b.$s.$k) |" } }
  $rows += "| installed MiB | $($a.installedMiB) | $($b.installedMiB) |"
  $rows | Set-Content (Join-Path $Out "compare-$From.md") -Encoding UTF8
  $rows | ForEach-Object { Write-Host $_ }
}
Say 'passed'
