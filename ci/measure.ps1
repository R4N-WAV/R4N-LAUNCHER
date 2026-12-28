# Measures the INSTALLED, packaged 4 Audio Launcher (Release, self-contained) on this machine, following the
# protocol in the 1.2.0 Data Pack section 9, and takes screenshots for review.
# Windows PowerShell 5.1 (UI Automation). Output: <Out>\metrics.json, <Out>\metrics.md, <Out>\*.png
param(
  [Parameter(Mandatory)] [string] $Exe,
  [Parameter(Mandatory)] [string] $Out,
  [int] $WarmRuns = 10,
  [int] $IdleSeconds = 300,
  [int] $SettleSeconds = 60,
  # only the matched performance protocol (warm starts, idle, exit): used for the 1.1.0 baseline in the same job
  [switch] $BaselineOnly
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@

# the launcher's data folder: 4 Audio\Launcher from 1.2.1 on (moved there at its first start), R4N\Launcher before
function Data-Dir {
  $new = "$env:LOCALAPPDATA\4 Audio\Launcher"
  if (Test-Path $new) { $new } else { "$env:LOCALAPPDATA\R4N\Launcher" }
}

function Start-Launcher([string] $metrics) {
  if (Test-Path $metrics) { Remove-Item $metrics }
  $env:R4N_LAUNCHER_METRICS = $metrics
  $p = Start-Process -FilePath $Exe -PassThru
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while (-not (Test-Path $metrics)) {
    if ($sw.Elapsed.TotalSeconds -gt 180) {
      Write-Host "---- launcher did not report ready; diagnostics ----"
      $p.Refresh(); Write-Host "process exited: $($p.HasExited) $(if ($p.HasExited) { 'code ' + $p.ExitCode })"
      $logf = "$(Data-Dir)\logs\launcher.log"
      if (Test-Path $logf) { Get-Content $logf -Tail 80 } else { Write-Host "no launcher.log" }
      $crash = "$(Data-Dir)\logs\crash.log"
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

function Get-Text2($e) {
  if (-not $e) { return $null }
  try { return $e.Current.Name } catch { return $null }
}

# names of every element UI Automation exposes in the window (public product data and the launcher's own labels)
function Get-Names($p) {
  $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
  @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ })
}

function Find-ById($p, [string] $id, [int] $tries = 50) {
  $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
  $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::AutomationIdProperty), $id
  for ($i = 0; $i -lt $tries; $i++) { $e = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond); if ($e) { return $e }; Start-Sleep -Milliseconds 200 }
  return $null
}

