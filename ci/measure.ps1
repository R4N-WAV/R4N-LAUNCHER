# Measures the INSTALLED, packaged R4N Launcher (Release, self-contained) on this machine, following the
# protocol in R4N_Launcher_Engineering_Guide.md section 6, and takes screenshots for review.
# Windows PowerShell 5.1 (UI Automation). Output: <Out>\metrics.json, <Out>\metrics.md, <Out>\*.png
param(
  [Parameter(Mandatory)] [string] $Exe,
  [Parameter(Mandatory)] [string] $Out,
  [int] $WarmRuns = 10,
  [int] $IdleSeconds = 300,
  [int] $SettleSeconds = 60
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@

function Start-Launcher([string] $metrics) {
  if (Test-Path $metrics) { Remove-Item $metrics }
  $env:R4N_LAUNCHER_METRICS = $metrics
  $p = Start-Process -FilePath $Exe -PassThru
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while (-not (Test-Path $metrics)) {
    if ($sw.Elapsed.TotalSeconds -gt 180) {
      Write-Host "---- launcher did not report ready; diagnostics ----"
      $p.Refresh(); Write-Host "process exited: $($p.HasExited) $(if ($p.HasExited) { 'code ' + $p.ExitCode })"
      $logf = "$env:LOCALAPPDATA\R4N\Launcher\logs\launcher.log"
      if (Test-Path $logf) { Get-Content $logf -Tail 80 } else { Write-Host "no launcher.log" }
      $crash = "$env:LOCALAPPDATA\R4N\Launcher\logs\crash.log"
      if (Test-Path $crash) { Get-Content $crash -Tail 60 }
      if (-not $p.HasExited) {
        Save-Window $p (Join-Path $Out 'stuck.png')
        $root = [System.Windows.Automation.AutomationElement]::RootElement
        $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $p.Id
        foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $cond)) {
          Write-Host "window: $($w.Current.Name)"
          foreach ($t in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            if ($t.Current.Name) { Write-Host "   $($t.Current.ControlType.ProgrammaticName): $($t.Current.Name)" }
          }
        }
      }
      Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-5) } -ErrorAction SilentlyContinue |
        Where-Object { $_.ProviderName -in @('.NET Runtime', 'Application Error') } | Select-Object -First 3 | ForEach-Object { $_.Message }
      throw "launcher did not report ready within 180 s"
    }
    Start-Sleep -Milliseconds 100
  }
  Start-Sleep -Milliseconds 200
  $m = Get-Content $metrics -Raw | ConvertFrom-Json
  $p.Refresh()
  return @{ Process = $p; Metrics = $m }
}

function Stop-Launcher($p) {
  $p.CloseMainWindow() | Out-Null
  if (-not $p.WaitForExit(15000)) { throw "launcher did not exit within 15 s after its window was closed" }
}

function Save-Window($p, [string] $file) {
  [W]::SetCursorPos(2000, 2000) | Out-Null   # no hover state or tooltip in the picture
  $p.Refresh()
  $h = $p.MainWindowHandle
  [W]::SetForegroundWindow($h) | Out-Null
  Start-Sleep -Milliseconds 900
  $r = New-Object W+RECT
  [W]::GetWindowRect($h, [ref] $r) | Out-Null
  $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  # the pixels on screen (PrintWindow can return regions WPF has not repainted since a resize)
  $g.CopyFromScreen($r.L, $r.T, 0, 0, $bmp.Size)
  $g.Dispose()
  $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

function Find-Element($p, [string] $name, [int] $tries = 50) {
  $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
  $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
  for ($i = 0; $i -lt $tries; $i++) {
    $e = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($e) { return $e }
    Start-Sleep -Milliseconds 200
  }
  return $null
}

function Invoke-Element($e) {
  $ip = $null
  if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $ip)) { $ip.Invoke(); return $true }
  $tp = $null
  if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref] $tp)) { $tp.Toggle(); return $true }
  return $false
}

