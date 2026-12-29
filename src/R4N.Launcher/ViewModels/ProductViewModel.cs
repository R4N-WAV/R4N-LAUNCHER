using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Core.Versioning;
using R4N.Launcher.Services;

namespace R4N.Launcher.ViewModels;

public enum Tone { Neutral, Good, Attention, Bad }

public sealed class VersionItem(ProductViewModel owner, CatalogRelease release, bool installed, bool isNewest) : ObservableObject
{
    public CatalogRelease Release { get; } = release;
    public string Version => Release.Version;
    public string Published => Release.PublishedUtc is { } p ? p.ToLocalTime().ToString("d MMM yyyy") : "";
    public string Note => Release.PublishedVersion is { } pv ? $"Published as {pv}" : "";
    public bool Installed { get; } = installed;
    public string ActionText => Installed ? "Installed" : owner.InstalledVersion is { } v && Release.SemVer < v ? "Roll back to this" : isNewest ? "Install" : "Install this version";
    public ICommand Command => new RelayCommand(() => owner.Parent.Start(owner, Installed ? OpKind.Reinstall : owner.KindFor(Release), Release), () => !Installed && !owner.Parent.Busy && !owner.Busy);
}

/// <summary>One version in the plug-in page's release history.</summary>
public sealed class ChangelogItem(HistoryEntry e, bool installed)
{
    public string Version => e.Version;
    public string Date => e.Date is { } d ? d.ToLocalTime().ToString("d MMM yyyy") : "";
    public IReadOnlyList<string> Bullets => e.Notes;
    public bool HasBullets => e.Notes.Count > 0;
    public string Empty => "Release notes unavailable for this version.";
    public bool Installed { get; } = installed;
    public string Tag => installed ? "Installed" : e.Legacy ? "Before numbered releases" : !e.Available ? "No longer offered" : "";
    public string AutomationName => $"{Version}{(installed ? ", installed" : "")}";
}

public sealed record FeatureItem(string Title, string Body, string? Control)
{
    public string ControlText => Control is { Length: > 0 } c ? c : "";
}

/// <summary>A captioned screenshot of the product page (publisher-authored, checked against the release).</summary>
public sealed class ShotItem(ProductViewModel owner, PresentationImage image, PresentationAsset asset, int index) : ObservableObject
{
    private ImageSource? _thumb;
    public PresentationImage Image { get; } = image;
    public PresentationAsset Asset { get; } = asset;
    public int Index { get; } = index;
    public string Title => Image.Title;
    public string Caption => Image.Caption;
    public string Alt => Image.Alt;
    public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }
    public bool Current => owner.SelectedShot == this;
    public void RaiseCurrent() => Raise(nameof(Current));
    public ICommand SelectCommand => new RelayCommand(() => owner.SelectShot(Index));
    public ICommand OpenCommand => new RelayCommand(() => owner.Parent.OpenViewer(owner, Index));
}

/// <summary>A listening example: plays only when asked, one at a time; Seek when the duration is known.</summary>
public sealed class AudioItem(ProductViewModel owner, PresentationAudio audio, PresentationAsset asset) : ObservableObject
{
    private bool _playing, _loading;
    private string? _error;
    public PresentationAudio Audio { get; } = audio;
    public PresentationAsset Asset { get; } = asset;
    public string Title => Audio.Title;
    public string Caption => Audio.Caption;
    public bool Playing { get => _playing; set { if (Set(ref _playing, value)) { Raise(nameof(ButtonText)); Raise(nameof(AutomationName)); } } }
    public bool Loading { get => _loading; set { if (Set(ref _loading, value)) Raise(nameof(ButtonText)); } }
    public string? Error { get => _error; set => Set(ref _error, value); }
    public string ButtonText => Loading ? "Loading…" : Playing ? "Stop" : "Play";
    public string AutomationName => $"{(Playing ? "Stop" : "Play")} {Title}";
    public double DurationSeconds => Asset.DurationMs / 1000.0;
    private double _position;
    public double PositionSeconds
    {
        get => _position;
        set { if (Set(ref _position, value)) { Raise(nameof(Elapsed)); if (!_ticking) owner.Parent.Seek(this, value); } }
    }
    private bool _ticking;
    public void Tick(double seconds) { _ticking = true; PositionSeconds = seconds; _ticking = false; }
    public string Elapsed => $"{Fmt(_position)} / {Fmt(DurationSeconds)}";
    private static string Fmt(double s) => TimeSpan.FromSeconds(Math.Max(0, s)).ToString(@"m\:ss");
    public ICommand Command => new AsyncCommand(() => owner.Parent.ToggleAudioAsync(owner, this));
}

