using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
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
    private CancellationTokenSource? _opCts;
    private string _filter = "all", _search = "", _activity = "", _banner = "";
    private bool _busy, _cancellable, _checking;
    private ProductViewModel? _selected;
    private Tone _bannerTone;
    private int _detectGeneration;
    private long _detectedSequence = -1;

    public ObservableCollection<ProductViewModel> Products { get; } = [];
    public ICollectionView View { get; }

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
        View = CollectionViewSource.GetDefaultView(Products);
        View.Filter = o => o is ProductViewModel p && Matches(p);
        View.SortDescriptions.Add(new SortDescription(nameof(ProductViewModel.Name), ListSortDirection.Ascending));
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
        OnCatalog(_catalog.LoadCache());                 // paint the cached catalog immediately
        var feed = _catalog.Current.Feed;
        if (feed is not null)
        {
            var recovered = await Task.Run(() => _engine.Recover(feed.Products));
            if (recovered is not null) SetBanner(recovered, Tone.Attention);
        }
        _periodic.Start();
        if (_catalog.IsStale) await _catalog.RefreshAsync(manual: false);
    }

    public void Stop()
    {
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
        View.Refresh();
        RaiseCounts();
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

    /// <summary>Detection runs off the UI thread; browsing stays responsive.</summary>
    public async Task DetectAllAsync()
    {
        var gen = ++_detectGeneration;
        foreach (var vm in Products.ToList())
        {
            if (vm.Busy) continue;
            var product = vm.Product;
            Detection d;
            try { d = await Task.Run(() => _detector.Detect(product)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _log.Warn($"detect {product.ProductId}: {ex.Message}"); continue; }
            if (gen != _detectGeneration) return;
            if (!vm.Busy) Apply(vm, product, d);
        }
        View.Refresh();
        RaiseCounts();
        RefreshStatusText();
    }

    private async Task DetectOneAsync(ProductViewModel vm)
    {
        var d = await Task.Run(() => _detector.Detect(vm.Product));
        Apply(vm, vm.Product, d);
        View.Refresh();
        RaiseCounts();
    }

    // ---- filters ---------------------------------------------------------------------------------------------

    public string Filter
    {
        get => _filter;
        set { if (Set(ref _filter, value)) { View.Refresh(); Raise(nameof(FilterAll)); Raise(nameof(FilterInstalled)); Raise(nameof(FilterUpdates)); } }
    }
    public bool FilterAll { get => _filter == "all"; set { if (value) Filter = "all"; } }
    public bool FilterInstalled { get => _filter == "installed"; set { if (value) Filter = "installed"; } }
    public bool FilterUpdates { get => _filter == "updates"; set { if (value) Filter = "updates"; } }
    public string Search { get => _search; set { if (Set(ref _search, value)) { View.Refresh(); RaiseCounts(); } } }
    public string AllLabel => $"All  {Products.Count}";
    public string InstalledLabel => $"Installed  {Products.Count(p => p.IsInstalled)}";
    public string UpdatesLabel => $"Updates  {Products.Count(p => p.HasUpdate)}";
    public bool Empty => !View.Cast<object>().Any();
    public string EmptyText => _search.Length > 0 ? $"No plug-in matches \"{_search}\"." : _filter switch
    {
        "updates" => "Nothing installed has a newer published version.",
        "installed" => "No 4 Audio plug-ins are installed yet.",
        _ => Products.Count == 0 ? "The catalog has not been loaded yet." : "Nothing to show.",
    };
    /// <summary>The one next step for an empty result.</summary>
    public string EmptyAction => _search.Length > 0 ? "Clear search" : _filter != "all" ? "Show all plug-ins" : "Check for updates";
    public ICommand EmptyActionCommand => new RelayCommand(() =>
    {
        if (_search.Length > 0) { Search = ""; Raise(nameof(Search)); }
        else if (_filter != "all") Filter = "all";
        else RefreshCommand.Execute(null);
        RaiseCounts();
    });

    private bool Matches(ProductViewModel p) =>
        (_filter switch { "installed" => p.IsInstalled, "updates" => p.HasUpdate, _ => true }) &&
        (_search.Length == 0 || p.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) ||
         p.Description.Contains(_search, StringComparison.OrdinalIgnoreCase) || p.Category.Contains(_search, StringComparison.OrdinalIgnoreCase));

    private void RaiseCounts()
    {
        Raise(nameof(InstallEligibleCount)); Raise(nameof(UpdateEligibleCount));
        Raise(nameof(AllLabel)); Raise(nameof(InstalledLabel)); Raise(nameof(UpdatesLabel)); Raise(nameof(Empty)); Raise(nameof(EmptyText)); Raise(nameof(EmptyAction));
    }

    // ---- navigation: grid <-> plug-in page -----------------------------------------------------------------

    /// <summary>The plug-in page shown, or null for the grid. The route is the product ID, so a catalog refresh
    /// never swaps the page under the producer.</summary>
    public ProductViewModel? Selected { get => _selected; private set { if (Set(ref _selected, value)) { Raise(nameof(HasSelection)); Raise(nameof(IsGrid)); } } }
    public bool HasSelection => _selected is not null;
    public bool IsGrid => _selected is null;
    public string? ReturnTo { get; private set; }
    public event Action<bool>? Navigated;   // true: entered a page; false: back to the grid

    public void OpenDetail(ProductViewModel vm)
    {
        if (_batch.Active) return;
        ReturnTo = vm.Id;
        Selected = vm;
        vm.EnsurePageMedia();
        Navigated?.Invoke(true);
    }

    public ICommand BackCommand => new RelayCommand(() =>
    {
        if (Viewer is not null) { CloseViewer(); return; }
        if (_selected is null) return;
        StopAudio();
        Selected = null;
        Navigated?.Invoke(false);
    });

    /// <summary>Home: closes the viewer and the plug-in page; filters, search, batch selection and scroll stay as
    /// they were. Running operations carry on. Idempotent; adds no history.</summary>
    public void GoHome()
    {
        if (Viewer is not null) CloseViewer();
        if (_selected is null) return;
        StopAudio();
        Selected = null;
        Navigated?.Invoke(false);
    }
    public ICommand CloseDetailsCommand => BackCommand;

    // ---- screenshot viewer ------------------------------------------------------------------------------------

    private ProductViewModel? _viewer;
    private int _viewerIndex;
    public ProductViewModel? Viewer { get => _viewer; private set { if (Set(ref _viewer, value)) Raise(nameof(ViewerOpen)); } }
    public bool ViewerOpen => _viewer is not null;
    public ShotItem? ViewerShot => _viewer is { } v && _viewerIndex < v.Shots.Count ? v.Shots[_viewerIndex] : null;
    private ImageSource? _viewerImage;
    public ImageSource? ViewerImage { get => _viewerImage; private set => Set(ref _viewerImage, value); }
    public string ViewerPosition => _viewer is { } v ? $"{_viewerIndex + 1} of {v.Shots.Count}" : "";
    public void OpenViewer(ProductViewModel vm, int index) { _viewerIndex = index; Viewer = vm; RaiseViewer(); }
    public void CloseViewer() => Viewer = null;
    public ICommand CloseViewerCommand => new RelayCommand(CloseViewer);
    public ICommand NextShotCommand => new RelayCommand(() => Step(1), () => _viewer is { Shots.Count: > 1 });
    public ICommand PrevShotCommand => new RelayCommand(() => Step(-1), () => _viewer is { Shots.Count: > 1 });
    private void Step(int d) { if (_viewer is null) return; _viewerIndex = (_viewerIndex + d + _viewer.Shots.Count) % _viewer.Shots.Count; RaiseViewer(); }
    private async void RaiseViewer()
    {
        Raise(nameof(ViewerShot)); Raise(nameof(ViewerPosition));
        ViewerImage = null;
        var shot = ViewerShot;
        var img = await Pages.ImageAsync(shot?.Asset, 2048);
        if (shot == ViewerShot) ViewerImage = img;
    }

    // ---- operations ------------------------------------------------------------------------------------------

    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) { foreach (var p in Products) p.RefreshAll(); CommandManager.InvalidateRequerySuggested(); } } }
    public string Activity { get => _activity; private set => Set(ref _activity, value); }
    public bool Cancellable { get => _cancellable; private set => Set(ref _cancellable, value); }
    public ICommand CancelCommand => new RelayCommand(() => _opCts?.Cancel(), () => Cancellable);

    public async void Start(ProductViewModel vm, OpKind kind, CatalogRelease? release)
    {
        if (Busy) return;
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
        Busy = true;
        Cancellable = kind != OpKind.Uninstall;
        _opCts = new CancellationTokenSource();
        vm.BeginOperation(kind switch { OpKind.Uninstall => "Preparing removal", OpKind.Repair => "Checking files", _ => "Starting" });
        Activity = $"{kind} {name}{(release is null ? "" : " " + release.Version)}";
        var progress = new Progress<OpProgress>(p =>
        {
            vm.OnProgress(p);
            Activity = $"{name}: {p.Message}";
            if (p.Stage is OpStage.Installing or OpStage.Verifying) Cancellable = false;   // past the last safe point
        });
        // Repair is a maintenance task: a quick success stays visible for its sampled 2-3 s floor (never added to slow
        // work, never to a failure); the work itself starts now
        var ticket = kind == OpKind.Repair ? _floor.Begin("repair:" + vm.Id) : null;
        OpResult result;
        try
        {
            result = await Task.Run(() => _engine.RunAsync(new OpRequest(vm.Product, kind, release), progress, _opCts.Token));
        }
        catch (Exception ex)
        {
            result = new OpResult(false, OpStage.Failed, ex.Message);
        }
        Busy = false;                                    // the real work is over: other products can be worked on
        if (ticket is not null) await _floor.CompleteAsync(ticket, result.Success);
        vm.EndOperation(result, kind, release);
        Cancellable = false;
        Activity = "";
        _opCts.Dispose();
        _opCts = null;
        await DetectOneAsync(vm);
        ProtectAndEvict();
        if (result.Success) _log.Info($"{kind} {vm.Id} done");
    }

    /// <summary>Check files: read-only, runs at once; a quick success is shown after its sampled 2-3 s floor.</summary>
    public async Task CheckAsync(ProductViewModel vm)
    {
        if (_floor.IsActive("check:" + vm.Id)) return;          // the same task is already on screen
        vm.BeginOperation("Checking files");
        OpResult r;
        try
        {
            r = await _floor.RunAsync("check:" + vm.Id,
                () => Task.Run(() => _engine.CheckAsync(vm.Product, new Progress<OpProgress>(vm.OnProgress), CancellationToken.None)), x => x.Success);
        }
        catch (Exception ex) { r = new OpResult(false, OpStage.Failed, ex.Message); }
        vm.EndOperation(r, OpKind.Repair, null);
        vm.RefreshAll();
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
        (p, ct) => _engine.CheckAsync(p, null, ct),
        async (p, ct) =>
        {
            var vm = Products.First(x => x.Id == p.ProductId);
            vm.BeginOperation("Repairing");
            var r = await _engine.RunAsync(new OpRequest(p, OpKind.Repair, null), new Progress<OpProgress>(vm.OnProgress), ct);
            vm.EndOperation(r, OpKind.Repair, null);
            return r;
        });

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
        if (_selected is not null) { Selected = null; Navigated?.Invoke(false); }
        _batch.Enter(mode);                                  // a fresh, empty selection every time
        foreach (var p in Products) { p.SetBatchSelected(false); p.ShowBatch(null, Tone.Neutral); }
        Filter = mode == BatchMode.Update ? "updates" : "all";
        RaiseBatch();
    }

    private void ExitBatch()
    {
        _batch.Exit();
        foreach (var p in Products) p.SetBatchSelected(false);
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
                async (p, kind, rel, ct) =>
                {
                    var vm = Products.First(x => x.Id == p.ProductId);
                    vm.BeginOperation("Starting");
                    Activity = $"{BatchTitle}: {vm.Name} {rel.Version}";
                    var r = await Task.Run(() => _engine.RunAsync(new OpRequest(p, kind, rel), new Progress<OpProgress>(vm.OnProgress), ct));
                    vm.EndOperation(r, kind, rel);
                    await DetectOneAsync(vm);
                    return r;
                },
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