# a real mouse click (the prompt list reacts to clicks on an already-selected row, which UIA selection cannot do)
function Click-Element($e) {
  $r = $e.Current.BoundingRectangle
  [W]::SetCursorPos([int]($r.X + [math]::Min(40, $r.Width / 2)), [int]($r.Y + $r.Height / 2)) | Out-Null
  Start-Sleep -Milliseconds 120
  [W]::mouse_event(0x2, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 40; [W]::mouse_event(0x4, 0, 0, 0, [IntPtr]::Zero)
}

function Set-Text($e, [string] $text) {
  $vp = $null
  if ($e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref] $vp)) { $vp.SetValue($text) }
}

function Get-Text($e) {
  $vp = $null
  if ($e -and $e.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref] $vp)) { return $vp.Current.Value }
  return $null
}

function Focused-Name { $f = [System.Windows.Automation.AutomationElement]::FocusedElement; if ($f) { $f.Current.Name } else { "" } }

function Visible($p, [string] $name) {
  $e = Find-Element $p $name 5
  return ($null -ne $e) -and (-not $e.Current.IsOffscreen)
}

function Select-Element($e) {
  $sp = $null
  if ($e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $sp)) { $sp.Select() }
}

# CPU seconds of the launcher and every process it started (installers excluded: they belong to the products)
function Get-TreeCpu([int] $rootId) {
  $all = Get-CimInstance Win32_Process
  $ids = @($rootId); $added = $true
  while ($added) {
    $added = $false
    foreach ($x in $all) { if ($ids -contains $x.ParentProcessId -and -not ($ids -contains $x.ProcessId)) { $ids += $x.ProcessId; $added = $true } }
  }
  $cpu = 0.0; $priv = 0; $ws = 0
  foreach ($id in $ids) {
    $q = Get-Process -Id $id -ErrorAction SilentlyContinue
    if ($q) { $cpu += $q.TotalProcessorTime.TotalSeconds; $priv += $q.PrivateMemorySize64; $ws += $q.WorkingSet64 }
  }
  return @{ Cpu = $cpu; Private = $priv; WorkingSet = $ws; Count = $ids.Count }
}

function Sample-Idle($p, [int] $seconds) {
  $start = Get-TreeCpu $p.Id; $sw = [Diagnostics.Stopwatch]::StartNew()
  $priv = @(); $ws = @(); $maxCount = 0
  while ($sw.Elapsed.TotalSeconds -lt $seconds) {
    Start-Sleep -Seconds 5
    $s = Get-TreeCpu $p.Id
    $priv += $s.Private; $ws += $s.WorkingSet; if ($s.Count -gt $maxCount) { $maxCount = $s.Count }
  }
  $end = Get-TreeCpu $p.Id
  $elapsed = $sw.Elapsed.TotalSeconds
  return [ordered]@{
    seconds = [math]::Round($elapsed); cpuPercentOfOneCore = [math]::Round(($end.Cpu - $start.Cpu) / $elapsed * 100, 3)
    privateMiBMedian = [math]::Round((($priv | Sort-Object)[[int]($priv.Count / 2)]) / 1MB, 1); privateMiBMax = [math]::Round((($priv | Measure-Object -Maximum).Maximum) / 1MB, 1)
    workingSetMiBMedian = [math]::Round((($ws | Sort-Object)[[int]($ws.Count / 2)]) / 1MB, 1); processesInTree = $maxCount; samples = $priv.Count
  }
}