public sealed class ProductViewModel : ObservableObject, ILibraryItem
{
    private Detection _detection;
    private Resolution _res;
    private PresentationView _view = PresentationView.None(null);
    private ImageSource? _cover;
    private bool _busy, _batchSelected;
    private string? _stage, _result, _batchState, _coverKey;
    private double? _progress;
    private Tone _resultTone, _batchTone;
    private OpKind? _retryKind;
    private CatalogRelease? _retryRelease;
    private int _shotIndex;
    private ImageSource? _shotImage;
    private int _loadGeneration;

    public PluginsViewModel Parent { get; }
    public CatalogProduct Product { get; private set; }

    public ProductViewModel(PluginsViewModel parent, CatalogProduct product)
    {
        Parent = parent;
        Product = product;
        _detection = Detection.None(product.ProductId);
        _res = Resolution.Empty(product.ProductId);
    }

    public string Id => Product.ProductId;
    public override string ToString() => Name;   // what screen readers and UI Automation announce for the card
    public string Name => Product.DisplayName;
    public string Description => Product.Description;
    public string Category => Product.Category;
    public string? Delivery => Product.Delivery;
    // ---- the stage --------------------------------------------------------------------------------------------------

    private ImageSource? _still;
    public ProductPresentation? Page => _view.Page;
    /// <summary>Counts every look at this product's files and every operation on it; only the newest look is used.</summary>
    public int DetectEpoch { get; set; }
    public ImageSource? Still { get => _still; set => Set(ref _still, value); }
    public string ItemHelp => StatusText;
    /// <summary>The state in one sentence. Anything that is not simply "missing", "current" or "older" keeps the exact words
    /// every other surface uses.</summary>
    public string StageStatus => _busy || _retryKind is not null || (_detection.HasDuplicates && _detection.IsInstalled) ? StatusText
        : !_detection.IsInstalled && _res.CanInstall ? $"Not on this PC yet. Version {LatestValue}."
        : HasUpdate && _detection.Version is not null ? $"You have {InstalledValue}. Version {_res.Target!.Version} is ready."
        : _res.State == ResolutionState.Current ? $"You have the latest, {InstalledValue}."
        : StatusText;
    public Tone StageTone => StatusTone;
    /// <summary>The button is there while it can do something, or says why it cannot; "Installed" is said by the sentence.</summary>
    public bool StagePrimaryShown => _busy || PrimaryIsAccent || !_detection.IsInstalled;

    public ImageSource? Cover { get => _cover; set { if (Set(ref _cover, value)) Raise(nameof(HasCover)); } }
    public bool HasCover => _cover is not null;
    public Detection Detection => _detection;
    public Resolution Resolution => _res;
    public SemVersion? InstalledVersion => _detection.Version;

    public bool IsInstalled => _detection.IsInstalled;
    public bool HasUpdate => _res.CanUpdate && _detection.Manageable;
    public CatalogRelease? Latest => _res.Latest;

    // ---- the two facts every surface shows ------------------------------------------------------------------------

    public string InstalledText => _res.InstalledText;
    public string LatestText => _res.LatestText;
    public string InstalledValue => !_detection.IsInstalled ? "Not installed" : _detection.Version?.ToString() ?? "Unknown";
    public string LatestValue => _res.Latest?.Version ?? "None published";
    public string Reason => _res.Reason;
    /// <summary>One sentence of musical purpose: the page's, else the catalog description.</summary>
    public string Purpose => _view.Page?.Purpose is { Length: > 0 } p ? p : Product.Description;