# Home shows one picture: a plug-in is chosen by its name under it, and its page opens with Details. In the list the page
# opens directly. Returns the control that opens the page.
function Page-Button($p, [string] $name, [int] $tries = 10) {
  $n = Find-Element $p "Show $name" 2
  if ($n) { Select-Element $n; Start-Sleep -Milliseconds 250 }
  return Find-Element $p "Open $name" $tries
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

if (-not $BaselineOnly) {
# 1. first launch (catalog downloaded and verified): the 1.2.0 flows, with screenshots and checks
$frames = Join-Path $Out 'frames.jsonl'
if (Test-Path $frames) { Remove-Item $frames }
$env:R4N_LAUNCHER_FRAMES = $frames
$checks = [ordered]@{}
$screen = [System.Windows.Forms.Screen]::PrimaryScreen
$checks.screen = "$($screen.Bounds.Width)x$($screen.Bounds.Height), work area $($screen.WorkingArea.Width)x$($screen.WorkingArea.Height)"
$first = Start-Launcher (Join-Path $Out 'm-first.json')
$result.firstLaunch = $first.Metrics
$fp = $first.Process
Start-Sleep -Seconds 8

function Rect-Of($p) { $q = New-Object W+RECT; [W]::GetWindowRect($p.MainWindowHandle, [ref] $q) | Out-Null; "$($q.L),$($q.T) $($q.R - $q.L)x$($q.B - $q.T)" }
function Snap($p, [string] $file) {   # like Save-Window, with the pointer left where it is
  $q = New-Object W+RECT; [W]::GetWindowRect($p.MainWindowHandle, [ref] $q) | Out-Null
  $bmp = New-Object System.Drawing.Bitmap ($q.R - $q.L), ($q.B - $q.T); $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.CopyFromScreen($q.L, $q.T, 0, 0, $bmp.Size); $g.Dispose(); $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

# the first thing the producer sees: maximized, then a clearly smaller window on Restore
$checks.opensMaximized = ($first.Metrics.windowState -eq 'Maximized')
$checks.maximizedRect = Rect-Of $fp
Save-Window $fp (Join-Path $Out 'first-launch.png')
$restore = Find-Element $fp 'Restore' 10
$checks.maximizeButtonIsRestore = [bool]$restore
if ($restore) { Invoke-Element $restore | Out-Null; Start-Sleep -Seconds 1 }
$checks.restoredRect = Rect-Of $fp
$checks.restoredAsPlanned = ($checks.restoredRect -like "*$($first.Metrics.normal)")
Save-Window $fp (Join-Path $Out 'restored.png')

# the pictures: every name under them, the arrow keys, each picture at rest, and one film while it plays
$checks.view = "$($first.Metrics.view), starts with $($first.Metrics.stageItem)"
$checks.names = @(Get-Names $fp | Where-Object { $_ -like 'Show *' -and $_ -notlike 'Show as *' } | Select-Object -Unique) -join ', '
$max0 = Find-Element $fp 'Maximize' 5; if ($max0) { Invoke-Element $max0 | Out-Null; Start-Sleep -Seconds 1 }
foreach ($name in 'Anbu', 'MQ-5', 'Neethi', 'Isai', 'Thudi', 'X', 'Cry', 'IH1', 'Kural', 'Ninaivu', 'Ringo', 'Arai', 'Atelier', 'Audio Gallery', 'SAMPLE') {
  $n = Find-Element $fp "Show $name" 5
  if (-not $n) { $checks["picture_$name"] = 'name not found'; continue }
  Select-Element $n
  if ($name -in 'MQ-5', 'IH1') { [W]::SetCursorPos(2000, 2000) | Out-Null; Start-Sleep -Milliseconds 1100; Snap $fp (Join-Path $Out "film-$($name.ToLower()).png") }
  Start-Sleep -Milliseconds 3600
  Save-Window $fp (Join-Path $Out ("picture-" + $name.ToLower().Replace(' ', '-') + ".png"))
}
$n = Find-Element $fp 'Show Cry' 5
if ($n) { Select-Element $n; $n.SetFocus(); [System.Windows.Forms.SendKeys]::SendWait('{RIGHT}'); Start-Sleep -Milliseconds 300; $checks.arrowKey = "Cry, then $(Focused-Name)"
  [System.Windows.Forms.SendKeys]::SendWait('{TAB}'); Start-Sleep -Milliseconds 200; $checks.tabFromNames = Focused-Name }
$max0 = Find-Element $fp 'Restore' 5; if ($max0) { Invoke-Element $max0 | Out-Null; Start-Sleep -Seconds 1 }
$sections = 'Mixing', 'Instrument', 'Effect', 'Tools & Applications', 'Other plugins'
$list = Find-Element $fp 'Show as a list' 5
if ($list) { Invoke-Element $list | Out-Null; Start-Sleep -Seconds 2; Save-Window $fp (Join-Path $Out 'manage.png')
  $checks.sections = @(Get-Names $fp | Where-Object { $sections -contains $_ } | Select-Object -Unique) -join ', '
  $checks.manageVersions = @(Get-Names $fp | Where-Object { $_ -match '^(Installed|Latest) ' } | Select-Object -First 18) -join '; '
  $pics = Find-Element $fp 'Show as pictures' 5; Select-Element $pics; Start-Sleep -Seconds 1 }
$find = Find-Element $fp 'Search the Library' 5
if ($find) { Invoke-Element $find | Out-Null; Start-Sleep -Milliseconds 700; $checks.searchFocus = Focused-Name
  $box = Find-Element $fp 'Search plug-ins' 5; if ($box) { Set-Text $box 'kural'; Start-Sleep -Milliseconds 600; $checks.searchFinds = @(Get-Names $fp | Where-Object { $_ -like 'Open *' } | Select-Object -Unique) -join ', ' }
  [System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep -Seconds 1; $checks.escapeEndsSearch = [bool](Find-Element $fp 'Show Kural' 5) }

# the applications: their page, their link, nothing that looks like an installer
foreach ($name in 'Audio Gallery', 'Arai', 'SAMPLE') {
  $o = Page-Button $fp $name
  if (-not $o) { $checks["tool_$name"] = 'not found'; continue }
  Invoke-Element $o | Out-Null; Start-Sleep -Milliseconds 1500
  Save-Window $fp (Join-Path $Out ("tool-" + $name.ToLower().Replace(' ', '-') + ".png"))
  $n = @(Get-Names $fp)
  $link = Find-Element $fp "Open $name in your browser" 2; $none = Find-Element $fp "${name}: link unavailable" 2
  $checks["tool_$name"] = if ($link) { "$(@($n | Where-Object { $_ -like 'Opens *' })[0]) enabled=$($link.Current.IsEnabled)" } elseif ($none) { "link unavailable, enabled=$($none.Current.IsEnabled)" } else { 'no Open control' }
  if (@($n | Where-Object { $_ -match '^(Install|Repair|Uninstall|Check files|Release history)' }).Count) { $checks["tool_${name}_installerUi"] = 'FOUND' }
  $back = Find-Element $fp 'Back to the Library' 5; if ($back) { Invoke-Element $back | Out-Null; Start-Sleep -Milliseconds 800 }
  $checks["tool_${name}_backFocus"] = Focused-Name
}

# the Library at the four reference widths (logical = physical here: the runner is at 100 %) and the minimum size
foreach ($w in @(960, 1280, 1600, 1920)) {
  [W]::MoveWindow($fp.MainWindowHandle, 0, 0, $w, [math]::Min(900, $screen.WorkingArea.Height), $true) | Out-Null
  Start-Sleep -Seconds 2
  Save-Window $fp (Join-Path $Out "home-$w.png")
}
[W]::MoveWindow($fp.MainWindowHandle, 0, 0, 720, 540, $true) | Out-Null
Start-Sleep -Seconds 2
Save-Window $fp (Join-Path $Out 'home-min.png')
[W]::MoveWindow($fp.MainWindowHandle, 0, 0, 1280, [math]::Min(860, $screen.WorkingArea.Height), $true) | Out-Null
Start-Sleep -Seconds 2
Save-Window $fp (Join-Path $Out 'grid.png')

$checks.noChannelSummary = -not (@(Get-Names $fp | Where-Object { $_ -match 'beta published|Latest stable' }).Count)

# Check for updates: busy at once, then a result that says what was found
$check = Find-Element $fp 'Check for updates'
if ($check) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  Invoke-Element $check | Out-Null
  $status = Find-ById $fp 'CheckStatus' 5
  $busyAt = $null
  for ($i = 0; $i -lt 100; $i++) { if ((Get-Text2 $status) -like 'Checking*') { $busyAt = $sw.ElapsedMilliseconds; break }; Start-Sleep -Milliseconds 5 }
  $checks.checkBusyWithinMs = $busyAt
  for ($i = 0; $i -lt 300 -and ((Get-Text2 $status) -like 'Checking*'); $i++) { Start-Sleep -Milliseconds 100 }
  $checks.checkResult = Get-Text2 $status
  $checks.checkResultMs = $sw.ElapsedMilliseconds
}

# plug-in page for Cry, then Home with the pointer: focus returns to Cry's cover, no history is added
$open = Page-Button $fp 'Cry'
$checks.cryCard = [bool]$open
if ($open) {
  $open.SetFocus()
  Invoke-Element $open | Out-Null
  Start-Sleep -Seconds 2
  Save-Window $fp (Join-Path $Out 'plugin-cry.png')
  $checks.cryPage = @(Get-Names $fp | Where-Object { $_ -match '^(Installed|Latest) |Details for|About version' } | Select-Object -Unique) -join '; '
  $shot = Find-Element $fp 'View screenshot full size' 10
  if ($shot) {
    Invoke-Element $shot | Out-Null; Start-Sleep -Seconds 1
    Save-Window $fp (Join-Path $Out 'viewer.png')
    $checks.viewerFocus = Focused-Name
    $close = Find-Element $fp 'Close screenshot viewer' 10
    if ($close) { Invoke-Element $close | Out-Null; Start-Sleep -Milliseconds 600 }
  }
  $homeBtn = Find-Element $fp '4 Audio Launcher home'
  if ($homeBtn) { Click-Element $homeBtn; Start-Sleep -Seconds 1 }
  $checks.homeFromPageFocus = Focused-Name
  $checks.homeFromPageOk = ($checks.homeFromPageFocus -eq 'Open Cry')
  if ($homeBtn) { Click-Element $homeBtn; Start-Sleep -Milliseconds 600 }   # Home on Home: nothing changes
  $checks.homeTwiceStillHome = Visible $fp 'Library'
  $back = Find-Element $fp 'Back to all plug-ins' 3
  $checks.homeAddsNoHistory = -not ($back -and -not $back.Current.IsOffscreen)
}

# every product page (copy, art, screenshots), and timing of Check files on an installed product
foreach ($name in @('Anbu', 'Atelier', 'Cry', 'IH1', 'Isai', 'Kural', 'MQ-5', 'Neethi', 'Ninaivu', 'Ringo', 'Thudi', 'X')) {
  $o = Page-Button $fp $name 5
  if (-not $o) { $checks["page_$name"] = 'card not found'; continue }
  Invoke-Element $o | Out-Null; Start-Sleep -Milliseconds 1500
  Save-Window $fp (Join-Path $Out ("page-" + $name.ToLower() + ".png"))
  $checks["page_$name"] = @(Get-Names $fp | Where-Object { $_ -match '^(Installed|Latest) ' } | Select-Object -Unique) -join '; '
  $back = Find-Element $fp 'Back to all plug-ins' 5
  if ($back) { Invoke-Element $back | Out-Null; Start-Sleep -Milliseconds 700 }
}
# Check files: ten quick successes on a healthy installation (busy for the sampled 2-3 s floor), and one on a
# damaged installation (the acceptance run leaves one damaged), which must report at once
function Time-Check($name) {
  $o = Page-Button $fp $name 5
  if (-not $o) { return $null }
  Invoke-Element $o | Out-Null; Start-Sleep -Milliseconds 1200
  $cf = Find-Element $fp 'Check files' 3
  if (-not $cf -or $cf.Current.IsOffscreen) { $b = Find-Element $fp 'Back to all plug-ins' 5; if ($b) { Invoke-Element $b | Out-Null; Start-Sleep -Milliseconds 500 }; return $null }
  return $cf
}
function Busy-Ms($cf) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  Invoke-Element $cf | Out-Null
  $root = [System.Windows.Automation.AutomationElement]::FromHandle($fp.MainWindowHandle)
  $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), 'Progress'
  for ($i = 0; $i -lt 50 -and -not $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond); $i++) { Start-Sleep -Milliseconds 5 }
  for ($i = 0; $i -lt 1000 -and $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond); $i++) { Start-Sleep -Milliseconds 10 }
  return $sw.ElapsedMilliseconds
}
$timing = @(); $target = $null
foreach ($name in @('Atelier', 'Neethi', 'Cry', 'Anbu', 'Thudi', 'IH1', 'X', 'Isai')) {
  $cf = Time-Check $name
  if (-not $cf) { continue }
  $first = Busy-Ms $cf; Start-Sleep -Milliseconds 300
  $res = @(Get-Names $fp | Where-Object { $_ -match 'Installation verified|differ from|damaged' }) | Select-Object -First 1
  if ($res -notmatch 'verified') { $checks["checkFilesNotHealthy_$name"] = "$first ms: $res"; $b = Find-Element $fp 'Back to all plug-ins' 5; if ($b) { Invoke-Element $b | Out-Null; Start-Sleep -Milliseconds 500 }; continue }
  $target = $name; $timing += $first
  for ($k = 1; $k -lt 10; $k++) { Start-Sleep -Milliseconds 300; $cf = Find-Element $fp 'Check files' 10; $timing += Busy-Ms $cf }
  Save-Window $fp (Join-Path $Out 'check-files-done.png')
  $b = Find-Element $fp 'Back to all plug-ins' 5; if ($b) { Invoke-Element $b | Out-Null; Start-Sleep -Milliseconds 600 }
  break
}
if ($target) {
  $checks.checkFilesProduct = $target
  $checks.checkFilesVisibleMs = ($timing -join ', ')
  $checks.checkFilesWithin2000to3150 = -not (@($timing | Where-Object { $_ -lt 1990 -or $_ -gt 3150 }).Count)
} else { $checks.checkFilesVisibleMs = 'not run: no healthy installed product with a matched build' }

