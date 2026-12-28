using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Core.Versioning;
using R4N.Launcher.Services;

namespace R4N.Launcher.ViewModels;

public sealed class PluginsViewModel : ObservableObject
{
    private readonly CatalogService _catalog;
    private readonly Detector _detector;
    private readonly OperationEngine _engine;
    private readonly PackageStore _packages;
    private readonly ReceiptStore _receipts;
    private readonly ReleaseHistoryStore _history;
    private readonly BatchCoordinator _batch = new();
    private readonly ImageLoader _images;
    private readonly PreviewPlayer _player = new();
    private readonly MinimumDisplay _floor = new();
    private readonly VersionRecovery _recovery;
    private readonly PresentationState _pageState;
    private readonly DispatcherTimer _audioTick;
    private AudioItem? _playingAudio;
    private readonly Settings _settings;
    private readonly AppPaths _paths;
    private readonly Log _log;
    private readonly SemVersion _launcherVersion;
    private readonly int _windowsBuild;
    private readonly DispatcherTimer _periodic;
    private readonly OperationLedger _ledger = new();
    private readonly LibraryMap _map = LibraryMap.Embedded();
    private readonly string _prefsFile;
    private OpTicket? _current;          // the operation the activity bar shows and Cancel stops
    private string _filter = "all", _search = "", _activity = "", _banner = "";
    private bool _busy, _cancellable, _checking;
    private ProductViewModel? _selected;
    private Tone _bannerTone;
    private int _detectGeneration;
    private long _detectedSequence = -1;

    public ObservableCollection<ProductViewModel> Products { get; } = [];
    /// <summary>The applications of Tools and Applications: links with a page, never products.</summary>
    public IReadOnlyList<ToolViewModel> Tools { get; }
    public LibraryPreferences Prefs { get; }
    public StageArt Art { get; }

    public PresentationLibrary Pages { get; }

    public PluginsViewModel(CatalogService catalog, Detector detector, OperationEngine engine, PackageStore packages, ReceiptStore receipts,
                            ReleaseHistoryStore history, ImageLoader images, PresentationLibrary pages, Settings settings, AppPaths paths, Log log,
                            SemVersion launcherVersion, int windowsBuild)
    {
        _catalog = catalog; _detector = detector; _engine = engine; _packages = packages; _receipts = receipts; _history = history; _images = images;
        Pages = pages;
        _recovery = new VersionRecovery(receipts, Path.Combine(paths.Root, "version-recovery.jsonl"));
        _pageState = new PresentationState(Path.Combine(paths.Root, "presentation-state.json"));
        Motion.Setting = settings.Motion;
        _settings = settings; _paths = paths; _log = log; _launcherVersion = launcherVersion; _windowsBuild = windowsBuild;
        _prefsFile = Path.Combine(Path.GetDirectoryName(paths.SettingsFile)!, "library-view.json");
        Prefs = LibraryPreferences.Load(_prefsFile);
        foreach (var x in _map.Problems) _log.Warn($"library: {x}");
        Art = new StageArt(log);
        Tools = _map.Tools.Select(t => new ToolViewModel(this, t, _map, Prefs, SavePrefs)).ToList();
        _catalog.Changed += s => Application.Current.Dispatcher.BeginInvoke(() => OnCatalog(s));
        // audio: one clip at a time; a position timer runs only while something plays
        _audioTick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _audioTick.Tick += (_, _) => { if (_playingAudio is { } a && _player.IsPlaying) a.Tick(_player.Position.TotalSeconds); };
        _player.Stopped += () => { _audioTick.Stop(); if (_playingAudio is { } a) { a.Playing = false; a.Tick(0); } _playingAudio = null; };
        _player.Failed += why => { if (_playingAudio is { } a) a.Error = $"The example could not be played: {why}. Other controls are unaffected."; };
        // low-frequency check while the window is open (no other timers run while idle)
        _periodic = new DispatcherTimer(DispatcherPriority.Background) { Interval = CatalogService.PeriodicInterval };
        _periodic.Tick += async (_, _) => await _catalog.RefreshAsync(manual: false);
    }

    // ---- startup ---------------------------------------------------------------------------------------------

    public async Task StartAsync()
    {
        Rebuild();                                        // the applications need no catalog
        OnCatalog(_catalog.LoadCache());                 // paint the cached catalog immediately
        _starting = _catalog.Current.Feed is null;
        var feed = _catalog.Current.Feed;
        if (feed is not null)
        {
            var recovered = await Task.Run(() => _engine.Recover(feed.Products));
            if (recovered is not null) SetBanner(recovered, Tone.Attention);
        }
        _periodic.Start();
        if (_catalog.IsStale) await _catalog.RefreshAsync(manual: false);
        _starting = false;
        if (_stageItem is null) Rebuild();               // no catalog at all: the applications are still there
    }

    public void Stop()
    {
        SavePrefs();                                      // the picture the producer left on
        _periodic.Stop();
        _player.Stop();
    }

    // ---- catalog ---------------------------------------------------------------------------------------------

    public string CatalogText { get; private set; } = "Loading the catalog…";
    public Tone CatalogTone { get; private set; }
    public bool Refreshing => _catalog.Current.Refreshing || _manualPending;
    /// <summary>Check for updates: always reads the catalog again (a click never waits for the 6-hour schedule or
    /// for "checked a moment ago"); a click while a check runs joins it. Busy shows at once.</summary>
    public ICommand RefreshCommand => new AsyncCommand(RefreshAsync);

    public async Task RefreshAsync()
    {
        _manualPending = true;
        (CatalogText, CatalogTone) = ("Checking for updates…", Tone.Neutral);
        Raise(nameof(CatalogText)); Raise(nameof(CatalogTone)); Raise(nameof(Refreshing));
        try { await _catalog.RefreshAsync(manual: true); }
        finally { _manualPending = false; RefreshStatusText(); Raise(nameof(Refreshing)); }
    }

    private bool _manualPending;