    public (string Text, Tone Tone) Status => _busy ? (_stage ?? "Working…", Tone.Neutral)
        : _retryKind is not null ? ("Waiting: close the app that uses it", Tone.Attention)
        : _detection.HasDuplicates && _detection.IsInstalled ? ("Several copies found", Tone.Attention)
        : _res.State switch
        {
            ResolutionState.UpdateAvailable when _detection.Manageable => (_res.StatusText, Tone.Attention),
            ResolutionState.Current or ResolutionState.NoPluginChanges => (_res.StatusText, Tone.Good),
            ResolutionState.InstalledNewer => (_res.StatusText, Tone.Neutral),
            ResolutionState.Available or ResolutionState.Unavailable => (_res.StatusText, Tone.Neutral),
            _ => (_res.StatusText, _res.StatusNeedsAttention ? Tone.Attention : Tone.Neutral),
        };
    public string StatusText => Status.Text;
    public Tone StatusTone => Status.Tone;

    public string PrimaryText => _busy ? "Working…"
        : _retryKind is not null ? "Retry"
        : HasUpdate ? "Update"
        : !_detection.IsInstalled ? (_res.CanInstall ? "Install" : "Unavailable")
        : !_detection.Manageable ? "Install to manage"
        : _detection.Version is null ? "Reinstall"
        : _res.State == ResolutionState.LatestNotInstallable ? "Update unavailable"
        : "Installed";

    public string PrimaryAutomationName => HasUpdate ? $"Update {Name} to {_res.Target!.Version}" : $"{PrimaryText} {Name}";

    public bool PrimaryEnabled => !_busy && !Parent.Busy && (_retryKind is not null || HasUpdate || _res.CanInstall ||
        (_res.Installable is not null && _detection.IsInstalled && (!_detection.Manageable || _detection.Version is null)));

    public bool PrimaryIsAccent => _retryKind is not null || HasUpdate || (!_detection.IsInstalled && _res.CanInstall) || (_detection.IsInstalled && !_detection.Manageable);

    public ICommand PrimaryCommand => new RelayCommand(() =>
    {
        if (_retryKind is { } k) { Parent.Start(this, k, _retryRelease); return; }
        if (HasUpdate) Parent.Start(this, OpKind.Update, _res.Target);
        else if (_res.CanInstall) Parent.Start(this, OpKind.Install, _res.Target);
        else if (_res.Installable is { } l) Parent.Start(this, _detection.IsInstalled ? OpKind.Reinstall : OpKind.Install, l);
    }, () => PrimaryEnabled);

    public ICommand OpenCommand => new RelayCommand(() => Parent.OpenDetail(this));
    public ICommand RepairCommand => new RelayCommand(() => Parent.Start(this, OpKind.Repair, null), () => CanRepair && !Parent.Busy);
    public ICommand CheckCommand => new AsyncCommand(() => Parent.CheckAsync(this), () => CanCheck && !Parent.Busy);
    public ICommand UninstallCommand => new RelayCommand(() => Parent.Start(this, OpKind.Uninstall, null), () => CanUninstall && !Parent.Busy);
    public ICommand ReinstallCommand => new RelayCommand(() => Parent.Start(this, OpKind.Reinstall, _res.Installable), () => CanReinstall && !Parent.Busy);
    public ICommand OpenReleaseCommand => new RelayCommand(() => App.OpenUrl(ReleaseForNotes?.ReleaseUrl), () => ReleaseForNotes is not null);
    public ICommand OpenFolderCommand => new RelayCommand(() => ShellFolder.Reveal(_detection.BundlePath), () => CanOpenFolder);
    public ICommand InstallVersionCommand => new RelayCommand(() => Parent.Start(this, _detection.IsInstalled ? OpKind.Update : OpKind.Install, _res.Target),
        () => !Parent.Busy && !_busy && _res.State == ResolutionState.UpdateUnverified && _res.Target is not null && _detection.Manageable);