$result = [ordered]@{
  machine = "$env:COMPUTERNAME"; os = (Get-CimInstance Win32_OperatingSystem).Caption + " " + [Environment]::OSVersion.Version.ToString()
  cpu = (Get-CimInstance Win32_Processor | Select-Object -First 1).Name; logicalCpus = [Environment]::ProcessorCount
  ramGiB = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB, 1)
  powerPlan = ((powercfg /getactivescheme) -join ' '); exe = $Exe; exeVersion = (Get-Item $Exe).VersionInfo.ProductVersion
  installedMiB = [math]::Round(((Get-ChildItem (Split-Path $Exe) -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB, 1)
}

# 1. first launch (catalog downloaded and verified): the 1.1.0 flows, with screenshots and checks
$frames = Join-Path $Out 'frames.jsonl'
if (Test-Path $frames) { Remove-Item $frames }
$env:R4N_LAUNCHER_FRAMES = $frames
$checks = [ordered]@{}
$first = Start-Launcher (Join-Path $Out 'm-first.json')
$result.firstLaunch = $first.Metrics
$fp = $first.Process
Start-Sleep -Seconds 8
[W]::MoveWindow($fp.MainWindowHandle, 40, 40, 980, 720, $true) | Out-Null
Start-Sleep -Seconds 1
Save-Window $fp (Join-Path $Out 'grid.png')

# plug-in page for Cry, then Back: focus returns to Cry's cover, the grid scroll position is kept
$open = Find-Element $fp 'Open Cry'
$checks.cryCard = [bool]$open
if (-not $open) {
  # diagnostics: what UI Automation sees (names only; the catalog is public product data)
  $rootEl = [System.Windows.Automation.AutomationElement]::FromHandle($fp.MainWindowHandle)
  Write-Host "UIA root: '$($rootEl.Current.Name)' $($rootEl.Current.ControlType.ProgrammaticName) handle $($fp.MainWindowHandle)"
  $w = [System.Windows.Automation.TreeWalker]::ControlViewWalker
  function Dump($e, [int] $depth) {
    if ($depth -gt 9) { return }
    $c = $w.GetFirstChild($e); $n = 0
    while ($c -and $n -lt 40) { Write-Host ("  " * $depth + "$($c.Current.ControlType.ProgrammaticName) '$($c.Current.Name)' offscreen=$($c.Current.IsOffscreen)"); Dump $c ($depth + 1); $c = $w.GetNextSibling($c); $n++ }
  }
  try { Dump $rootEl 0 } catch { Write-Host "dump failed: $_" }
}
if ($open) {
  $open.SetFocus()
  Invoke-Element $open | Out-Null
  Start-Sleep -Seconds 2
  Save-Window $fp (Join-Path $Out 'plugin-cry.png')
  $checks.cryPageStatus = @('Beta build installed (newer than stable)', 'Latest stable 1.0.0 · 1.1.0 beta published', 'Not installed') |
    Where-Object { Visible $fp $_ } | Select-Object -First 1
  $shot = Find-Element $fp 'View screenshot: Cry 1.1.0 panel' 10
  if ($shot) {
    Invoke-Element $shot | Out-Null; Start-Sleep -Seconds 1
    Save-Window $fp (Join-Path $Out 'viewer.png')
    $checks.viewerFocus = Focused-Name
    $close = Find-Element $fp 'Close screenshot viewer' 10
    if ($close) { Invoke-Element $close | Out-Null; Start-Sleep -Milliseconds 600 }
  }
  $back = Find-Element $fp 'Back to all plug-ins'
  if ($back) { Invoke-Element $back | Out-Null; Start-Sleep -Seconds 1 }
  $checks.backFocus = Focused-Name
  $checks.backFocusOk = ($checks.backFocus -eq 'Open Cry')
}

# narrow window: one column
[W]::MoveWindow($fp.MainWindowHandle, 40, 40, 600, 720, $true) | Out-Null
Start-Sleep -Seconds 3
Save-Window $fp (Join-Path $Out 'grid-narrow.png')
[W]::MoveWindow($fp.MainWindowHandle, 40, 40, 980, 720, $true) | Out-Null
Start-Sleep -Seconds 2

# Settings (modal) and Repair: the scan is read-only; nothing is repaired here
$settings = Find-Element $fp 'Settings'
if ($settings) {
  Invoke-Element $settings | Out-Null; Start-Sleep -Seconds 1
  $checks.settingsFocus = Focused-Name
  Save-Window $fp (Join-Path $Out 'settings.png')
  $scan = Find-Element $fp 'Check all installations' 10
  if ($scan) {
    Invoke-Element $scan | Out-Null
    Start-Sleep -Milliseconds 500
    for ($i = 0; $i -lt 360 -and -not $scan.Current.IsEnabled; $i++) { Start-Sleep -Milliseconds 500 }   # disabled while checking
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($fp.MainWindowHandle)
    $texts = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
      (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text)))
    $checks.repairScan = @($texts | ForEach-Object { $_.Current.Name } | Where-Object { $_ -ne 'Check all installations' -and $_ -match 'installation|No R4N plug-ins are installed' }) | Select-Object -First 1
    $checks.repairButtonShown = Visible $fp 'Repair damaged'
    Save-Window $fp (Join-Path $Out 'settings-repair.png')
  }
  $close = Find-Element $fp 'Close settings' 10
  if ($close) { Invoke-Element $close | Out-Null; Start-Sleep -Milliseconds 600 }
  $checks.settingsReturnFocus = Focused-Name
}

