using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Services;

namespace R4N.Launcher.ViewModels;

/// <summary>Anything that floats in the Library: a plug-in or an application.</summary>
public interface ILibraryItem : INotifyPropertyChanged
{
    string Id { get; }
    string Name { get; }
    /// <summary>What a screen reader adds after the name: the status, or that this is an application.</summary>
    string OrbHelp { get; }
    /// <summary>What the glass ball shows inside (already refracted); null while it is being prepared.</summary>
    ImageSource? Orb { get; }
    /// <summary>No real screenshot exists yet: the ball is clear and its label says so.</summary>
    bool OrbMissing { get; }
    string OrbLabel { get; }
    OpSnapshot? Operation { get; }
    ICommand OpenCommand { get; }
    /// <summary>An operation was verified, once per attempt.</summary>
    event Action? Succeeded;
}

public sealed class LibrarySectionViewModel(string id, string title, IReadOnlyList<ILibraryItem> items)
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public IReadOnlyList<ILibraryItem> Items { get; } = items;
    public override string ToString() => Title;
}

/// <summary>One picture in the full-size viewer, from a plug-in page or an application page.</summary>
public sealed record ViewerItem(string Title, string Caption, string Alt, Func<Task<ImageSource?>> Load);

public sealed class ToolShotItem(ToolViewModel owner, ToolShot shot, int index) : ObservableObject
{
    private ImageSource? _image;
    public ToolShot Shot { get; } = shot;
    public string Title => Shot.Title;
    public string Caption => Shot.Caption;
    public string Alt => Shot.Alt;
    public string OpenName => $"View full size: {Shot.Title}";
    public ImageSource? Image { get => _image; set => Set(ref _image, value); }
    public ICommand OpenCommand => new RelayCommand(() => owner.Parent.OpenViewer(owner, index));
}

/// <summary>A web application in Tools and Applications: a page about it and a link. It has no installer, versions,
/// updates or status, and nothing here pretends otherwise.</summary>
public sealed class ToolViewModel : ObservableObject, ILibraryItem
{
    private readonly LibraryMap _map;
    private readonly LibraryPreferences _prefs;
    private readonly Action _savePrefs;
    private ImageSource? _orb;
    private bool _editing;
    private string _address = "";
    private string? _notice;
    private bool _mediaLoaded;

    public ToolViewModel(PluginsViewModel parent, LibraryTool tool, LibraryMap map, LibraryPreferences prefs, Action savePrefs)
    {
        Parent = parent; Tool = tool; _map = map; _prefs = prefs; _savePrefs = savePrefs;
        Shots = tool.Gallery.Select((g, i) => new ToolShotItem(this, g, i)).ToList();
    }

    public PluginsViewModel Parent { get; }
    public LibraryTool Tool { get; }
    public string Id => Tool.Id;
    public string Name => Tool.Name;
    public string Purpose => Tool.Purpose;
    public string SectionTitle => "Application";
    public IReadOnlyList<ToolCallout> Callouts => Tool.Callouts;
    public IReadOnlyList<ToolShotItem> Shots { get; }
    public override string ToString() => Name;

    public string OrbHelp => "Application, opens its page";
    public ImageSource? Orb { get => _orb; set => Set(ref _orb, value); }
    public bool OrbMissing => false;
    public string OrbLabel => Name;
    public OpSnapshot? Operation => null;
    public event Action? Succeeded { add { } remove { } }
    public ICommand OpenCommand => new RelayCommand(() => Parent.OpenTool(this));

    // ---- the link: resolved by id, the reviewed address or one entered on this PC ------------------------------

    private string? Destination => ToolLinks.Resolve(_map, _prefs.ToolLinks, Id);
    public bool HasLink => Destination is not null;
    public bool NoLink => !HasLink;
    /// <summary>It opens inside the launcher.</summary>
    public bool InMenu => ToolLinks.InSideMenu.Contains(Id);
    public string BrowserName => $"Open {Name} in your browser";
    public string LaunchText => InMenu ? $"Open {Name}" : HasLink ? $"Open {Name} ↗" : "Link unavailable";
    public string LaunchName => InMenu ? $"Open {Name} in the launcher" : HasLink ? $"Open {Name} in your browser" : $"{Name}: link unavailable";
    public string LinkNote => InMenu ? "Opens here, and stays in the menu on the left." : Destination is { } d ? $"Opens {ToolLinks.Host(d)} in your browser."
        : $"The address of {Name} has not been confirmed. If you run it yourself, enter its address; it is kept on this PC only.";
    public bool IsLocalLink => Tool.Destination is null && HasLink;
    public bool CanConfigure => Tool.Destination is null;
    public bool Editing { get => _editing; private set => Set(ref _editing, value); }
    public string Address { get => _address; set => Set(ref _address, value); }
    public string? Notice { get => _notice; private set => Set(ref _notice, value); }

    public ICommand LaunchCommand => InMenu ? new RelayCommand(() => Parent.RequestApplication(Id)) : BrowserCommand;
    public ICommand BrowserCommand => new RelayCommand(() =>
    {
        if (Destination is not { } url) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            Notice = null;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            Notice = "Windows could not open a browser. Copy the link and open it yourself.";
        }
    }, () => HasLink);

    public ICommand CopyLinkCommand => new AsyncCommand(async () =>
    {
        if (Destination is { } url) Notice = await ClipboardService.CopyAsync(url) ? "Link copied." : "The clipboard is in use by another app. Try again.";
    }, () => HasLink);

    public ICommand EditAddressCommand => new RelayCommand(() => { Address = _prefs.ToolLinks.GetValueOrDefault(Id, ""); Notice = null; Editing = true; }, () => CanConfigure);
    public ICommand CancelAddressCommand => new RelayCommand(() => { Editing = false; Notice = null; });
    public ICommand SaveAddressCommand => new RelayCommand(() =>
    {
        var text = Address.Trim();
        if (text.Length == 0) _prefs.ToolLinks.Remove(Id);
        else
        {
            if (Uri.TryCreate(text, UriKind.Absolute, out var u) && u.PathAndQuery == "/" && !text.EndsWith('/')) text += "/";
            if (ToolLinks.Check(text) is { } why) { Notice = $"That address cannot be used: {why}."; return; }
            _prefs.ToolLinks[Id] = text;
        }
        _savePrefs();
        Editing = false;
        Notice = null;
        foreach (var n in new[] { nameof(HasLink), nameof(NoLink), nameof(LaunchText), nameof(LaunchName), nameof(LinkNote), nameof(IsLocalLink) }) Raise(n);
        CommandManager.InvalidateRequerySuggested();
    });

    public async void EnsureMedia(OrbArt art)
    {
        if (_mediaLoaded) return;
        _mediaLoaded = true;
        foreach (var s in Shots) s.Image = await art.MediaAsync(s.Shot.File, 960);
    }
}
