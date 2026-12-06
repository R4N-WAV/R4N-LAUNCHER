using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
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
    private readonly ImageLoader _images;
    private readonly PreviewPlayer _player = new();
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

    public PluginsViewModel(CatalogService catalog, Detector detector, OperationEngine engine, PackageStore packages, ReceiptStore receipts,
                            ImageLoader images, Settings settings, AppPaths paths, Log log, SemVersion launcherVersion, int windowsBuild)
    {
        _catalog = catalog; _detector = detector; _engine = engine; _packages = packages; _receipts = receipts; _images = images;
        _settings = settings; _paths = paths; _log = log; _launcherVersion = launcherVersion; _windowsBuild = windowsBuild;
        View = CollectionViewSource.GetDefaultView(Products);
        View.Filter = o => o is ProductViewModel p && Matches(p);
        View.SortDescriptions.Add(new SortDescription(nameof(ProductViewModel.Name), ListSortDirection.Ascending));
        _catalog.Changed += s => Application.Current.Dispatcher.BeginInvoke(() => OnCatalog(s));
        _player.Stopped += () => { foreach (var p in Products) foreach (var pv in p.Previews) pv.Playing = false; };
        // low-frequency check while the window is open (no other timers run while idle)
        _periodic = new DispatcherTimer(DispatcherPriority.Background) { Interval = CatalogService.PeriodicInterval };
        _periodic.Tick += async (_, _) => await RefreshAsync();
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
        if (_catalog.IsStale) await RefreshAsync();
    }

    public void Stop()
    {
        _periodic.Stop();
        _player.Stop();
    }

    // ---- catalog ---------------------------------------------------------------------------------------------

    public string CatalogText { get; private set; } = "Loading the catalog…";
    public Tone CatalogTone { get; private set; }
    public bool Refreshing => _catalog.Current.Refreshing;
    public ICommand RefreshCommand => new AsyncCommand(RefreshAsync, () => !Refreshing);

    public async Task RefreshAsync()
    {
        Raise(nameof(Refreshing));
        await _catalog.RefreshAsync();
    }

    private void OnCatalog(CatalogState s)
    {
        (CatalogText, CatalogTone) = Describe(s);
        Raise(nameof(CatalogText)); Raise(nameof(CatalogTone)); Raise(nameof(Refreshing));
        CommandManager.InvalidateRequerySuggested();   // "Check for updates" becomes available again
        if (s.Feed is null) return;
        var ids = s.Feed.Products.Select(p => p.ProductId).ToHashSet();
        foreach (var gone in Products.Where(p => !ids.Contains(p.Id) && !p.Busy).ToList()) Products.Remove(gone);
        foreach (var product in s.Feed.Products)
        {
            var vm = Products.FirstOrDefault(p => p.Id == product.ProductId);
            if (vm is null)
            {
                vm = new ProductViewModel(this, product);
                Products.Add(vm);
                _ = LoadArtAsync(vm);
            }
            if (!vm.Busy) vm.Update(product, vm.Detection, Select(product, vm.Detection));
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

    private (string, Tone) Describe(CatalogState s)
    {
        string Ago(DateTimeOffset? t) => t is null ? "never" : (DateTimeOffset.UtcNow - t.Value) switch
        {
            var d when d < TimeSpan.FromMinutes(1) => "just now",
            var d when d < TimeSpan.FromHours(1) => $"{(int)d.TotalMinutes} min ago",
            var d when d < TimeSpan.FromDays(1) => $"{(int)d.TotalHours} h ago",
            _ => t.Value.ToLocalTime().ToString("d MMM HH:mm"),
        };
        var next = s.NextAttemptUtc is { } n && n > DateTimeOffset.UtcNow ? $" Next try at {n.ToLocalTime():HH:mm}." : "";
        return s.Health switch
        {
            _ when s.Refreshing => ("Checking for updates…", Tone.Neutral),
            CatalogHealth.Current => ($"Catalog checked {Ago(s.LastSuccessUtc)}.", Tone.Good),
            CatalogHealth.CheckFailed => ($"Couldn't check for updates ({s.LastError}). Showing the catalog from {Ago(s.LastSuccessUtc)}.{next}", Tone.Attention),
            CatalogHealth.Expired => ($"The saved catalog is out of date (signed until {s.Feed!.ExpiresUtc.ToLocalTime():d MMM}). Newer releases may exist.{next}", Tone.Attention),
            _ when s.LastError is not null => ($"Can't load the catalog: {s.LastError}.{next}", Tone.Bad),
            _ => ("Loading the catalog…", Tone.Neutral),
        };
    }

    private async Task LoadArtAsync(ProductViewModel vm)
    {
        vm.Thumb = await _images.LoadAsync(vm.Product.Artwork, 192);
        vm.Art = await _images.LoadAsync(vm.Product.Artwork, 720);
    }

    private Selection Select(CatalogProduct p, Detection d) =>
        ReleaseSelector.Select(p, d.Manageable || d.IsInstalled ? d.Version : null, _settings.IncludeBeta, _launcherVersion, _windowsBuild);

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
            if (!vm.Busy) vm.Update(product, d, Select(product, d));
        }
        View.Refresh();
        RaiseCounts();
    }

    private async Task DetectOneAsync(ProductViewModel vm)
    {
        var d = await Task.Run(() => _detector.Detect(vm.Product));
        vm.Update(vm.Product, d, Select(vm.Product, d));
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
    public string Search { get => _search; set { if (Set(ref _search, value)) View.Refresh(); } }
    public string AllLabel => $"All  {Products.Count}";
    public string InstalledLabel => $"Installed  {Products.Count(p => p.IsInstalled)}";
    public string UpdatesLabel => $"Updates  {Products.Count(p => p.HasUpdate)}";
    public bool Empty => !View.Cast<object>().Any();
    public string EmptyText => _filter switch
    {
        "updates" => "Everything installed is up to date.",
        "installed" => "No R4N plug-ins are installed yet.",
        _ => Products.Count == 0 ? "The catalog has not been loaded yet." : "Nothing matches your search.",
    };

    private bool Matches(ProductViewModel p) =>
        (_filter switch { "installed" => p.IsInstalled, "updates" => p.HasUpdate, _ => true }) &&
        (_search.Length == 0 || p.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) ||
         p.Description.Contains(_search, StringComparison.OrdinalIgnoreCase) || p.Category.Contains(_search, StringComparison.OrdinalIgnoreCase));

    private void RaiseCounts()
    {
        Raise(nameof(AllLabel)); Raise(nameof(InstalledLabel)); Raise(nameof(UpdatesLabel)); Raise(nameof(Empty)); Raise(nameof(EmptyText));
    }

    public ProductViewModel? Selected { get => _selected; set { if (Set(ref _selected, value)) Raise(nameof(HasSelection)); } }
    public bool HasSelection => _selected is not null;
    public ICommand CloseDetailsCommand => new RelayCommand(() => Selected = null);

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
                $"This runs {name}'s uninstaller for all users of this PC and removes {where}. Your presets, settings and projects are not touched. Files you added inside the plug-in folder are copied to Documents\\R4N Launcher first.",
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
        OpResult result;
        try
        {
            result = await Task.Run(() => _engine.RunAsync(new OpRequest(vm.Product, kind, release), progress, _opCts.Token));
        }
        catch (Exception ex)
        {
            result = new OpResult(false, OpStage.Failed, ex.Message);
        }
        vm.EndOperation(result, kind, release);
        Busy = false;
        Cancellable = false;
        Activity = "";
        _opCts.Dispose();
        _opCts = null;
        await DetectOneAsync(vm);
        ProtectAndEvict();
        if (result.Success) _log.Info($"{kind} {vm.Id} done");
    }

    public async Task CheckAsync(ProductViewModel vm)
    {
        vm.BeginOperation("Checking files");
        var r = await Task.Run(() => _engine.CheckAsync(vm.Product, new Progress<OpProgress>(vm.OnProgress), CancellationToken.None));
        vm.EndOperation(r, OpKind.Repair, null);
        vm.RefreshAll();
    }

    public bool Checking { get => _checking; private set => Set(ref _checking, value); }
    public ICommand CheckAllCommand => new AsyncCommand(CheckAllAsync, () => !Busy && !Checking);

    /// <summary>Read-only: verifies every installed product against its build and reports what it found.</summary>
    public async Task CheckAllAsync()
    {
        Checking = true;
        var lines = new List<string>();
        var bad = 0;
        foreach (var vm in Products.Where(p => p.IsInstalled).OrderBy(p => p.Name).ToList())
        {
            Activity = $"Checking {vm.Name}…";
            var r = await Task.Run(() => _engine.CheckAsync(vm.Product, null, CancellationToken.None));
            vm.ShowResult(r.Message, r.Success ? Tone.Good : Tone.Attention);
            if (!r.Success) bad++;
            var extra = vm.Detection.HasDuplicates ? $" {vm.Detection.Copies.Count} copies found." : "";
            lines.Add($"{vm.Name}: {r.Message}{extra}");
        }
        Activity = "";
        Checking = false;
        if (lines.Count == 0) { SetBanner("No R4N plug-ins are installed.", Tone.Neutral); return; }
        SetBanner(bad == 0 ? $"All {lines.Count} installations verified." : $"{bad} of {lines.Count} installations need attention. Open a plug-in for details.", bad == 0 ? Tone.Good : Tone.Attention);
        Dialogs.Info("Check all installations", string.Join("\n\n", lines));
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

    // ---- previews --------------------------------------------------------------------------------------------

    public async Task TogglePreviewAsync(ProductViewModel vm, PreviewItem item)
    {
        if (item.Playing) { _player.Stop(); return; }
        var release = vm.ReleaseForNotes;
        if (release is null) return;
        try
        {
            item.Playing = true;
            var file = await _packages.EnsureAsync(vm.Id, release.Version, item.File, null, CancellationToken.None);
            _player.Play(file, item.File.Sha256);
        }
        catch (Exception ex)
        {
            item.Playing = false;
            vm.ShowResult($"The preview could not be played: {ex.Message}", Tone.Bad);
        }
    }

    // ---- banner & settings -----------------------------------------------------------------------------------

    public string Banner { get => _banner; private set => Set(ref _banner, value); }
    public Tone BannerTone { get => _bannerTone; private set => Set(ref _bannerTone, value); }
    public ICommand DismissBannerCommand => new RelayCommand(() => Banner = "");
    private void SetBanner(string text, Tone tone) { BannerTone = tone; Banner = text; }

    public bool IncludeBeta
    {
        get => _settings.IncludeBeta;
        set
        {
            if (_settings.IncludeBeta == value) return;
            _settings.IncludeBeta = value;
            _settings.Save(_paths.SettingsFile);
            Raise();
            foreach (var vm in Products.Where(p => !p.Busy)) vm.Update(vm.Product, vm.Detection, Select(vm.Product, vm.Detection));
            View.Refresh();
            RaiseCounts();
        }
    }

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

    public void LoadSettingsView() => CustomFolders = new ObservableCollection<string>(_settings.CustomVst3Folders);
}
