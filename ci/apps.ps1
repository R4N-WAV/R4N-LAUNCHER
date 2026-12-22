# Audio Gallery and SAMPLE in the side menu of the installed launcher, on a real Windows machine with the live
# applications: they open inside, keep running, keep what they stored, say what is wrong when they cannot open, and let
# the window close. Windows PowerShell 5.1, ASCII only. Output: <Out>\apps.txt and pictures. Ends with an error if a check fails.
param([Parameter(Mandatory)] [string] $Exe, [Parameter(Mandatory)] [string] $Out)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null; $Out = (Resolve-Path $Out).Path
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type 'using System; using System.Runtime.InteropServices; public class N { [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool SetProcessDPIAware(); }'
[N]::SetProcessDPIAware() | Out-Null
$A = [System.Windows.Automation.AutomationElement]; $D = [System.Windows.Automation.TreeScope]::Descendants
$bad = 0
function Check($name, $ok, $more = '') { $t = "$(if ($ok) { 'PASS' } else { 'FAIL' })  $name  $more"; Write-Host $t; Add-Content "$Out\apps.txt" $t -Encoding UTF8; if (-not $ok) { $script:bad++ } }
function Start-It { $f = "$Out\ready.json"; if (Test-Path $f) { Remove-Item $f }; $env:R4N_LAUNCHER_METRICS = $f
  $p = Start-Process $Exe -PassThru; for ($i = 0; $i -lt 300 -and -not (Test-Path $f); $i++) { Start-Sleep -Milliseconds 200 }
  if (-not (Test-Path $f)) { throw 'the launcher did not start' }; Start-Sleep -Milliseconds 500; $p.Refresh(); $p }
function Find($p, $prop, $value, $sec = 15) { $c = New-Object System.Windows.Automation.PropertyCondition $prop, $value
  for ($i = 0; $i -lt $sec * 4; $i++) { try { $e = $A::FromHandle($p.MainWindowHandle).FindFirst($D, $c) } catch { $e = $null }; if ($e) { return $e }; Start-Sleep -Milliseconds 250 } }