    private void OnCatalog(CatalogState s)
    {
        (CatalogText, CatalogTone) = Describe(s);
        Raise(nameof(CatalogText)); Raise(nameof(CatalogTone)); Raise(nameof(Refreshing));
        CommandManager.InvalidateRequerySuggested();   // "Check for updates" becomes available again
        if (s.Feed is null) return;
        if (s.Feed.Sequence != _recoveredSequence)
        {
            _recoveredSequence = s.Feed.Sequence;
            try
            {
                foreach (var e in _recovery.Run(s.Feed)) _log.Info($"version recovered: {e.ProductId} {e.BuildId} {e.From} -> {e.To} ({e.Store})");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log.Warn($"version recovery deferred: {ex.Message}"); }
        }
        _history.Merge(s.Feed, DateTimeOffset.UtcNow);
        _history.Save();
        var ids = s.Feed.Products.Select(p => p.ProductId).ToHashSet();
        foreach (var gone in Products.Where(p => !ids.Contains(p.Id) && !p.Busy).ToList()) Products.Remove(gone);
        foreach (var product in s.Feed.Products)
        {
            var vm = Products.FirstOrDefault(p => p.Id == product.ProductId);
            if (vm is null)
            {
                vm = new ProductViewModel(this, product);
                Products.Add(vm);
            }
            if (!vm.Busy) Apply(vm, product, vm.Detection);
        }
        Rebuild();
        if (s.Feed.Sequence != _detectedSequence)
        {
            _detectedSequence = s.Feed.Sequence;   // detection reruns only when the catalog itself changed
            _ = DetectAllAsync();
        }
    }

    public void RefreshStatusText()
    {
        (CatalogText, CatalogTone) = Describe(_catalog.Current);
        Raise(nameof(CatalogText)); Raise(nameof(CatalogTone));
    }

    private long _recoveredSequence = -1;

    /// <summary>"Checked just now · 1 update", "Checked just now · no newer published versions", "Couldn't check:
    /// no connection · last checked 10:42". Every phrase is backed by the last check's outcome.</summary>
    private (string, Tone) Describe(CatalogState s)
    {
        string Ago(DateTimeOffset? t) => t is null ? "never" : (DateTimeOffset.UtcNow - t.Value) switch
        {
            var d when d < TimeSpan.FromMinutes(1) => "just now",
            var d when d < TimeSpan.FromHours(1) => $"{(int)d.TotalMinutes} min ago",
            var d when d < TimeSpan.FromDays(1) => $"{(int)d.TotalHours} h ago",
            _ => t.Value.ToLocalTime().ToString("d MMM HH:mm"),
        };
        var updates = Products.Count(p => p.HasUpdate);
        var found = updates switch { 0 => "no newer published versions", 1 => "1 update", var n => $"{n} updates" };
        var o = s.LastOutcome;
        if (s.Refreshing || _manualPending) return ("Checking for updates…", Tone.Neutral);
        if (o is { Result: CheckResult.Deferred }) return ($"{o.Message} Last checked {Ago(s.LastSuccessUtc)}.", Tone.Attention);
        if (s.Health == CatalogHealth.Expired)
            return ($"The saved catalog is out of date (signed until {s.Feed!.ExpiresUtc.ToLocalTime():d MMM}). Newer releases may exist. Last checked {Ago(s.LastSuccessUtc)}.", Tone.Attention);
        if (o is { Result: CheckResult.Failed } || s.Health == CatalogHealth.CheckFailed)
        {
            var why = o?.Error switch
            {
                CheckError.Offline => "no connection",
                CheckError.Timeout => "GitHub did not answer in time",
                CheckError.RateLimited => "GitHub is limiting requests",
                CheckError.Permission => "access to the catalog was refused",
                CheckError.NotFound => "the catalog is not at its address",
                CheckError.Invalid => "the catalog did not pass verification",
                _ => s.LastError ?? "the catalog server failed",
            };
            var retry = s.NextAttemptUtc is { } n && n > DateTimeOffset.UtcNow && o?.Error == CheckError.RateLimited ? $" Try again after {n.ToLocalTime():HH:mm}." : "";
            return s.Feed is null
                ? ($"Couldn't load the catalog: {why}.{retry}", Tone.Bad)
                : ($"Couldn't check for updates: {why} · last checked {Ago(s.LastSuccessUtc)}.{retry}", Tone.Attention);
        }
        if (s.Health == CatalogHealth.Current) return ($"Checked {Ago(s.LastSuccessUtc)} · {found}", updates > 0 ? Tone.Attention : Tone.Neutral);
        return ("Loading the catalog…", Tone.Neutral);
    }

    /// <summary>A product without a page (added to the catalog after this build) shows its catalog artwork.</summary>
    public Task<ImageSource?> LoadCatalogArtAsync(CatalogProduct p) => _images.LoadAsync(p.Artwork, 480);

    /// <summary>The one decision every surface reads (card, plug-in page, filter counts, batches, preflight).</summary>
    public Resolution Resolve(CatalogProduct p, Detection d) => ReleaseResolver.Resolve(p, d, _launcherVersion, _windowsBuild);

    private void Apply(ProductViewModel vm, CatalogProduct product, Detection d)
    {
        var res = Resolve(product, d);
        var problems = new List<string>();
        var view = PresentationSelector.Choose(product, res.Latest, Pages.Packaged(product.ProductId), _pageState.LastAccepted(product.ProductId), problems);
        foreach (var x in problems) _log.Warn(x);
        if (view.Page is { } page) _pageState.Accept(page);
        vm.Update(product, d, res, _history.For(product.ProductId), view);
    }