    public bool CanRepair => _detection.Manageable && _detection.Build is not null && !_busy;
    public bool CanCheck => _detection.Build is not null && _detection.Vst3Dir is not null && !_busy;
    public bool CanUninstall => _detection.Record is not null && !_busy;
    public bool CanOpenFolder => _detection.BundlePath is { Length: > 0 };
    /// <summary>Separately labelled when the exact installed build cannot be restored (unknown or withdrawn version).</summary>
    public bool CanReinstall => _detection.Manageable && _detection.Build is null && _detection.Version is not null && _res.Installable is not null && !_busy
                                && _res.State is not (ResolutionState.UpdateUnverified or ResolutionState.NoPluginChanges or ResolutionState.UpdateAvailable);
    public bool IsUnverified => _res.State == ResolutionState.UpdateUnverified && _res.Target is not null;
    public string UnverifiedText => _res.Target is { } t ? $"Install {t.Version} anyway" : "";

    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) RefreshAll(); } }
    public string? Stage { get => _stage; private set { if (Set(ref _stage, value)) { Raise(nameof(StatusText)); Raise(nameof(StageStatus)); } } }
    public double? Progress { get => _progress; private set { if (Set(ref _progress, value)) { Raise(nameof(ProgressIndeterminate)); Raise(nameof(ProgressAnimated)); } } }
    public bool ProgressIndeterminate => _busy && _progress is null;
    /// <summary>Reduced motion: a static track and the busy label, for the same minimum time.</summary>
    public bool ProgressAnimated => ProgressIndeterminate && !Motion.Reduced;
    public double ProgressValue => (_progress ?? 0) * 100;
    public string? Result { get => _result; private set => Set(ref _result, value); }
    public Tone ResultTone { get => _resultTone; private set => Set(ref _resultTone, value); }

    // ---- batch (Install multiple / Update multiple) -----------------------------------------------------------

    public bool BatchEligible => Parent.BatchActive && BatchCoordinator.Eligible(Parent.BatchModeValue, _res) && !_busy;
    public bool BatchSelected { get => _batchSelected; set { if (value != _batchSelected && Parent.ToggleBatch(this)) { _batchSelected = value; Raise(); } } }
    public void SetBatchSelected(bool v) { _batchSelected = v; Raise(nameof(BatchSelected)); }
    public string? BatchState { get => _batchState; private set => Set(ref _batchState, value); }
    public Tone BatchTone { get => _batchTone; private set => Set(ref _batchTone, value); }
    public void ShowBatch(string? text, Tone tone) { BatchTone = tone; BatchState = text; }
    public string BatchCheckName => $"Select {Name}";

    // ---- plug-in page -----------------------------------------------------------------------------------------

    public CatalogRelease? ReleaseForNotes => _res.Latest ?? _res.InstalledBuild;
    public ObservableCollection<VersionItem> Versions { get; } = [];
    public ObservableCollection<ChangelogItem> Changelog { get; } = [];
    public ObservableCollection<FeatureItem> Features { get; } = [];
    public ObservableCollection<ShotItem> Shots { get; } = [];
    public ObservableCollection<AudioItem> Audio { get; } = [];
    public IReadOnlyList<string> Facts => _view.Page?.Facts ?? [];
    public bool HasFeatures => Features.Count > 0;
    public bool HasShots => Shots.Count > 0;
    public bool HasAudio => Audio.Count > 0;
    public bool HasFacts => Facts.Count > 0;
    public string? Missing => _view.Page?.Missing;
    /// <summary>"Details for 1.6.0 are not published yet. This page describes 1.1.0."</summary>
    public string? Gap => _view.Gap;
    /// <summary>"About version 1.6.0" when what is installed differs from the version the page describes.</summary>
    public string? Qualifier => PresentationSelector.Qualifier(_view, _detection.Version?.ToString());
    public string PageSource => _view.Page is { } p ? $"Page revision {p.Revision} for {Name} {p.Version}" + (p.Origin == PresentationOrigin.Catalog ? ", from the signed catalog" : ", packaged with the launcher") : "";
    public string ShotsEmpty => Product.Delivery is not null
        ? "Screenshots are not available for this plug-in yet (its source is private)."
        : "No screenshots are available for this plug-in yet.";

    public ShotItem? SelectedShot => _shotIndex >= 0 && _shotIndex < Shots.Count ? Shots[_shotIndex] : null;
    public ImageSource? SelectedShotImage { get => _shotImage; private set => Set(ref _shotImage, value); }
    public string ShotPosition => Shots.Count == 0 ? "" : $"{_shotIndex + 1} of {Shots.Count}";
    public ICommand NextShotCommand => new RelayCommand(() => SelectShot((_shotIndex + 1) % Shots.Count), () => Shots.Count > 1);
    public ICommand PrevShotCommand => new RelayCommand(() => SelectShot((_shotIndex - 1 + Shots.Count) % Shots.Count), () => Shots.Count > 1);
    public ICommand EnlargeCommand => new RelayCommand(() => Parent.OpenViewer(this, _shotIndex), () => SelectedShot is not null);

    public void SelectShot(int i)
    {
        if (Shots.Count == 0) return;
        _shotIndex = Math.Clamp(i, 0, Shots.Count - 1);
        foreach (var s in Shots) s.RaiseCurrent();
        Raise(nameof(SelectedShot)); Raise(nameof(ShotPosition));
        _ = LoadShotAsync(_shotIndex);
    }

    private async Task LoadShotAsync(int i)
    {
        var gen = _loadGeneration;
        SelectedShotImage = null;
        var img = await Parent.Pages.ImageAsync(Shots.ElementAtOrDefault(i)?.Asset, 1280);
        if (gen == _loadGeneration && i == _shotIndex) SelectedShotImage = img;
    }

    public IReadOnlyList<string> Locations => _detection.Copies.Select(c =>
        $"{c.Path}{(c.Path == _detection.BundlePath ? "  (managed)" : "")}{(c.FingerprintVersion is { } v ? $"  · files match {v}" : "  · files match no published build")}").ToList();
    public IReadOnlyList<string> Notes => _detection.Notes.Concat(_res.NeedsAction.Select(n => $"{Name} {n.Release.Version} {n.Reason}."))
        .Concat(_res.Latest?.CorrectionBasis is { } cb ? [$"Version record corrected by the publisher: {cb}"] : [])
        .Concat(_res.Latest?.VersionReview is { } vr ? [$"Version under review: {vr}"] : []).ToList();
    public string Evidence => _detection.Evidence switch
    {
        VersionEvidence.RecordAndFingerprint => "Version confirmed by the installer record and the file fingerprint.",
        VersionEvidence.InstallerRecord => "Version from the installer record (Apps & Features).",
        VersionEvidence.FileFingerprint => "Version identified from the plug-in file's fingerprint.",
        _ => _detection.IsInstalled ? "The version could not be identified." : "",
    };
    public string LastVerified => Parent.LastVerifiedText(this);

    public OpKind KindFor(CatalogRelease r) =>
        _detection.Version is null ? OpKind.Install : r.SemVer > _detection.Version ? OpKind.Update : r.SemVer < _detection.Version ? OpKind.Rollback : OpKind.Reinstall;

    public void Update(CatalogProduct product, Detection detection, Resolution res, IReadOnlyList<HistoryEntry> history, PresentationView view)
    {
        Product = product;
        _detection = detection;
        _res = res;
        Versions.Clear();
        var newest = res.Eligible.FirstOrDefault();
        foreach (var r in res.Eligible)
            Versions.Add(new VersionItem(this, r, detection.Version is { } v && r.SemVer == v && detection.Manageable, r == newest));
        Changelog.Clear();
        foreach (var e in history)
            Changelog.Add(new ChangelogItem(e, detection.Build is { } b ? b.BuildId == e.BuildId : detection.Version?.ToString() == e.Version && e.Legacy));
        ApplyPage(view);
        RefreshAll();
    }

    /// <summary>Switches the page as one unit: copy, cover, gallery and audio all come from the same descriptor. A new
    /// brand never shows the previous cover: the placeholder stays until the new, verified one is decoded.</summary>
    private void ApplyPage(PresentationView view)
    {
        var old = _view.Page;
        _view = view;
        var p = view.Page;
        var same = old is not null && p is not null && old.Revision == p.Revision && old.ReleaseId == p.ReleaseId && old.Origin == p.Origin;
        if (!same)
        {
            _loadGeneration++;
            Parent.StopAudioFor(this);
            Features.Clear();
            Shots.Clear();
            Audio.Clear();
            if (p is not null)
            {
                foreach (var f in p.Features) Features.Add(new FeatureItem(f.Title, f.Body, f.Control));
                var i = 0;
                foreach (var g in p.Gallery) Shots.Add(new ShotItem(this, g, p.Assets[g.AssetId], i++));
                foreach (var a in p.Audio) Audio.Add(new AudioItem(this, a, p.Assets[a.AssetId]));
            }
            _shotIndex = 0;
            SelectedShotImage = null;
            _mediaLoaded = false;
            if (Parent.Selected == this) EnsurePageMedia();   // an open page refreshes at once; others wait until opened
        }
        var coverKey = p is null ? "catalog:" + Product.Artwork?.Sha256 : p.Assets[p.Brand.CoverId].Sha256;
        if (coverKey != _coverKey)
        {
            _coverKey = coverKey;
            Cover = null;                                // placeholder, never the old brand's cover
            _coverLoaded = false;
            if (Parent.ShowManage) EnsureCover();
        }
    }

    private bool _coverLoaded;
    /// <summary>Covers belong to the Manage rows; the balls show the plug-in itself.</summary>
    public void EnsureCover()
    {
        if (_coverLoaded || _coverKey is null) return;
        _coverLoaded = true;
        _ = LoadCoverAsync(_coverKey, _view.Page);
    }

    private async Task LoadCoverAsync(string key, ProductPresentation? p)
    {
        var img = p is not null ? await Parent.Pages.ImageAsync(p.Assets[p.Brand.CoverId], 128) : await Parent.LoadCatalogArtAsync(Product);
        if (key == _coverKey) Cover = img;
    }

    private bool _mediaLoaded;

    /// <summary>Screenshots are decoded only when the page is opened (thumbnails at 360 px, the selected one at
    /// 1280 px, full size only in the viewer); the Library itself decodes covers only.</summary>
    public void EnsurePageMedia()
    {
        if (_mediaLoaded) return;
        _mediaLoaded = true;
        _ = LoadPageMediaAsync(_loadGeneration);
    }

    private async Task LoadPageMediaAsync(int gen)
    {
        if (Shots.Count > 0) SelectShot(0);
        foreach (var s in Shots.ToList())
        {
            var t = await Parent.Pages.ImageAsync(s.Asset, 360);
            if (gen != _loadGeneration) return;
            s.Thumb = t;
        }
    }

    public void OnProgress(OpProgress p)
    {
        Stage = p.Message;
        Progress = p.Fraction;
        Raise(nameof(ProgressValue));
    }

    public void BeginOperation(string stage)
    {
        _retryKind = null; _retryRelease = null;
        Result = null;
        Stage = stage;
        Progress = null;
        Busy = true;
    }

    /// <summary>The spinner of a check whose result is reported elsewhere (Check all installations).</summary>
    public void EndCheck()
    {
        Stage = null;
        Progress = null;
        Busy = false;
    }

    /// <summary>Shows how an attempt ended. The light runs around the ball once, for a verified result only.</summary>
    public void EndOperation(OpResult r, OpKind kind, CatalogRelease? release, bool check = false)
    {
        EndCheck();
        if (r.Stage == OpStage.WaitingForApp) { _retryKind = kind; _retryRelease = release; }
        Result = r.Message;
        ResultTone = r.Success ? Tone.Good : r.Stage is OpStage.Cancelled or OpStage.WaitingForApp ? Tone.Attention : Tone.Bad;
        RefreshAll();
    }

    public void ShowResult(string message, Tone tone)
    {
        Result = message;
        ResultTone = tone;
    }

    public void RefreshAll()
    {
        foreach (var n in new[]
                 {
                     nameof(InstalledText), nameof(LatestText), nameof(InstalledValue), nameof(LatestValue), nameof(StatusText), nameof(StatusTone), nameof(PrimaryText), nameof(ItemHelp), nameof(StageStatus), nameof(StageTone), nameof(StagePrimaryShown),
                     nameof(PrimaryEnabled), nameof(PrimaryAutomationName), nameof(PrimaryIsAccent), nameof(CanRepair), nameof(CanCheck), nameof(CanUninstall), nameof(CanReinstall),
                     nameof(CanOpenFolder), nameof(IsInstalled), nameof(HasUpdate), nameof(Locations), nameof(Notes), nameof(Evidence), nameof(LastVerified), nameof(Name),
                     nameof(Reason), nameof(IsUnverified), nameof(UnverifiedText), nameof(Description), nameof(Category), nameof(Delivery), nameof(Purpose),
                     nameof(ProgressIndeterminate), nameof(ProgressAnimated), nameof(ProgressValue), nameof(PrimaryCommand), nameof(Latest), nameof(BatchEligible),
                     nameof(Resolution), nameof(HasFeatures), nameof(HasShots), nameof(HasAudio), nameof(HasFacts), nameof(Facts), nameof(Missing), nameof(Gap),
                     nameof(Qualifier), nameof(PageSource), nameof(ShotPosition), nameof(SelectedShot),
                 })
            Raise(n);
    }
}