# Install multiple: a fresh, empty selection; Select all eligible; nothing is run here
$multi = Find-Element $fp 'Install multiple' 10
if ($multi -and $multi.Current.IsEnabled) {
  Invoke-Element $multi | Out-Null; Start-Sleep -Milliseconds 800
  $checks.batchStartsEmpty = Visible $fp 'Nothing selected'
  $all = Find-Element $fp 'Select all eligible' 10
  if ($all) { Invoke-Element $all | Out-Null; Start-Sleep -Milliseconds 600 }
  Save-Window $fp (Join-Path $Out 'install-multiple.png')
  $cancel = Find-Element $fp 'Cancel batch' 10
  if ($cancel) { Invoke-Element $cancel | Out-Null; Start-Sleep -Milliseconds 600 }
} else { $checks.batchStartsEmpty = 'not run: nothing installable (all installed)' }

# Prompts: create, save, and open the same prompt again with a click on its (already selected) row
$tab = Find-Element $fp 'Prompts tab'
if ($tab) {
  Select-Element $tab; Start-Sleep -Seconds 1
  $new = Find-Element $fp 'New prompt' 10
  if ($new) {
    Invoke-Element $new | Out-Null; Start-Sleep -Milliseconds 600
    Set-Text (Find-Element $fp 'Prompt title' 10) 'CI reopen check'
    Set-Text (Find-Element $fp 'Prompt text' 10) 'Synthetic prompt created by the CI run.'
    $save = Find-Element $fp 'Save' 10
    if ($save) { Invoke-Element $save | Out-Null; Start-Sleep -Milliseconds 800 }
    $checks.promptEditorOpenAfterSave = Visible $fp 'Prompt title'
    $row = Find-Element $fp 'CI reopen check' 10
    if ($row) { Click-Element $row; Start-Sleep -Milliseconds 800 }
    $checks.promptReopenTitle = Get-Text (Find-Element $fp 'Prompt title' 5)
    $checks.promptReopenOk = ($checks.promptReopenTitle -eq 'CI reopen check')
    Save-Window $fp (Join-Path $Out 'prompts.png')
  }
  $tab = Find-Element $fp 'Plugins tab'
  if ($tab) { Select-Element $tab }
}
Stop-Launcher $fp
$result.checks = $checks

# the same transitions with each motion setting (settings.json, as the Settings modal writes it)
$sf = "$env:LOCALAPPDATA\R4N\Launcher\settings.json"
if (Test-Path $sf) {
  foreach ($mode in @('full', 'reduced')) {
    $js = Get-Content $sf -Raw | ConvertFrom-Json
    $js | Add-Member -NotePropertyName motion -NotePropertyValue $mode -Force
    $js | ConvertTo-Json -Depth 5 | Set-Content $sf -Encoding UTF8
    $rm = Start-Launcher (Join-Path $Out "m-$mode.json")
    Start-Sleep -Seconds 4
    for ($k = 0; $k -lt 3; $k++) {
      $open = Find-Element $rm.Process 'Open Cry' 20
      if ($open) { Invoke-Element $open | Out-Null; Start-Sleep -Milliseconds 900; $back = Find-Element $rm.Process 'Back to all plug-ins' 20; if ($back) { Invoke-Element $back | Out-Null; Start-Sleep -Milliseconds 900 } }
    }
    # Back while the page is still entering (interrupts the running transition)
    $open = Find-Element $rm.Process 'Open Cry' 20
    if ($open) { Invoke-Element $open | Out-Null; Start-Sleep -Milliseconds 40; $back = Find-Element $rm.Process 'Back to all plug-ins' 20; if ($back) { Invoke-Element $back | Out-Null }; Start-Sleep -Seconds 1
      $checks["backDuringEntry_$mode"] = (Focused-Name) }
    Stop-Launcher $rm.Process
  }
  $js = Get-Content $sf -Raw | ConvertFrom-Json
  $js.motion = 'system'
  $js | ConvertTo-Json -Depth 5 | Set-Content $sf -Encoding UTF8
}
$env:R4N_LAUNCHER_FRAMES = ''
$result.transitions = @(if (Test-Path $frames) { Get-Content $frames | ForEach-Object { $_ | ConvertFrom-Json } })