function Named($p, $n, $sec = 15) { Find $p $A::NameProperty $n $sec }
function Go($p, $id) { $e = Find $p $A::AutomationIdProperty $id; $x = $null; $e.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $x) | Out-Null; $x.Select() }
function Press($e) { $x = $null; if ($e.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $x)) { $x.Invoke() } }
function Shot($p, $n) { [N]::SetForegroundWindow($p.MainWindowHandle) | Out-Null; Start-Sleep -Milliseconds 900; $s = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $b = New-Object System.Drawing.Bitmap $s.Width, $s.Height; $g = [System.Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("$Out\$n.png"); $g.Dispose(); $b.Dispose() }
function Web { @(Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Where-Object { $_.CommandLine -like '*4 Audio*Launcher*applications*' }).Count }
function Close-It($p, $n) { $p.CloseMainWindow() | Out-Null; $ok = $p.WaitForExit(15000); for ($i = 0; $i -lt 40 -and (Web); $i++) { Start-Sleep -Milliseconds 250 }; Check $n ($ok -and -not (Web)) "web processes left: $(Web)"; if (-not $ok) { $p.Kill() } }
function Js($page, $code) { try { Js1 $page $code } catch { Write-Host "      (no look inside $page`: $($_.Exception.Message))" } }
function Groove { "$(Js 'SAMPLE' 'document.body.innerText + [...document.querySelectorAll("input")].map(i => i.value).join()')" -match 'Example groove|SAMPLE example' }
function Js1($page, $code) { $t = (Invoke-RestMethod http://127.0.0.1:9333/json) | Where-Object { $_.url -like "*$page*" -and $_.type -eq 'page' } | Select-Object -First 1
  $w = New-Object System.Net.WebSockets.ClientWebSocket; $n = [Threading.CancellationToken]::None; $w.ConnectAsync([Uri]$t.webSocketDebuggerUrl, $n).Wait()
  $m = [Text.Encoding]::UTF8.GetBytes((@{ id = 1; method = 'Runtime.evaluate'; params = @{ expression = $code; returnByValue = $true } } | ConvertTo-Json -Depth 5 -Compress))
  $w.SendAsync([ArraySegment[byte]]$m, 'Text', $true, $n).Wait(); $b = New-Object byte[] 65536; $r = $w.ReceiveAsync([ArraySegment[byte]]$b, $n).Result; $w.Dispose()
  ([Text.Encoding]::UTF8.GetString($b, 0, $r.Count) | ConvertFrom-Json).result.result.value }

function Tell($p) { Write-Host '---- what the window says'; try { $A::FromHandle($p.MainWindowHandle).FindAll($D, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ } | Select-Object -Unique -First 60 | Write-Host } catch { Write-Host $_ }
  Write-Host "---- web processes: $(Web)"; foreach ($f in 'launcher.log', 'crash.log') { $f = "$env:LOCALAPPDATA\4 Audio\Launcher\logs\$f"; if (Test-Path $f) { Get-Content $f -Tail 30 | Write-Host } } }
trap { Write-Host "$_"; Tell $p; break }
Write-Host "WebView2 runtime: $((Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}' -ErrorAction SilentlyContinue).pv)"

# the runner is an administrator, for whom WebView2 ignores its environment variables: the same settings as machine policy
function Policy($name, $value) { $k = "HKLM:\SOFTWARE\Policies\Microsoft\Edge\WebView2\$name"; if ($value) { New-Item $k -Force | Out-Null; New-ItemProperty $k -Name '4 Audio Launcher.exe' -Value $value -Force | Out-Null } elseif (Test-Path $k) { Remove-Item $k -Recurse } }
function Until([scriptblock] $what, $sec = 20) { for ($i = 0; $i -lt $sec * 2; $i++) { if (& $what) { return $true }; Start-Sleep -Milliseconds 500 }; $false }
Policy 'AdditionalBrowserArguments' '--remote-debugging-port=9333 --remote-allow-origins=*'        # so that this script can look inside the pages
$p = Start-It
Check 'nothing of the web is loaded at the start' (-not (Web))
Go $p 'NavGallery'
Check 'Audio Gallery opens inside the launcher' ([bool]($e = Named $p 'Audio Gallery - Web content' 40)); if (-not $e) { Shot $p 'gallery'; throw 'nothing more can be checked' }; Start-Sleep 2; Shot $p 'gallery'
Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'" | Select-Object -First 1 | ForEach-Object { Write-Host $_.CommandLine }
Js 'audio-gallery' 'window.mark = 7' | Out-Null
Go $p 'NavSample'; $e = Named $p 'Try the example' 40
Check 'SAMPLE opens inside the launcher' ([bool]$e)
Js 'SAMPLE' '[...document.querySelectorAll("button")].find(b => /Try the example/.test(b.textContent))?.click(); 1' | Out-Null
$ok = Until { Groove }; Check 'the example loads' $ok $(if (-not $ok) { Js 'SAMPLE' 'document.body.innerText.slice(0, 600)' }); Start-Sleep 2; Shot $p 'sample'
Check 'only one application is in view' ((Js 'audio-gallery' 'document.visibilityState') -eq 'hidden' -and (Js 'SAMPLE' 'document.visibilityState') -eq 'visible')
Go $p 'NavLibrary'; Check 'back in the Library' ([bool](Named $p 'Check for updates' 5)); Shot $p 'library'
$s = Find $p $A::AutomationIdProperty 'SettingsButton'; Go $p 'NavSample'; Press $s; Check 'Settings is not covered' ([bool](Named $p 'Close settings' 5) -and (Js 'SAMPLE' 'document.visibilityState') -eq 'hidden'); Shot $p 'settings'
Press (Named $p 'Close settings' 5); Start-Sleep 1; Check 'and SAMPLE is back' ((Js 'SAMPLE' 'document.visibilityState') -eq 'visible')
Go $p 'NavGallery'; Check 'Audio Gallery kept running' ((Js 'audio-gallery' 'window.mark') -eq 7)
Js 'audio-gallery' 'location.href = "https://example.com/"' | Out-Null; Start-Sleep 2
Check 'the view does not leave the application' ((Js 'audio-gallery' 'location.hostname') -eq 'r4n-wav.github.io')
# the page of an application in the Library leads here
Go $p 'NavLibrary'; Press (Named $p 'Open SAMPLE'); $e = Named $p 'Open SAMPLE in the launcher' 10; if ($e) { Press $e }; Start-Sleep 1
Check 'the button on its page opens it here' ((Js 'SAMPLE' 'document.visibilityState') -eq 'visible')
# an application in the middle of something is asked about before the window closes
Js 'audio-gallery' 'addEventListener("beforeunload", window.stop1 = (e) => e.preventDefault()); 1' | Out-Null
$p.CloseMainWindow() | Out-Null; Start-Sleep 3
$all = $A::RootElement.FindAll([System.Windows.Automation.TreeScope]::Subtree, (New-Object System.Windows.Automation.PropertyCondition $A::NameProperty, 'Cancel'))
$no = @($all | Where-Object { $_.Current.ProcessId -eq $p.Id })[0]
Shot $p 'busy'; Check 'closing during an upload asks first' ([bool]$no -and -not $p.HasExited); if ($no) { Press $no }; Start-Sleep 1
Js 'audio-gallery' 'removeEventListener("beforeunload", window.stop1); 1' | Out-Null
Close-It $p 'the window closes, and nothing stays behind'

$p = Start-It; Go $p 'NavSample'
Check 'SAMPLE still has its project after a restart' (Until { Groove } 40); Close-It $p 'closes again'

Start-Sleep 2; Remove-Item "$env:LOCALAPPDATA\4 Audio\Launcher\applications" -Recurse -Force        # a first visit: otherwise its own copy opens
Policy 'AdditionalBrowserArguments' '--host-resolver-rules="MAP * ~NOTFOUND"'
$p = Start-It; Go $p 'NavGallery'
$n = Named $p 'Audio Gallery could not be opened. Check the connection and try again.' 30
Check 'without a connection it says so' ([bool]$n -and [bool](Named $p 'Try again' 3) -and [bool](Named $p 'Open in the browser' 3)); Shot $p 'offline'; Close-It $p 'closes without a connection'

Policy 'AdditionalBrowserArguments' $null; Policy 'BrowserExecutableFolder' "$env:TEMP\no-webview2"
$p = Start-It; Go $p 'NavSample'
Check 'without WebView2 it says how to get it' ([bool](Named $p 'Get WebView2' 20)); Shot $p 'no-webview2'; Close-It $p 'closes without WebView2'
Policy 'BrowserExecutableFolder' $null
Get-Content "$env:LOCALAPPDATA\4 Audio\Launcher\logs\launcher.log" -Tail 40 | Set-Content "$Out\launcher-log.txt"
if ($bad) { Tell $p; throw "$bad checks failed" }
