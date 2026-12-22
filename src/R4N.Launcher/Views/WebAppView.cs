using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Views;

/// <summary>One application of ours (Audio Gallery, SAMPLE) in the workspace. Nothing is loaded before its first visit;
/// from then on it keeps running while another page is open. It shows only that application's own pages: every other
/// link goes to the browser. What the application stores stays in the launcher's data folder, apart from the browser's.</summary>
public sealed class WebAppView : Grid
{
    private static Task<CoreWebView2Environment>? _environment;
    private readonly string _name, _url;
    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 460 };
    private readonly WrapPanel _buttons = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 18, 0, 0) };
    private readonly StackPanel _note = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(32) };
    private WebView2? _web;
    private bool _starting;

    public WebAppView(LibraryTool tool, AppPaths paths, Log log)
    {
        (_name, _url, _paths, _log) = (tool.Name, tool.Destination!, paths, log);
        AutomationProperties.SetName(this, tool.Name);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        AutomationProperties.SetAutomationId(_text, "AppNote");
        _note.Children.Add(_text);
        _note.Children.Add(_buttons);
        Children.Add(_note);
    }

    public string AppName => _name;
    public bool IsOpen => _web is not null;

    /// <summary>Called whenever its place in the side menu is chosen.</summary>
    public async void Open()
    {
        if (_starting) return;
        if (_web is not null) { _web.Focus(); return; }
        _starting = true;
        Say($"Opening {_name}…");
        var web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x16, 0x16, 0x16), Visibility = Visibility.Hidden };
        try
        {
            AutomationProperties.SetName(web, _name);
            Children.Add(web);
            await web.EnsureCoreWebView2Async(await Environment(_paths));
            SetUp(web);
            _web = web;
            web.CoreWebView2.Navigate(_url);
        }
        catch (Exception ex)
        {
            _log.Error($"{_name} in the launcher", ex);
            Discard(web);
            if (ex is WebView2RuntimeNotFoundException)
                Say($"{_name} needs Microsoft Edge WebView2, which is missing on this PC. It is a free part of Windows.",
                    ("Get WebView2", () => Browser("https://developer.microsoft.com/microsoft-edge/webview2/")), ("Try again", Open), ("Open in the browser", () => Browser(_url)));
            else Failed("could not be opened");
        }
        finally { _starting = false; }
    }

    private static Task<CoreWebView2Environment> Environment(AppPaths paths)
    {
        if (_environment is { IsFaulted: false }) return _environment;
        // no sign-in with the Windows account, and no crash reports to Microsoft
        var options = new CoreWebView2EnvironmentOptions { AllowSingleSignOnUsingOSPrimaryAccount = false, IsCustomCrashReportingEnabled = true };
        return _environment = CoreWebView2Environment.CreateAsync(null, Path.Combine(paths.Root, "applications"), options);
    }

    private void SetUp(WebView2 web)
    {
        var core = web.CoreWebView2;
        var s = core.Settings;
        s.AreDevToolsEnabled = s.IsStatusBarEnabled = s.AreBrowserAcceleratorKeysEnabled = s.IsBuiltInErrorPageEnabled = false;
        s.IsPasswordAutosaveEnabled = s.IsGeneralAutofillEnabled = s.IsSwipeNavigationEnabled = false;
        s.AreHostObjectsAllowed = s.IsWebMessageEnabled = false;        // the page and the launcher cannot reach each other
        core.NavigationStarting += (_, e) =>
        {
            if (ToolLinks.Inside(_url, e.Uri)) return;
            e.Cancel = true;
            if (e.IsUserInitiated) Browser(e.Uri);
        };
        core.NewWindowRequested += (_, e) => { e.Handled = true; Browser(e.Uri); };
        core.NavigationCompleted += (_, e) =>
        {
            if (e.IsSuccess)
            {
                _note.Visibility = Visibility.Collapsed;
                web.Visibility = Visibility.Visible;
                if (IsVisible) web.Focus();
            }
            else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled) Dispatcher.BeginInvoke(() => { if (_web == web) { Discard(web); Failed("could not be opened. Check the connection and try again"); } });
        };
        core.ProcessFailed += (_, e) =>
        {
            _log.Warn($"{_name}: {e.ProcessFailedKind} {e.Reason}");
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited) _environment = null;
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)
                Dispatcher.BeginInvoke(() => { if (_web == web) { Discard(web); Failed("stopped unexpectedly"); } });
        };
    }

    /// <summary>True when the application is in the middle of something that closing would lose (Audio Gallery: an upload).
    /// It is asked the way a browser asks before it closes a page.</summary>
    public async Task<bool> IsBusyAsync() =>
        await Script("(()=>{const e=new Event('beforeunload',{cancelable:true});window.dispatchEvent(e);return e.defaultPrevented})()") == "true";

    /// <summary>Lets the application save (SAMPLE writes its project when its page goes away), then closes it.</summary>
    public async Task CloseAsync()
    {
        if (_web is not { } web) return;
        await Script("window.dispatchEvent(new Event('pagehide'))");
        await Task.Delay(250);
        Discard(web);
    }

    private async Task<string?> Script(string js)
    {
        if (_web?.CoreWebView2 is not { } core) return null;
        try { return await core.ExecuteScriptAsync(js).WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or System.Runtime.InteropServices.COMException) { return null; }
    }

    private void Discard(WebView2 web)
    {
        if (_web == web) _web = null;
        Children.Remove(web);
        web.Dispose();
    }

    private void Failed(string what) => Say($"{_name} {what}.", ("Try again", Open), ("Open in the browser", () => Browser(_url)));

    private void Say(string text, params (string Text, Action Do)[] actions)
    {
        _text.Text = text;
        _buttons.Children.Clear();
        foreach (var (label, act) in actions)
        {
            var b = new Button { Content = label, Margin = new Thickness(4) };
            b.Click += (_, _) => act();
            _buttons.Children.Add(b);
        }
        _note.Visibility = Visibility.Visible;
    }

    private void Browser(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return;
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException) { _log.Warn($"no browser: {ex.Message}"); }
    }
}
