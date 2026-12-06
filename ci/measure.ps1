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
  $p.Refresh()
  $h = $p.MainWindowHandle
  [W]::SetForegroundWindow($h) | Out-Null
  Start-Sleep -Milliseconds 600
  $r = New-Object W+RECT
  [W]::GetWindowRect($h, [ref] $r) | Out-Null
  $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $hdc = $g.GetHdc()
  [W]::PrintWindow($h, $hdc, 2) | Out-Null   # PW_RENDERFULLCONTENT: works for WPF and off-screen parts
  $g.ReleaseHdc($hdc); $g.Dispose()
  $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}

function Find-Element($p, [string] $name) {
  $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
  $cond = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::NameProperty), $name
  for ($i = 0; $i -lt 50; $i++) {
    $e = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($e) { return $e }
    Start-Sleep -Milliseconds 200
  }
  return $null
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

# 1. first launch (catalog downloaded and verified), screenshots
$first = Start-Launcher (Join-Path $Out 'm-first.json')
$result.firstLaunch = $first.Metrics
Start-Sleep -Seconds 8
Save-Window $first.Process (Join-Path $Out 'plugins.png')
$rootEl = [System.Windows.Automation.AutomationElement]::FromHandle($first.Process.MainWindowHandle)
$items = $rootEl.FindAll([System.Windows.Automation.TreeScope]::Descendants,
  (New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::ListItem)))
Write-Host "list items: $(@($items | ForEach-Object { $_.Current.Name }) -join ', ')"
$row = @($items | Where-Object { $_.Current.Name -eq 'Cry' }) + @($items) | Select-Object -First 1
if ($row) { Select-Element $row; Start-Sleep -Seconds 2; Save-Window $first.Process (Join-Path $Out 'plugin-details.png') }
$tab = Find-Element $first.Process 'Prompts tab'
if ($tab) { Select-Element $tab; Start-Sleep -Seconds 1; Save-Window $first.Process (Join-Path $Out 'prompts.png') }
$tab = Find-Element $first.Process 'Plugins tab'
if ($tab) { Select-Element $tab }
Stop-Launcher $first.Process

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
"@
$md | Set-Content (Join-Path $Out 'metrics.md') -Encoding UTF8
$md
if ($result.processesAfterExit -ne 0) { exit 1 }
