using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using R4N.Launcher.Core.Library;

namespace R4N.Launcher.Views;

/// <summary>Plays one short film once into <see cref="Picture"/>. Pictures are decoded on one background thread a few ahead
/// of time; on a slow PC late ones are skipped, so the film always takes its own time and never holds up the window.
/// Disposing stops the thread and the frame clock.</summary>
public sealed class FilmPlayer : IDisposable
{
    private const int Ahead = 4;
    private readonly Action _started;
    private readonly Action<bool> _ended;
    private readonly CancellationTokenSource _stop = new();
    private readonly Queue<(int Index, byte[] Pixels)> _ready = new();
    private readonly Stack<byte[]> _spare = new();
    private readonly SemaphoreSlim _room = new(Ahead, Ahead);
    private readonly Stopwatch _clock = new();
    private StageFilm? _film;
    private volatile int _wanted;
    private bool _ticking, _broken;

    public WriteableBitmap? Picture { get; private set; }

    /// <param name="load">Reads and checks the film.</param>
    /// <param name="started">The first picture is in <see cref="Picture"/>.</param>
    /// <param name="ended">True after the last picture; false when the film could not be played.</param>
    public FilmPlayer(Func<Task<StageFilm?>> load, Action started, Action<bool> ended)
    {
        (_started, _ended) = (started, ended);
        Run(load);
    }

    private async void Run(Func<Task<StageFilm?>> load)
    {
        var film = await load();
        if (_stop.IsCancellationRequested) return;
        if (film is null) { _ended(false); return; }
        _film = film;
        Picture = new WriteableBitmap(film.Width, film.Height, 96, 96, PixelFormats.Bgr32, null);
        _ = Task.Run(() => Decode(film, _stop.Token));
        _ticking = true;
        CompositionTarget.Rendering += Tick;
    }

    private void Decode(StageFilm film, CancellationToken stop)
    {
        try
        {
            for (var i = 0; i < film.Count; i++)
            {
                _room.Wait(stop);
                if (i < _wanted && i < film.Count - 1) { _room.Release(); continue; }      // its moment has passed
                byte[]? px;
                lock (_ready) if (!_spare.TryPop(out px)) px = new byte[film.Width * film.Height * 4];
                var f = film.Frame(i);
                BitmapSource b = new JpegBitmapDecoder(new MemoryStream(f.Array!, f.Offset, f.Count, writable: false), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
                if (b.PixelWidth != film.Width || b.PixelHeight != film.Height) throw new FileFormatException("a picture of another size");
                if (b.Format != PixelFormats.Bgr32) b = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
                b.CopyPixels(px, film.Width * 4, 0);
                lock (_ready) _ready.Enqueue((i, px));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is FileFormatException or NotSupportedException or IOException or InvalidOperationException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException)
        {
            _broken = true;
        }
    }

    private void Tick(object? sender, EventArgs e)
    {
        if (_film is not { } film || !_ticking) return;
        if (_broken) { Halt(); _ended(false); return; }
        if (_clock.IsRunning) _wanted = film.At(_clock.Elapsed.TotalSeconds);
        (int Index, byte[] Pixels)? show = null;
        lock (_ready)
            while (_ready.TryPeek(out var next) && next.Index <= _wanted)
            {
                if (show is { } late) _spare.Push(late.Pixels);
                show = _ready.Dequeue();
                _room.Release();
            }
        if (show is not { } now) return;
        Picture!.WritePixels(new Int32Rect(0, 0, film.Width, film.Height), now.Pixels, film.Width * 4, 0);
        lock (_ready) _spare.Push(now.Pixels);
        if (!_clock.IsRunning) { _clock.Start(); _started(); }
        if (now.Index == film.Count - 1) { Halt(); _ended(true); }
    }

    private void Halt()
    {
        if (_ticking) CompositionTarget.Rendering -= Tick;
        _ticking = false;
        _stop.Cancel();
    }

    public void Dispose() => Halt();
}