    /// <summary>Detection runs off the UI thread; browsing stays responsive. A result read before an operation of the
    /// same product started or ended is dropped: only the newest look at the PC counts.</summary>
    public async Task DetectAllAsync()
    {
        var gen = ++_detectGeneration;
        foreach (var vm in Products.ToList())
        {
            if (vm.Busy) continue;
            var product = vm.Product;
            var epoch = ++vm.DetectEpoch;
            Detection d;
            try { d = await Task.Run(() => _detector.Detect(product)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log.Warn($"detect {product.ProductId}: {ex.Message}"); continue; }
            if (gen != _detectGeneration) return;
            if (!vm.Busy && epoch == vm.DetectEpoch) Apply(vm, product, d);
        }
        Rebuild();
        RefreshStatusText();
    }

    // ---- filters ---------------------------------------------------------------------------------------------

    public string Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value)) { Rebuild(); Raise(nameof(FilterAll)); Raise(nameof(FilterInstalled)); Raise(nameof(FilterUpdates)); } }
    }
    public bool FilterAll { get => _filter == "all"; set { if (value) Filter = "all"; } }
    public bool FilterInstalled { get => _filter == "installed"; set { if (value) Filter = "installed"; } }
    public bool FilterUpdates { get => _filter == "updates"; set { if (value) Filter = "updates"; } }
    public string Search { get => _search; set { if (Set(ref _search, value)) Rebuild(); } }
    public string AllLabel => $"All  {Products.Count + Tools.Count}";
    public string InstalledLabel => $"Installed  {Products.Count(p => p.IsInstalled)}";
    public string UpdatesLabel => $"Updates  {Products.Count(p => p.HasUpdate)}";
    public bool Empty => Sections.Count == 0;
    public string EmptyText => _search.Length > 0 ? $"Nothing matches \"{_search.Trim()}\"." : _filter switch
    {
        "updates" => "Nothing installed has a newer published version.",
        "installed" => "No 4 Audio plug-ins are installed yet.",
        _ => Products.Count == 0 ? "The catalog has not been loaded yet." : "Nothing to show.",
    };
    /// <summary>The one next step for an empty result.</summary>
    public string EmptyAction => _search.Length > 0 ? "Clear search" : _filter != "all" ? "Show all" : "Check for updates";
    public ICommand EmptyActionCommand => new RelayCommand(() =>
    {
        if (_search.Length > 0) { Search = ""; Raise(nameof(Search)); }
        else if (_filter != "all") Filter = "all";
        else RefreshCommand.Execute(null);
        RaiseCounts();
    });

    // ---- the Library: one picture at a time, or the list -------------------------------------------------------

    public IReadOnlyList<LibrarySectionViewModel> Sections { get; private set; } = [];
    /// <summary>What was shown before and after a change, so the view can keep the focus on the same product.</summary>
    public event Action<IReadOnlyList<string>, IReadOnlyList<string>>? SectionsChanged;
    private string _shape = "";
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    /// <summary>Sorts everything into its section again. The visible elements are only rebuilt when the order changed.</summary>
    private void Rebuild()
    {
        var entries = Products.Select(p => new LibraryEntry(p.Id, p.Name, _map.SectionOf(p.Id), false, p.IsInstalled, p.HasUpdate, [p.Description, p.Category, p.Purpose]))
            .Concat(_batch.Active ? [] : Tools.Select(t => new LibraryEntry(t.Id, t.Name, t.Tool.Section, true, false, false, [t.Purpose, .. t.Callouts.Select(c => c.Title)]))).ToList();
        var view = LibraryProjection.Build(_map, entries, _filter, _search);
        foreach (var x in view.Problems) if (_reported.Add(x)) _log.Warn($"library: {x}");
        var shape = string.Join('|', view.Groups.Select(g => g.Id + ":" + string.Join(',', g.Ids)));
        if (shape != _shape)
        {
            var before = Sections.SelectMany(g => g.Items).Select(i => i.Id).ToList();
            _shape = shape;
            var items = Products.Cast<ILibraryItem>().Concat(Tools).DistinctBy(i => i.Id).ToDictionary(i => i.Id, StringComparer.Ordinal);
            Sections = view.Groups.Select(g => new LibrarySectionViewModel(g.Id, g.Title, g.Ids.Select(id => items[id]).ToList())).ToList();
            Raise(nameof(Sections));
            SectionsChanged?.Invoke(before, view.Order.ToList());
        }
        RebuildStage(entries);
        RaiseCounts();
    }

    /// <summary>Everything, in the Library's fixed order; the list's filter and search do not hide it here.</summary>
    public IReadOnlyList<ILibraryItem> StageItems { get; private set; } = [];
    private ILibraryItem? _stageItem;
    private bool _stageLoading;

    /// <summary>The plug-in or application whose picture fills the window. The choice is kept for the next start.</summary>
    public ILibraryItem? StageItem
    {
        get => _stageItem;
        set
        {
            if (value is null || _stageLoading) return;          // the list lets go of its selection while it is refilled
            if (Set(ref _stageItem, value)) Prefs.StageItem = value.Id;
        }
    }

    private void RebuildStage(IEnumerable<LibraryEntry> entries)
    {
        if (_batch.Active) return;                               // a batch lists plug-ins only
        var items = Products.Cast<ILibraryItem>().Concat(Tools).DistinctBy(i => i.Id).ToDictionary(i => i.Id, StringComparer.Ordinal);
        var next = LibraryProjection.Build(_map, entries, "all", null).Order.Select(id => items[id]).ToList();
        if (!next.SequenceEqual(StageItems))
        {
            _stageLoading = true;
            StageItems = next;
            Raise(nameof(StageItems));
            _stageLoading = false;
        }
        // before the catalog is read only the applications are known: a remembered plug-in is waited for
        var want = Prefs.StageItem ?? _stageItem?.Id;
        var pick = next.FirstOrDefault(i => i.Id == want) ?? (Products.Count > 0 || _catalog.Current.Feed is not null || !_starting ? _stageItem is { } s && next.Contains(s) ? s : next.FirstOrDefault() : null);
        if (pick is null) return;
        var kept = Prefs.StageItem;
        if (!ReferenceEquals(pick, _stageItem)) { _stageItem = pick; }
        Prefs.StageItem = kept ?? pick.Id;
        Raise(nameof(StageItem));
    }

    private bool _starting = true;

    public void StepStage(int by)
    {
        var at = _stageItem is null ? -1 : StageItems.ToList().IndexOf(_stageItem);
        if (StageRow.Step(at, StageItems.Count, by) is >= 0 and var i) StageItem = StageItems[i];
    }

    /// <summary>For the acceptance measurements: the first picture is up.</summary>
    public event Action? PictureShown;
    public bool PictureUp { get; private set; }
    public void StageShown() { PictureUp = true; PictureShown?.Invoke(); }

    private bool _batchManage;
    /// <summary>Choosing several products needs their versions and actions, so a batch always shows the rows.</summary>
    public bool ShowManage => Prefs.Mode == "manage" || _batchManage || _searching;
    public bool ShowStage => !ShowManage;
    public bool ModeStage { get => ShowStage; set { if (value) SetMode("orbs"); } }        // "orbs": the word 2.0.0-beta.1 wrote for the start view
    public bool ModeManage { get => ShowManage; set { if (value) SetMode("manage"); } }
    private bool _searching;
    /// <summary>Search from the picture: the list, for this once; the view the producer chose stays chosen.</summary>
    public ICommand SearchCommand => new RelayCommand(() => { if (!IsGrid) ClosePage(); if (!ShowManage) { _searching = true; RaiseMode(); } SearchAsked?.Invoke(); });
    public event Action? SearchAsked;
    public ICommand ShowListCommand => new RelayCommand(() => SetMode("manage"));
    private bool EndSearch()
    {
        if (!_searching) return false;
        _searching = false;
        Search = "";
        Raise(nameof(Search));
        RaiseMode();
        return true;
    }
    private void SetMode(string mode)
    {
        if (Prefs.Mode == mode && !_searching) return;
        _searching = false;
        if (mode != "manage" && _search.Length > 0) { Search = ""; Raise(nameof(Search)); }
        Prefs.Mode = mode;
        SavePrefs();
        RaiseMode();
    }
    private void RaiseMode()
    {
        foreach (var n in new[] { nameof(ShowManage), nameof(ShowStage), nameof(ModeStage), nameof(ModeManage), nameof(StageUp) }) Raise(n);
        if (ShowManage) foreach (var p in Products) p.EnsureCover();
    }
    public void SavePrefs() { if (!Prefs.Save(_prefsFile)) _log.Warn("library view preferences could not be saved"); }

    private void RaiseCounts()
    {
        Raise(nameof(InstallEligibleCount)); Raise(nameof(UpdateEligibleCount));
        Raise(nameof(AllLabel)); Raise(nameof(InstalledLabel)); Raise(nameof(UpdatesLabel)); Raise(nameof(Empty)); Raise(nameof(EmptyText)); Raise(nameof(EmptyAction));
    }

    // ---- navigation: grid <-> plug-in page -----------------------------------------------------------------

    /// <summary>The page shown: a plug-in, an application, or none (the Library). The route is the ID, so a catalog
    /// refresh never swaps the page under the producer.</summary>
    public ProductViewModel? Selected { get => _selected; private set { if (Set(ref _selected, value)) RaisePage(); } }
    private ToolViewModel? _selectedTool;
    public ToolViewModel? SelectedTool { get => _selectedTool; private set { if (Set(ref _selectedTool, value)) RaisePage(); } }
    private void RaisePage() { Raise(nameof(HasSelection)); Raise(nameof(HasTool)); Raise(nameof(IsGrid)); Raise(nameof(StageUp)); Raise(nameof(PageName)); }
    /// <summary>The picture fills the window: no page is open and the list is not shown.</summary>
    public bool StageUp => IsGrid && ShowStage;
    public bool HasSelection => _selected is not null;
    public bool HasTool => _selectedTool is not null;
    public bool IsGrid => _selected is null && _selectedTool is null;
    public string? PageName => _selected?.Name ?? _selectedTool?.Name;
    public string? ReturnTo { get; private set; }
    public event Action<bool>? Navigated;   // true: entered a page; false: back to the grid

    public void OpenDetail(ProductViewModel vm)
    {
        if (_batch.Active) return;
        ReturnTo = vm.Id;
        StageItem = vm;
        Selected = vm;
        _ = LoadStill(vm);
        vm.EnsurePageMedia();
        Navigated?.Invoke(true);
    }

    public void OpenTool(ToolViewModel t)
    {
        if (_batch.Active) return;
        ReturnTo = t.Id;
        StageItem = t;
        SelectedTool = t;
        _ = LoadStill(t);
        t.EnsureMedia(Art);
        Navigated?.Invoke(true);
    }

    private async Task LoadStill(ILibraryItem item)
    {
        item.Still ??= await Art.StillAsync(item.Id, 1024);
    }

    public ICommand BackCommand => new RelayCommand(() =>
    {
        if (ViewerOpen) CloseViewer(); else if (!IsGrid) ClosePage(); else if (EndSearch()) Navigated?.Invoke(false);
    });

    /// <summary>Home: closes the viewer and the page; filters, search, batch selection and scroll stay as they were.
    /// Running operations carry on. Idempotent; adds no history.</summary>
    public void GoHome() { CloseViewer(); ClosePage(); EndSearch(); }

    private void ClosePage()
    {
        if (IsGrid) return;
        StopAudio();
        if (_selected is { } p) p.Still = null;             // large, and quick to read again
        Selected = null;
        if (_selectedTool is { } t) t.Still = null;
        SelectedTool = null;
        Navigated?.Invoke(false);
    }

    // ---- screenshot viewer ------------------------------------------------------------------------------------

    private IReadOnlyList<ViewerItem>? _viewer;
    private int _viewerIndex;
    public bool ViewerOpen => _viewer is not null;
    public ViewerItem? ViewerShot => _viewer is { } v && _viewerIndex < v.Count ? v[_viewerIndex] : null;
    private ImageSource? _viewerImage;
    public ImageSource? ViewerImage { get => _viewerImage; private set => Set(ref _viewerImage, value); }
    public string ViewerPosition => _viewer is { } v ? $"{_viewerIndex + 1} of {v.Count}" : "";
    public void OpenViewer(ProductViewModel vm, int index) => OpenViewer(vm.Shots.Select(s => new ViewerItem(s.Title, s.Caption, s.Alt, () => Pages.ImageAsync(s.Asset, 2048))).ToList(), index);
    public void OpenViewer(ToolViewModel t, int index) => OpenViewer(t.Shots.Select(s => new ViewerItem(s.Title, s.Caption, s.Alt, () => Art.MediaAsync(s.Shot.File, 0))).ToList(), index);
    private void OpenViewer(IReadOnlyList<ViewerItem> items, int index)
    {
        if (items.Count == 0) return;
        _viewer = items;
        _viewerIndex = Math.Clamp(index, 0, items.Count - 1);
        Raise(nameof(ViewerOpen));
        RaiseViewer();
    }
    public void CloseViewer() { if (_viewer is null) return; _viewer = null; ViewerImage = null; Raise(nameof(ViewerOpen)); }
    public ICommand CloseViewerCommand => new RelayCommand(CloseViewer);
    public ICommand NextShotCommand => new RelayCommand(() => Step(1), () => _viewer is { Count: > 1 });
    public ICommand PrevShotCommand => new RelayCommand(() => Step(-1), () => _viewer is { Count: > 1 });
    private void Step(int d) { if (_viewer is null) return; _viewerIndex = (_viewerIndex + d + _viewer.Count) % _viewer.Count; RaiseViewer(); }
    private async void RaiseViewer()
    {
        Raise(nameof(ViewerShot)); Raise(nameof(ViewerPosition));
        ViewerImage = null;
        var shot = ViewerShot;
        if (shot is null) return;
        var img = await shot.Load();
        if (shot == ViewerShot) ViewerImage = img;
    }

    // ---- operations ------------------------------------------------------------------------------------------

    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) { foreach (var p in Products) p.RefreshAll(); CommandManager.InvalidateRequerySuggested(); } } }
    public string Activity { get => _activity; private set => Set(ref _activity, value); }
    public bool Cancellable { get => _cancellable; private set => Set(ref _cancellable, value); }
    public ICommand CancelCommand => new RelayCommand(() => { if (_current is { } t) _ledger.Cancel(t); }, () => Cancellable);

    public async void Start(ProductViewModel vm, OpKind kind, CatalogRelease? release)
    {
        if (Busy || vm.Busy) return;
        var name = vm.Name;
        var where = vm.Detection.BundlePath ?? "the VST3 folder";
        switch (kind)
        {
            case OpKind.Uninstall when !Dialogs.Confirm($"Remove {name}?",
                $"This runs {name}'s uninstaller for all users of this PC and removes {where}. Your presets, settings and projects are not touched. Files you added inside the plug-in folder are copied to Documents\\4 Audio\\Launcher first.",
                $"Remove {name}", danger: true):
                return;
            case OpKind.Rollback when !Dialogs.Confirm($"Install {name} {release!.Version}?",
                $"{name} {vm.InstalledVersion} will be replaced by the older version {release.Version} (for all users). You can update again at any time.", $"Install {release.Version}"):
                return;
            case OpKind.Reinstall when vm.Detection.Build is null && !Dialogs.Confirm($"Reinstall {name}?",
                $"The installed copy of {name} cannot be matched to a published build, so it cannot be repaired file by file. Reinstalling puts {name} {release!.Version} in place for all users.", $"Reinstall {release.Version}"):
                return;
        }
        if (Busy || vm.Busy) return;                     // something started while the question was open
        // Repair is a maintenance task: a quick success stays visible for its sampled 2-3 s floor (never added to slow
        // work, never to a failure); the work itself starts now
        var shown = kind == OpKind.Repair ? _floor.Begin("repair:" + vm.Id) : null;
        OpResult result;
        Busy = true;
        try { result = await ExecuteAsync(vm, kind, release, bar: true); }
        finally { Busy = false; }                        // the real work is over: other products can be worked on
        // from here on this method touches only its own product: another operation may own the bar and Cancel by now
        if (shown is not null) await _floor.CompleteAsync(shown, result.Success);
        vm.EndOperation(result, kind, release);
        SetBanner($"{name}: {result.Message}", vm.ResultTone);
        Rebuild();
        ProtectAndEvict();
        if (result.Success) _log.Info($"{kind} {vm.Id} done");
    }

    /// <summary>One attempt, whoever asked for it (a button, a batch, the fleet repair): a ticket of its own, progress only
    /// through the ledger, the ticket retired before anything else is awaited, then a fresh look at the PC. Success is only
    /// returned when that look agrees. Runs on the UI thread; the caller shows the result (<c>EndOperation</c>).</summary>
    private async Task<OpResult> ExecuteAsync(ProductViewModel vm, OpKind kind, CatalogRelease? release, bool check = false, bool bar = false, CancellationToken outer = default)
    {
        var product = vm.Product;
        var ticket = _ledger.Begin(vm.Id, kind, check || kind == OpKind.Repair ? "Checking files" : kind == OpKind.Uninstall ? "Preparing removal" : "Starting", check);
        if (ticket is null) return new OpResult(false, OpStage.Failed, $"{vm.Name} is already being worked on.");
        vm.DetectEpoch++;                                // a detection that is still reading saw the state before this
        vm.BeginOperation(_ledger[vm.Id]!.Message);
        if (bar)
        {
            _current = ticket;
            Cancellable = kind != OpKind.Uninstall;
            Activity = $"{kind} {vm.Name}{(release is null ? "" : " " + release.Version)}";
        }
        var committed = false;
        var progress = new Progress<OpProgress>(p =>
        {
            if (!_ledger.Progress(ticket, p)) return;    // late, repeated or not this attempt's
            vm.OnProgress(p);
            if (_current != ticket) return;
            Activity = $"{vm.Name}: {p.Message}";
            // past the last safe point (a repair's first look at the files is still before it)
            committed |= p.Stage == OpStage.Installing || (p.Stage == OpStage.Verifying && kind != OpKind.Repair);
            if (committed) Cancellable = false;
        });
        OpResult r;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ticket.Token, outer);
            r = await Task.Run(() => check ? _engine.CheckAsync(product, progress, linked.Token) : _engine.RunAsync(new OpRequest(product, kind, release), progress, linked.Token));
        }
        catch (Exception ex) { r = new OpResult(false, OpStage.Failed, ex.Message); }
        finally
        {
            _ledger.Finish(ticket);
            if (_current == ticket) { _current = null; Cancellable = false; Activity = ""; }
        }
        if (check) return r;
        var epoch = ++vm.DetectEpoch;
        try
        {
            var latest = _catalog.Current.Feed?.Products.FirstOrDefault(p => p.ProductId == vm.Id) ?? product;
            var now = await Task.Run(() => _detector.Detect(latest));
            if (epoch == vm.DetectEpoch) Apply(vm, latest, now);
            return OperationLedger.Reconcile(r, kind, release, vm.Name, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"detect {vm.Id}: {ex.Message}");
            return r.Success ? r with { Success = false, Stage = OpStage.Failed, Message = $"{r.Message} Checking the result again failed: {ex.Message}" } : r;
        }
    }

    /// <summary>Batches and the fleet repair continue on worker threads; everything that touches the window comes back here.</summary>
    private static Task<T> OnUi<T>(Func<Task<T>> work) => Application.Current.Dispatcher.InvokeAsync(work).Task.Unwrap();

    /// <summary>Check files: read-only, runs at once; a quick success is shown after its sampled 2-3 s floor.</summary>
    public async Task CheckAsync(ProductViewModel vm)
    {
        if (_floor.IsActive("check:" + vm.Id)) return;          // the same task is already on screen
        if (vm.Busy) return;
        var shown = _floor.Begin("check:" + vm.Id);
        var r = await ExecuteAsync(vm, OpKind.Repair, null, check: true);
        await _floor.CompleteAsync(shown, r.Success);
        vm.EndOperation(r, OpKind.Repair, null, check: true);
    }

    public bool Checking { get => _checking; private set { if (Set(ref _checking, value)) { CommandManager.InvalidateRequerySuggested(); Raise(nameof(FleetBusy)); Raise(nameof(FleetIndeterminate)); } } }
    public bool FleetBusy => _checking;
    public bool FleetIndeterminate => _checking && !Motion.Reduced;

    // ---- Repair (Settings): scan everything read-only first, then repair confirmed damage only ----------------

    private ScanReport? _scan;
    private string _repairText = "Checks every installed 4 Audio plug-in against its published files without changing anything. Then you choose whether to repair what is damaged.";
    public ObservableCollection<string> RepairLines { get; } = [];
    public string RepairText { get => _repairText; private set => Set(ref _repairText, value); }
    public bool CanRepairDamaged => _scan is { NothingToRepair: false } && !Busy && !Checking;
    public string RepairDamagedText => _scan is { } s && s.Damaged.Count > 0 ? $"Repair {s.Damaged.Count} damaged" : "Repair damaged";
    public ICommand ScanCommand => new AsyncCommand(ScanAsync, () => !Busy && !Checking);
    public ICommand RepairDamagedCommand => new AsyncCommand(RepairDamagedAsync, () => CanRepairDamaged);

    private FleetRepair Fleet() => new(
        (p, ct) => OnUi(async () =>
        {
            if (Products.FirstOrDefault(x => x.Id == p.ProductId) is not { Busy: false } vm) return await Task.Run(() => _engine.CheckAsync(p, null, ct));
            var r = await ExecuteAsync(vm, OpKind.Repair, null, check: true, outer: ct);
            vm.EndCheck();                                  // the report shows the result, after every product was looked at
            return r;
        }),
        (p, ct) => OnUi(async () =>
        {
            var vm = Products.First(x => x.Id == p.ProductId);
            var r = await ExecuteAsync(vm, OpKind.Repair, null, outer: ct);
            vm.EndOperation(r, OpKind.Repair, null);
            return r;
        }));

    public async Task ScanAsync()
    {
        Checking = true;
        _scan = null;
        RepairLines.Clear();
        RepairText = "Checking every installation… Nothing is changed while checking.";
        var ticket = _floor.Begin("fleet-scan");            // one interval for the whole job
        try
        {
            var installed = Products.Where(p => p.IsInstalled).OrderBy(p => p.Name).Select(p => p.Product).ToList();
            ScanReport report;
            try
            {
                report = await Fleet().ScanAsync(installed, new Progress<(int Done, int Total, string Name)>(x =>
                    { if (x.Done < x.Total) RepairText = $"Checking {x.Name} ({x.Done + 1} of {x.Total})… Nothing is changed while checking."; }), CancellationToken.None);
            }
            catch
            {
                await _floor.CompleteAsync(ticket, false);
                throw;
            }
            await _floor.CompleteAsync(ticket, true);
            _scan = report;
            foreach (var i in report.Items)
            {
                RepairLines.Add($"{i.Product.DisplayName}: {i.Message}");
                Products.FirstOrDefault(p => p.Id == i.Product.ProductId)?.ShowResult(i.Message, i.Verdict switch
                {
                    ScanVerdict.Healthy => Tone.Good, ScanVerdict.Damaged => Tone.Bad, _ => Tone.Attention,
                });
            }
            RepairText = report.Summary;
        }
        finally { Checking = false; RaiseRepair(); }
    }

    public async Task RepairDamagedAsync()
    {
        if (_scan is not { NothingToRepair: false } scan) return;
        if (!Dialogs.Confirm($"Repair {scan.Damaged.Count} plug-in{(scan.Damaged.Count == 1 ? "" : "s")}?",
                $"{string.Join(", ", scan.Damaged.Select(d => d.Product.DisplayName))} will be restored to the exact version that is installed, one at a time. Healthy plug-ins are not touched. Each repair may show a Windows permission prompt.",
                "Repair")) return;
        Busy = true;
        Checking = true;
        var ticket = _floor.Begin("fleet-repair");
        try
        {
            IReadOnlyList<RepairOutcome> outcomes;
            try
            {
                outcomes = await Fleet().RepairAsync(scan, new Progress<(int Done, int Total, string Name)>(x =>
                    { if (x.Done < x.Total) RepairText = $"Repairing {x.Name} ({x.Done + 1} of {x.Total})…"; }), CancellationToken.None);
            }
            catch
            {
                await _floor.CompleteAsync(ticket, false);
                throw;
            }
            await _floor.CompleteAsync(ticket, outcomes.All(o => o.Success));
            RepairLines.Clear();
            foreach (var o in outcomes) RepairLines.Add(o.Message);
            var failed = outcomes.Count(o => !o.Success);
            RepairText = failed == 0 ? $"Repaired {outcomes.Count}. Healthy plug-ins were not touched." : $"{failed} of {outcomes.Count} repairs did not finish. Details are listed below.";
        }
        finally
        {
            _scan = null;
            Busy = false;
            Checking = false;
            RaiseRepair();
            await DetectAllAsync();
        }
    }

    private void RaiseRepair() { Raise(nameof(CanRepairDamaged)); Raise(nameof(RepairDamagedText)); CommandManager.InvalidateRequerySuggested(); }

    // ---- Install multiple / Update multiple -------------------------------------------------------------------

    private bool _batchRunning;
    private CancellationTokenSource? _batchCts;
    public bool BatchActive => _batch.Active;
    public BatchMode BatchModeValue => _batch.Mode;
    public bool BatchRunning { get => _batchRunning; private set { if (Set(ref _batchRunning, value)) CommandManager.InvalidateRequerySuggested(); } }
    public string BatchTitle => _batch.Mode == BatchMode.Install ? "Install multiple" : "Update multiple";
    public string BatchCount => _batch.Selected.Count == 0 ? "Nothing selected" : $"{_batch.Selected.Count} selected";
    public string BatchRunText => (_batch.Mode == BatchMode.Install ? "Install " : "Update ") + _batch.Selected.Count;
    public int InstallEligibleCount => Products.Count(p => p.Resolution.CanInstall);
    public int UpdateEligibleCount => Products.Count(p => p.HasUpdate);
    public ICommand InstallMultipleCommand => new RelayCommand(() => EnterBatch(BatchMode.Install), () => !Busy && !_batch.Active && InstallEligibleCount > 0);
    public ICommand UpdateMultipleCommand => new RelayCommand(() => EnterBatch(BatchMode.Update), () => !Busy && !_batch.Active && UpdateEligibleCount > 0);
    public ICommand SelectAllEligibleCommand => new RelayCommand(() =>
    {
        _batch.SelectAllEligible(Products.Where(p => !p.Busy).Select(p => p.Resolution));
        foreach (var p in Products) p.SetBatchSelected(_batch.Selected.Contains(p.Id));
        RaiseBatch();
    }, () => _batch.Active && !BatchRunning);
    public ICommand RunBatchCommand => new AsyncCommand(RunBatchAsync, () => _batch.Active && !BatchRunning && _batch.Selected.Count > 0 && !Busy);
    public ICommand ExitBatchCommand => new RelayCommand(() =>
    {
        if (BatchRunning) { _batchCts?.Cancel(); return; }
        ExitBatch();
    });

    private void EnterBatch(BatchMode mode)
    {
        ClosePage();
        _batch.Enter(mode);                                  // a fresh, empty selection every time
        _batchManage = true;
        foreach (var p in Products) { p.SetBatchSelected(false); p.ShowBatch(null, Tone.Neutral); }
        Filter = mode == BatchMode.Update ? "updates" : "all";
        Rebuild();
        RaiseMode();
        RaiseBatch();
    }

    private void ExitBatch()
    {
        _batch.Exit();
        _batchManage = false;
        foreach (var p in Products) p.SetBatchSelected(false);
        Rebuild();
        RaiseMode();
        RaiseBatch();
    }

    public bool ToggleBatch(ProductViewModel vm)
    {
        if (BatchRunning) return false;
        var ok = _batch.Toggle(vm.Id, vm.Resolution);
        RaiseBatch();
        return ok;
    }

    private void RaiseBatch()
    {
        foreach (var n in new[] { nameof(BatchActive), nameof(BatchTitle), nameof(BatchCount), nameof(BatchRunText), nameof(BatchModeValue) }) Raise(n);
        foreach (var p in Products) p.RefreshAll();
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task RunBatchAsync()
    {
        var mode = _batch.Mode;
        var names = Products.Where(p => _batch.Selected.Contains(p.Id)).OrderBy(p => p.Name).Select(p => p.Name).ToList();
        if (!Dialogs.Confirm(mode == BatchMode.Install ? $"Install {names.Count} plug-ins?" : $"Update {names.Count} plug-ins?",
                $"{string.Join(", ", names)} will be {(mode == BatchMode.Install ? "installed" : "updated")} one at a time, for all users of this PC. Each installer may show a Windows permission prompt. Close your DAW first.",
                BatchRunText)) return;
        BatchRunning = true;
        Busy = true;
        _batchCts = new CancellationTokenSource();
        var order = Products.OrderBy(p => p.Name).Select(p => p.Product).ToList();
        try
        {
            var items = await _batch.RunAsync(order,
                p => Resolve(p, Products.First(x => x.Id == p.ProductId).Detection),
                (p, kind, rel, ct) => OnUi(async () =>
                {
                    var vm = Products.First(x => x.Id == p.ProductId);
                    Activity = $"{BatchTitle}: {vm.Name} {rel.Version}";
                    var r = await ExecuteAsync(vm, kind, rel, outer: ct);
                    vm.EndOperation(r, kind, rel);
                    Rebuild();
                    return r;
                }),
                item => Application.Current.Dispatcher.Invoke(() => Products.FirstOrDefault(x => x.Id == item.Product.ProductId)?.ShowBatch(
                    item.State switch
                    {
                        BatchItemState.Queued => "Queued",
                        BatchItemState.Running => item.Message,
                        BatchItemState.Done => mode == BatchMode.Install ? $"Installed {item.Version}" : $"Updated to {item.Version}",
                        _ => item.Message,
                    },
                    item.State switch { BatchItemState.Done => Tone.Good, BatchItemState.Failed => Tone.Bad, BatchItemState.Running or BatchItemState.Queued => Tone.Neutral, _ => Tone.Attention })),
                _batchCts.Token);
            var done = items.Count(i => i.State == BatchItemState.Done);
            SetBanner($"{BatchTitle}: {done} of {items.Count} done" +
                      (items.Count(i => i.State == BatchItemState.Failed) is > 0 and var f ? $", {f} failed" : "") +
                      (items.Count(i => i.State == BatchItemState.Skipped) is > 0 and var sk ? $", {sk} skipped" : "") +
                      (items.Count(i => i.State == BatchItemState.Cancelled) is > 0 and var c ? $", {c} cancelled" : "") + ".",
                      done == items.Count ? Tone.Good : Tone.Attention);
        }
        finally
        {
            Busy = false;
            BatchRunning = false;
            Activity = "";
            _batchCts.Dispose();
            _batchCts = null;
            ExitBatch();
            ProtectAndEvict();
            await DetectAllAsync();
        }
    }

    private void ProtectAndEvict()
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Products)
            if (p.Detection.Build is { } b)
                keep.Add(Path.GetFullPath(_packages.PathFor(p.Id, b.Version, b.Installer.Name)));
        try { _packages.Evict(PackageStore.DefaultBudget, keep); }
        catch (IOException ex) { _log.Warn($"cache eviction: {ex.Message}"); }
    }

    public string LastVerifiedText(ProductViewModel vm) =>
        _receipts.Get(vm.Id) is { } r && r.Version == vm.InstalledVersion?.ToString() && r.LastVerifiedUtc is { } t
            ? $"Last verified {t.ToLocalTime():d MMM yyyy HH:mm}" : "";

    // ---- listening examples --------------------------------------------------------------------------------

    /// <summary>Play fetches the clip only now (verified by digest), stops any other clip first; Stop releases the decoder.</summary>
    public async Task ToggleAudioAsync(ProductViewModel vm, AudioItem item)
    {
        if (item.Playing) { _player.Stop(); return; }
        _player.Stop();
        item.Error = null;
        item.Loading = true;
        try
        {
            var file = await Pages.AudioFileAsync(item.Asset, CancellationToken.None);
            if (file is null) { item.Error = "This example is not available right now (offline, or the file did not verify). Try again later."; return; }
            if (Selected != vm) return;                     // the producer left the page meanwhile
            _playingAudio = item;
            item.Playing = true;
            _player.Play(file, item.Asset.Sha256);
            _audioTick.Start();
        }
        catch (Exception ex) when (ex is IOException or System.Net.Http.HttpRequestException or TimeoutException or InvalidOperationException)
        {
            item.Error = $"The example could not be played: {ex.Message}";
        }
        finally { item.Loading = false; }
    }

    public void Seek(AudioItem item, double seconds)
    {
        if (_playingAudio == item) _player.Seek(TimeSpan.FromSeconds(seconds));
    }

    public void StopAudio() => _player.Stop();
    public void StopAudioFor(ProductViewModel vm) { if (_playingAudio is { } a && vm.Audio.Contains(a)) _player.Stop(); }

    // ---- banner & settings -----------------------------------------------------------------------------------

    public string Banner { get => _banner; private set => Set(ref _banner, value); }
    public Tone BannerTone { get => _bannerTone; private set => Set(ref _bannerTone, value); }
    public ICommand DismissBannerCommand => new RelayCommand(() => Banner = "");
    private void SetBanner(string text, Tone tone) { BannerTone = tone; Banner = text; }

    public ObservableCollection<string> CustomFolders { get; private set; } = [];
    public ICommand AddFolderCommand => new AsyncCommand(async () =>
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder where your DAW looks for VST3 plug-ins" };
        if (dlg.ShowDialog() != true) return;
        if (!_settings.CustomVst3Folders.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase))
        {
            _settings.CustomVst3Folders.Add(dlg.FolderName);
            _settings.Save(_paths.SettingsFile);
            CustomFolders.Add(dlg.FolderName);
            await DetectAllAsync();
        }
    });
    public ICommand RemoveFolderCommand => new AsyncCommand(async o =>
    {
        if (o is not string f) return;
        _settings.CustomVst3Folders.RemoveAll(x => string.Equals(x, f, StringComparison.OrdinalIgnoreCase));
        _settings.Save(_paths.SettingsFile);
        CustomFolders.Remove(f);
        await DetectAllAsync();
    });

    /// <summary>"system", "reduced" or "full".</summary>
    public string MotionSetting
    {
        get => _settings.Motion;
        set
        {
            if (_settings.Motion == value) return;
            _settings.Motion = Motion.Setting = value;
            _settings.Save(_paths.SettingsFile);
            Raise(); Raise(nameof(MotionSystem)); Raise(nameof(MotionReduced)); Raise(nameof(MotionFull));
        }
    }
    public bool MotionSystem { get => MotionSetting == "system"; set { if (value) MotionSetting = "system"; } }
    public bool MotionReduced { get => MotionSetting == "reduced"; set { if (value) MotionSetting = "reduced"; } }
    public bool MotionFull { get => MotionSetting == "full"; set { if (value) MotionSetting = "full"; } }

    public void LoadSettingsView() { CustomFolders = new ObservableCollection<string>(_settings.CustomVst3Folders); Raise(nameof(CustomFolders)); }
}