# the frame: a size the producer drags is remembered; minimize and a second start come back to the last state
$wide = 'Maximize'
$max = Find-Element $fp $wide
if ($max) { Invoke-Element $max | Out-Null; Start-Sleep -Seconds 1; $checks.maximizedAgainRect = Rect-Of $fp; Save-Window $fp (Join-Path $Out 'maximized.png') }
$min = Find-Element $fp 'Minimize'
if ($min) {
  Invoke-Element $min | Out-Null; Start-Sleep -Milliseconds 800
  $checks.minimized = [W]::IsIconic($fp.MainWindowHandle)
  $second = Start-Process -FilePath $Exe -PassThru; $second.WaitForExit(15000) | Out-Null; Start-Sleep -Seconds 1
  $checks.secondStartExits = $second.HasExited
  $checks.secondStartRestoresMaximized = ((Rect-Of $fp) -eq $checks.maximizedAgainRect)
}
$restore = Find-Element $fp 'Restore' 5
if ($restore) { Invoke-Element $restore | Out-Null; Start-Sleep -Seconds 1 }

# opening and closing pages 50 times keeps nothing behind
$mem = @()
for ($k = 1; $k -le 50; $k++) {
  $o = Page-Button $fp $(if ($k % 5 -eq 0) { 'SAMPLE' } else { 'Cry' })
  if (-not $o) { break }
  Invoke-Element $o | Out-Null; Start-Sleep -Milliseconds 350
  $b = Find-Element $fp $(if ($k % 5 -eq 0) { 'Back to the Library' } else { 'Back to all plug-ins' }) 10; if ($b) { Invoke-Element $b | Out-Null }; Start-Sleep -Milliseconds 350
  if ($k -in 10, 20, 30, 40, 50) { Start-Sleep -Seconds 3; $fp.Refresh(); $mem += [math]::Round($fp.PrivateMemorySize64 / 1MB, 1) }
}
$checks.privateMiBAfter10to50Pages = $mem -join ', '

