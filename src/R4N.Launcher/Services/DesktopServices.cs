using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Services;

/// <summary>Artwork: downloaded once, checked against the catalog digest, cached by digest, decoded at the size it is shown.</summary>
public sealed class ImageLoader(SafeHttp http, string cacheDir)
{
    private readonly Dictionary<string, Task<ImageSource?>> _inflight = [];

    public Task<ImageSource?> LoadAsync(RemoteFile? art, int decodeWidth)
    {
        if (art is null || !CatalogValidator.IsSha(art.Sha256)) return Task.FromResult<ImageSource?>(null);
        var key = $"{art.Sha256}:{decodeWidth}";
        lock (_inflight)
        {
            if (!_inflight.TryGetValue(key, out var t)) _inflight[key] = t = LoadCoreAsync(art, decodeWidth);
            return t;
        }
    }

    private async Task<ImageSource?> LoadCoreAsync(RemoteFile art, int decodeWidth)
    {
        try
        {
            var file = Path.Combine(cacheDir, art.Sha256 + ".img");
            byte[] bytes;
            if (File.Exists(file) && Convert.ToHexStringLower(SHA256.HashData(bytes = await File.ReadAllBytesAsync(file))) == art.Sha256) { }
            else
            {
                using var resp = await http.GetAsync(art.Url, null, CancellationToken.None);
                if (!resp.IsSuccessStatusCode) return null;
                bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length > CatalogValidator.MaxArtwork || Convert.ToHexStringLower(SHA256.HashData(bytes)) != art.Sha256) return null;
                AtomicFile.WriteAllBytes(file, bytes);
            }
            return await Task.Run(() =>
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = decodeWidth;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();
                return (ImageSource)bmp;
            });
        }
        catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException or NotSupportedException or InvalidOperationException or TimeoutException)
        {
            return null;
        }
    }
}

public static class ClipboardService
{
    /// <summary>Puts exactly <paramref name="text"/> on the clipboard as Unicode text. Retries briefly while another
    /// app holds the clipboard; returns true only when the write succeeded.</summary>
    public static async Task<bool> CopyAsync(string text)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, text);
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch (System.Runtime.InteropServices.COMException) { await Task.Delay(40); }
            catch (System.Runtime.InteropServices.ExternalException) { await Task.Delay(40); }
        }
        return false;
    }
}

/// <summary>Plays one listening example at a time, only on request. The decoder is released as soon as playback
/// stops, ends, fails or the producer leaves the page; nothing plays by itself.</summary>
public sealed class PreviewPlayer
{
    private MediaPlayer? _player;
    public event Action? Stopped;
    public event Action<string>? Failed;
    public string? PlayingKey { get; private set; }
    public bool IsPlaying => _player is not null;
    public TimeSpan Position => _player?.Position ?? TimeSpan.Zero;
    public TimeSpan? Duration => _player is { NaturalDuration.HasTimeSpan: true } p ? p.NaturalDuration.TimeSpan : null;

    public void Play(string file, string key)
    {
        Stop();
        _player = new MediaPlayer();
        _player.MediaEnded += (_, _) => Stop();
        _player.MediaFailed += (_, e) => { Failed?.Invoke(e.ErrorException?.Message ?? "the file could not be decoded"); Stop(); };
        _player.Open(new Uri(file));
        _player.Play();
        PlayingKey = key;
    }

    public void Seek(TimeSpan to)
    {
        if (_player is null) return;
        var d = Duration;
        _player.Position = to < TimeSpan.Zero ? TimeSpan.Zero : d is { } dd && to > dd ? dd : to;
    }

    public void Stop()
    {
        if (_player is null) return;
        _player.Stop();
        _player.Close();
        _player = null;
        PlayingKey = null;
        Stopped?.Invoke();
    }
}

public enum DialogChoice { Primary, Secondary, Cancel }

/// <summary>Small dark dialogs. Destructive confirmations name the product and what will happen.</summary>
public static class Dialogs
{
    public static bool Confirm(string title, string message, string confirm, bool danger = false) =>
        Show(title, message, confirm, null, danger) == DialogChoice.Primary;

    public static DialogChoice Ask(string title, string message, string primary, string secondary, string cancelText = "Cancel") =>
        Show(title, message, primary, secondary, false, cancelText: cancelText);

    public static void Info(string title, string message) => Show(title, message, "OK", null, false, cancel: false);

    private static DialogChoice Show(string title, string message, string primary, string? secondary, bool danger, bool cancel = true, string cancelText = "Cancel")
    {
        var owner = Application.Current?.MainWindow;
        var result = DialogChoice.Cancel;
        var w = new Window
        {
            Title = title, Owner = owner?.IsVisible == true ? owner : null, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = owner?.IsVisible == true ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, MaxWidth = 560,
        };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current!.FindResource("Muted"), MaxWidth = 500 });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        Button Make(string text, DialogChoice choice, string style, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), IsDefault = isDefault, IsCancel = isCancel, Style = (Style)Application.Current!.FindResource(style) };
            b.Click += (_, _) => { result = choice; w.Close(); };
            return b;
        }
        if (cancel) buttons.Children.Add(Make(cancelText, DialogChoice.Cancel, "BaseButton", isCancel: true));
        if (secondary is not null) buttons.Children.Add(Make(secondary, DialogChoice.Secondary, "BaseButton"));
        var main = Make(primary, DialogChoice.Primary, danger ? "Danger" : "Primary", isDefault: !danger, isCancel: !cancel);
        buttons.Children.Add(main);
        panel.Children.Add(buttons);
        w.Content = panel;
        w.SourceInitialized += (_, _) => MainWindow.DarkTitleBar(w);
        w.Loaded += (_, _) => (danger ? (UIElement)buttons.Children[0] : main).Focus();
        w.ShowDialog();
        return result;
    }
}