# 2. warm launches to the cached catalog
$warm = @()
for ($i = 1; $i -le $WarmRuns; $i++) {
  $r = Start-Launcher (Join-Path $Out "m-warm-$i.json")
  $warm += $r.Metrics
  Stop-Launcher $r.Process
  Start-Sleep -Seconds 1
}
$ff = $warm | ForEach-Object { $_.firstFrameMs } | Sort-Object
$cr = $warm | ForEach-Object { $_.catalogReadyMs } | Sort-Object
$result.warm = [ordered]@{ runs = $warm.Count; firstFrameMedianMs = $ff[[int]($ff.Count / 2)]; firstFrameWorstMs = $ff[-1]
                            catalogReadyMedianMs = $cr[[int]($cr.Count / 2)]; catalogReadyWorstMs = $cr[-1] }

# 3. idle, visible, refresh complete; then minimized
$r = Start-Launcher (Join-Path $Out 'm-idle.json')
Start-Sleep -Seconds $SettleSeconds
$result.idleVisible = Sample-Idle $r.Process $IdleSeconds
[W]::ShowWindow($r.Process.MainWindowHandle, 6) | Out-Null
Start-Sleep -Seconds 10
$result.idleMinimized = Sample-Idle $r.Process 60

# 4. normal exit leaves no launcher process
Stop-Launcher $r.Process
Start-Sleep -Seconds 3
$left = @(Get-Process -Name 'R4N Launcher' -ErrorAction SilentlyContinue)
$result.processesAfterExit = $left.Count

$result | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $Out 'metrics.json') -Encoding UTF8
$md = @"
# R4N Launcher measurements (packaged Release build)

Machine: $($result.os); $($result.cpu); $($result.logicalCpus) logical CPUs; $($result.ramGiB) GB RAM. Power plan: $($result.powerPlan)
Launcher $($result.exeVersion), installed size $($result.installedMiB) MiB (self-contained .NET runtime included).

| Scenario | Target | Measured |
|---|---|---|
| First launch to verified, painted catalog (network) | report separately | first frame $($result.firstLaunch.firstFrameMs) ms, catalog ready $($result.firstLaunch.catalogReadyMs) ms |
| Warm launch to cached catalog, $($result.warm.runs) runs | median <= 1500 ms | first frame median $($result.warm.firstFrameMedianMs) ms (worst $($result.warm.firstFrameWorstMs)); catalog ready median $($result.warm.catalogReadyMedianMs) ms (worst $($result.warm.catalogReadyWorstMs)) |
| Idle visible, $($result.idleVisible.seconds) s after $SettleSeconds s settling | <= 0.2 % of one core; private <= 120 MiB | CPU $($result.idleVisible.cpuPercentOfOneCore) %; private median $($result.idleVisible.privateMiBMedian) MiB (max $($result.idleVisible.privateMiBMax)); working set $($result.idleVisible.workingSetMiBMedian) MiB; $($result.idleVisible.samples) samples |
| Minimized, $($result.idleMinimized.seconds) s | no periodic work | CPU $($result.idleMinimized.cpuPercentOfOneCore) %; private $($result.idleMinimized.privateMiBMedian) MiB |
| After normal exit | 0 launcher processes | $($result.processesAfterExit) |

## Transitions (request to first frame; frame intervals over 600 ms)

| Transition | Reduced motion | First frame | Frames | p50 | p95 | Max |
|---|---|---|---|---|---|---|
$(($result.transitions | ForEach-Object { "| $($_.label) | $($_.reducedMotion) | $($_.firstFrameMs) ms | $($_.frames) | $($_.p50Ms) ms | $($_.p95Ms) ms | $($_.maxMs) ms |" }) -join "`n")

## UI checks

| Check | Result |
|---|---|
$(($result.checks.GetEnumerator() | ForEach-Object { "| $($_.Key) | $($_.Value) |" }) -join "`n")
"@
$md | Set-Content (Join-Path $Out 'metrics.md') -Encoding UTF8
$md
if ($result.processesAfterExit -ne 0) { exit 1 }