# narrow window: one column
[W]::MoveWindow($fp.MainWindowHandle, 0, 0, 760, 760, $true) | Out-Null
Start-Sleep -Seconds 2
Save-Window $fp (Join-Path $Out 'grid-narrow.png')
[W]::MoveWindow($fp.MainWindowHandle, 0, 0, 1280, [math]::Min(860, $screen.WorkingArea.Height), $true) | Out-Null
Start-Sleep -Seconds 2

# Settings (modal) and Repair: the scan is read-only; nothing is repaired here
$settings = Find-Element $fp 'Settings'
if ($settings) {
  Invoke-Element $settings | Out-Null; Start-Sleep -Seconds 1
  $checks.settingsFocus = Focused-Name
  Save-Window $fp (Join-Path $Out 'settings.png')
  $scan = Find-Element $fp 'Check all installations' 10
  if ($scan) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Invoke-Element $scan | Out-Null
    Start-Sleep -Milliseconds 100
    for ($i = 0; $i -lt 3600 -and -not $scan.Current.IsEnabled; $i++) { Start-Sleep -Milliseconds 20 }   # disabled while checking
    $checks.fleetScanVisibleMs = $sw.ElapsedMilliseconds
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($fp.MainWindowHandle)
    $texts = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
      (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Text)))
    $checks.repairScan = @($texts | ForEach-Object { $_.Current.Name } | Where-Object { $_ -ne 'Check all installations' -and $_ -match 'installation|No 4 Audio plug-ins are installed' }) | Select-Object -First 1
    $checks.repairButtonShown = Visible $fp 'Repair damaged'
    Save-Window $fp (Join-Path $Out 'settings-repair.png')
  }
  $close = Find-Element $fp 'Close settings' 10
  if ($close) { Invoke-Element $close | Out-Null; Start-Sleep -Milliseconds 600 }
  $checks.settingsReturnFocus = Focused-Name
}

# Install multiple: a fresh, empty selection; Select all eligible; nothing is run here
$list = Find-Element $fp 'Show as a list' 5; if ($list) { Invoke-Element $list | Out-Null; Start-Sleep -Seconds 1 }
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
$pics = Find-Element $fp 'Show as pictures' 5; if ($pics) { Select-Element $pics; Start-Sleep -Seconds 1 }

# Prompts: create, save, open the same prompt again with a click on its (already selected) row; Unicode body;
# then Home by keyboard from a prompt with unsaved text is refused until the producer decides (here: the editor is saved first)
$nav = Find-Element $fp 'Prompts'
if ($nav) {
  Select-Element $nav; Start-Sleep -Seconds 1
  $new = Find-Element $fp 'New prompt' 10
  if ($new) {
    Invoke-Element $new | Out-Null; Start-Sleep -Milliseconds 600
    Set-Text (Find-Element $fp 'Prompt title' 10) 'CI reopen check: a long title that keeps going to show how the editor heading wraps'
    # Tamil "vanakkam" from code points (this file stays ASCII: Windows PowerShell 5.1 reads it as ANSI)
    $tamil = -join (@(0x0BB5, 0x0BA3, 0x0B95, 0x0BCD, 0x0B95, 0x0BAE, 0x0BCD) | ForEach-Object { [char]$_ })
    $body = "$tamil - a synthetic prompt from the CI run.`r`n`r`n  Indented line, trailing spaces   `r`nLast line."
    Set-Text (Find-Element $fp 'Prompt text' 10) $body
    $save = Find-Element $fp 'Save' 10
    if ($save) { Invoke-Element $save | Out-Null; Start-Sleep -Milliseconds 800 }
    $checks.promptEditorOpenAfterSave = Visible $fp 'Prompt title'
    $row = Find-Element $fp 'CI reopen check: a long title that keeps going to show how the editor heading wraps' 10
    if ($row) { Click-Element $row; Start-Sleep -Milliseconds 800 }
    $checks.promptReopenTitle = Get-Text (Find-Element $fp 'Prompt title' 5)
    $checks.promptReopenOk = ($checks.promptReopenTitle -like 'CI reopen check*')
    $checks.promptBodyExact = ((Get-Text (Find-Element $fp 'Prompt text' 5)) -eq $body)
    $copy = Find-Element $fp 'Copy prompt text' 5
    if ($copy) {
      Invoke-Element $copy | Out-Null; Start-Sleep -Milliseconds 500
      Add-Type -AssemblyName System.Windows.Forms
      $checks.promptClipboardExact = ([System.Windows.Forms.Clipboard]::GetText() -eq $body)
    }
    Save-Window $fp (Join-Path $Out 'prompts.png')
    [W]::MoveWindow($fp.MainWindowHandle, 0, 0, 820, 760, $true) | Out-Null
    Start-Sleep -Seconds 2
    Save-Window $fp (Join-Path $Out 'prompts-narrow.png')
    [W]::MoveWindow($fp.MainWindowHandle, 0, 0, 1280, [math]::Min(860, $screen.WorkingArea.Height), $true) | Out-Null
    Start-Sleep -Seconds 1
  }
  # Home by keyboard from Prompts
  $homeBtn = Find-Element $fp '4 Audio Launcher home'
  if ($homeBtn) {
    $homeBtn.SetFocus(); Start-Sleep -Milliseconds 200
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}'); Start-Sleep -Seconds 1
    $checks.homeFromPromptsByKeyboard = Visible $fp 'Check for updates'
    $checks.homeFromPromptsFocus = Focused-Name
  }
}
Stop-Launcher $fp
$result.checks = $checks
# closed as a normal window, opens maximized again
$again = Start-Launcher (Join-Path $Out 'm-again.json')
$checks.opensMaximizedAfterClosingNormal = ($again.Metrics.windowState -eq 'Maximized')
$manage = Find-Element $again.Process 'Show as a list' 10
if ($manage) { Invoke-Element $manage | Out-Null; Start-Sleep -Seconds 1 }
Stop-Launcher $again.Process
# started in the list, where no picture is up: a page still shows its own, and Back returns to the row
$m = Start-Launcher (Join-Path $Out 'm-manage.json')
$d = Find-Element $m.Process 'Cry details' 20
$checks.startsInManage = [bool]$d
if ($d) {
  Invoke-Element $d | Out-Null; Start-Sleep -Seconds 2
  $file = Join-Path $Out 'page-from-manage.png'; Save-Window $m.Process $file
  $bmp = [System.Drawing.Bitmap]::FromFile($file); $blue = 0       # Cry's panel is blue; nothing else on this page's left half is
  for ($x = 0; $x -lt $bmp.Width / 2; $x += 4) { for ($y = 60; $y -lt [math]::Min(460, $bmp.Height); $y += 4) { $c = $bmp.GetPixel($x, $y); if ($c.B -gt 110 -and $c.B -gt $c.R + 50) { $blue++ } } }
  $bmp.Dispose(); $checks.pageFromListShowsPicture = ($blue -gt 200); $checks.pageFromListBluePoints = $blue
  $b = Find-Element $m.Process 'Back to all plug-ins' 10; if ($b) { Invoke-Element $b | Out-Null; Start-Sleep -Seconds 1 }
  $checks.manageReturnFocus = Focused-Name
}
$pics = Find-Element $m.Process 'Show as pictures' 5; if ($pics) { Select-Element $pics; Start-Sleep -Seconds 1 }
Stop-Launcher $m.Process

# the same transitions with each motion setting (settings.json, as the Settings modal writes it)
$sf = "$(Data-Dir)\settings.json"
if (Test-Path $sf) {
  foreach ($mode in @('full', 'reduced')) {
    $js = Get-Content $sf -Raw | ConvertFrom-Json
    $js | Add-Member -NotePropertyName motion -NotePropertyValue $mode -Force
    $js | ConvertTo-Json -Depth 5 | Set-Content $sf -Encoding UTF8
    $rm = Start-Launcher (Join-Path $Out "m-$mode.json")
    Start-Sleep -Seconds 4
    for ($k = 0; $k -lt 3; $k++) {
      $open = Page-Button $rm.Process 'Cry' 20
      if ($open) { Invoke-Element $open | Out-Null; Start-Sleep -Milliseconds 900; $back = Find-Element $rm.Process 'Back to all plug-ins' 20; if ($back) { Invoke-Element $back | Out-Null; Start-Sleep -Milliseconds 900 } }
    }
    # Back while the page is still entering (interrupts the running transition)
    $open = Page-Button $rm.Process 'Cry' 20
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
} else { $result.checks = [ordered]@{ baselineOnly = $true }; $result.transitions = @() }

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
$result.warm = [ordered]@{ runs = $warm.Count; firstFrameMedianMs = $ff[[int]($ff.Count / 2)]; firstFrameWorstMs = $ff[-1]; firstFrameP95Ms = $ff[[math]::Ceiling($ff.Count * 0.95) - 1]; catalogReadyP95Ms = $cr[[math]::Ceiling($cr.Count * 0.95) - 1]
                            pictureMedianMs = @($warm | ForEach-Object { $_.pictureMs } | Sort-Object)[[int]($warm.Count / 2)]
                            view = $warm[0].view; renderTier = $warm[0].renderTier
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
$left = @(Get-Process -Name ([IO.Path]::GetFileNameWithoutExtension($Exe)) -ErrorAction SilentlyContinue)
$result.processesAfterExit = $left.Count

$result | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $Out 'metrics.json') -Encoding UTF8
$md = @"
# 4 Audio Launcher measurements (packaged Release build)

Machine: $($result.os); $($result.cpu); $($result.logicalCpus) logical CPUs; $($result.ramGiB) GB RAM. Power plan: $($result.powerPlan)
Launcher $($result.exeVersion), installed size $($result.installedMiB) MiB (self-contained .NET runtime included).

| Scenario | Target | Measured |
|---|---|---|
| First launch to verified, painted catalog (network) | report separately | first frame $($result.firstLaunch.firstFrameMs) ms, catalog ready $($result.firstLaunch.catalogReadyMs) ms |
| Warm launch to cached catalog, $($result.warm.runs) runs | median <= 1500 ms | first frame median $($result.warm.firstFrameMedianMs) ms (worst $($result.warm.firstFrameWorstMs)); catalog ready median $($result.warm.catalogReadyMedianMs) ms (worst $($result.warm.catalogReadyWorstMs)) |
| First picture up (view: $($result.warm.view)) | report separately | median $($result.warm.pictureMedianMs) ms |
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
