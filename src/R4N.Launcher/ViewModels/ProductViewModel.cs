using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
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
    public string Version => Release.Version + (Release.IsBeta ? "  beta" : "");
    public string Published => Release.PublishedUtc is { } p ? p.ToLocalTime().ToString("d MMM yyyy") : "";
    public bool Installed { get; } = installed;
    public string ActionText => Installed ? "Installed" : owner.InstalledVersion is { } v && Release.SemVer < v ? "Roll back to this" : isNewest ? "Install" : "Install this version";
    public ICommand Command => new RelayCommand(() => owner.Parent.Start(owner, Installed ? OpKind.Reinstall : owner.KindFor(Release), Release), () => !Installed && !owner.Parent.Busy);
}

public sealed class PreviewItem(ProductViewModel owner, PreviewFile file) : ObservableObject
{
    private bool _playing;
    public PreviewFile File { get; } = file;
    public string Title => File.Title;
    public bool Playing { get => _playing; set { if (Set(ref _playing, value)) Raise(nameof(ButtonText)); } }
    public string ButtonText => Playing ? "Stop" : "Play";
    public ICommand Command => new AsyncCommand(() => owner.Parent.TogglePreviewAsync(owner, this));
}

/// <summary>One version in the plug-in page's changelog.</summary>
public sealed class ChangelogItem(HistoryEntry e, bool installed)
{
    public string Version => e.Version + (e.Channel == "beta" ? " beta" : "");
    public string Date => e.Date is { } d ? d.ToLocalTime().ToString("d MMM yyyy") : "";
    public IReadOnlyList<string> Bullets => e.Notes;
    public bool HasBullets => e.Notes.Count > 0;
    public string Empty => "Release notes unavailable for this version.";
    public bool Installed { get; } = installed;
    public string Tag => installed ? "Installed" : e.Legacy ? "Before numbered releases" : !e.Available ? "No longer offered" : "";
    public string AutomationName => $"{Version}{(installed ? ", installed" : "")}";
}

public sealed class ShotItem(MediaShot shot, int index, ProductViewModel owner)
{
    public MediaShot Shot { get; } = shot;
    public int Index { get; } = index;
    public string Title => Shot.Title;
    public string Caption => Shot.Caption;
    public ImageSource? Thumb => MediaLibrary.Load(Shot.Resource, 320);
    public ICommand OpenCommand => new RelayCommand(() => owner.Parent.OpenViewer(owner, Index));
}

public sealed class ProductViewModel : ObservableObject
{
    private Detection _detection;
    private Resolution _res;
    private ImageSource? _cover;
    private bool _busy, _batchSelected;
    private string? _stage, _result, _batchState;
    private double? _progress;
    private Tone _resultTone, _batchTone;
    private OpKind? _retryKind;
    private CatalogRelease? _retryRelease;

    public PluginsViewModel Parent { get; }
    public CatalogProduct Product { get; private set; }

    public ProductViewModel(PluginsViewModel parent, CatalogProduct product)
    {
        Parent = parent;
        Product = product;
        _detection = Detection.None(product.ProductId);
        _res = Resolution.Empty(product.ProductId);
        _cover = MediaLibrary.Cover(product.ProductId);
        foreach (var (s, i) in MediaLibrary.Screenshots(product.ProductId).Select((s, i) => (s, i))) Shots.Add(new ShotItem(s, i, this));
    }

    public string Id => Product.ProductId;
    public override string ToString() => Name;   // what screen readers and UI Automation announce for the card
    public string Name => Product.DisplayName;
    public string Description => Product.Description;
    public string Category => Product.Category;
    public string? Delivery => Product.Delivery;
    public string Monogram => Name.Length > 0 ? Name[..Math.Min(2, Name.Length)].ToUpperInvariant() : "?";
    /// <summary>The packaged cover; a product added to the catalog after this build shows its catalog artwork.</summary>
    public ImageSource? Cover { get => _cover; set => Set(ref _cover, value); }
    public bool HasPackagedCover { get; private set; }
    public Detection Detection => _detection;
    public Resolution Resolution => _res;
    public SemVersion? InstalledVersion => _detection.Version;

    public bool IsInstalled => _detection.IsInstalled;
    public bool HasUpdate => _res.CanUpdate && _detection.Manageable;
    public CatalogRelease? Latest => _res.LatestOffered;

    public string InstalledText => !_detection.IsInstalled ? "Not installed"
        : _detection.Version is null ? "Installed · version unknown"
        : !_detection.Manageable ? $"Found {_detection.Version} (copied by hand)"
        : $"Installed {_detection.Version}{(_detection.Build?.IsBeta == true ? " beta" : "")}";

    public string AvailableText => _res.AvailableText;
    public string Reason => _res.Reason;

    public (string Text, Tone Tone) Status => _busy ? (_stage ?? "Working…", Tone.Neutral)
        : _retryKind is not null ? ("Waiting: close the app that uses it", Tone.Attention)
        : _detection.HasDuplicates && _detection.IsInstalled ? ("Several copies found", Tone.Attention)
        : _res.State switch
        {
            ResolutionState.UpdateAvailable when _detection.Manageable => (_res.StatusText, Tone.Attention),
            ResolutionState.Current or ResolutionState.NoPluginChanges or ResolutionState.InstalledNewer => (_res.StatusText, Tone.Good),
            ResolutionState.Available or ResolutionState.Unavailable => (_res.StatusText, Tone.Neutral),
            _ => (_res.StatusText, _res.StatusNeedsAttention ? Tone.Attention : Tone.Neutral),
        };
    public string StatusText => Status.Text;
    public Tone StatusTone => Status.Tone;

    public string PrimaryText => _busy ? "Working…"
        : _retryKind is not null ? "Retry"
        : HasUpdate ? $"Update to {_res.Target!.Version}"
        : !_detection.IsInstalled ? (_res.CanInstall ? "Install" : "Unavailable")
        : !_detection.Manageable ? "Install to manage"
        : _detection.Version is null ? "Reinstall"
        : "Installed";

    public bool PrimaryEnabled => !_busy && !Parent.Busy && (_retryKind is not null || HasUpdate || _res.CanInstall ||
        (_res.LatestOffered is not null && _detection.IsInstalled && (!_detection.Manageable || _detection.Version is null)));

    public bool PrimaryIsAccent => _retryKind is not null || HasUpdate || (!_detection.IsInstalled && _res.CanInstall) || (_detection.IsInstalled && !_detection.Manageable);

    public ICommand PrimaryCommand => new RelayCommand(() =>
    {
        if (_retryKind is { } k) { Parent.Start(this, k, _retryRelease); return; }
        if (HasUpdate) Parent.Start(this, OpKind.Update, _res.Target);
        else if (_res.CanInstall) Parent.Start(this, OpKind.Install, _res.Target);
        else if (_res.LatestOffered is { } l) Parent.Start(this, _detection.IsInstalled ? OpKind.Reinstall : OpKind.Install, l);
    }, () => PrimaryEnabled);

    public ICommand OpenCommand => new RelayCommand(() => Parent.OpenDetail(this));
    public ICommand RepairCommand => new RelayCommand(() => Parent.Start(this, OpKind.Repair, null), () => CanRepair && !Parent.Busy);
    public ICommand CheckCommand => new AsyncCommand(() => Parent.CheckAsync(this), () => CanCheck && !Parent.Busy);
    public ICommand UninstallCommand => new RelayCommand(() => Parent.Start(this, OpKind.Uninstall, null), () => CanUninstall && !Parent.Busy);
    public ICommand ReinstallCommand => new RelayCommand(() => Parent.Start(this, OpKind.Reinstall, _res.LatestOffered), () => CanReinstall && !Parent.Busy);
    public ICommand OpenReleaseCommand => new RelayCommand(() => App.OpenUrl(ReleaseForNotes?.ReleaseUrl), () => ReleaseForNotes is not null);
    public ICommand OpenFolderCommand => new RelayCommand(() => ShellFolder.Reveal(_detection.BundlePath), () => CanOpenFolder);
    public ICommand InstallVersionCommand => new RelayCommand(() => Parent.Start(this, _detection.IsInstalled ? OpKind.Update : OpKind.Install, _res.Target),
        () => !Parent.Busy && !_busy && _res.State == ResolutionState.UpdateUnverified && _res.Target is not null && _detection.Manageable);

    public bool CanRepair => _detection.Manageable && _detection.Build is not null && !_busy;
    public bool CanCheck => _detection.Build is not null && _detection.Vst3Dir is not null && !_busy;
    public bool CanUninstall => _detection.Record is not null && !_busy;
    public bool CanOpenFolder => _detection.BundlePath is { Length: > 0 };
    /// <summary>Separately labelled when the exact installed build cannot be restored (unknown or withdrawn version).</summary>
    public bool CanReinstall => _detection.Manageable && _detection.Build is null && _detection.Version is not null && _res.LatestOffered is not null && !_busy
                                && _res.State is not (ResolutionState.UpdateUnverified or ResolutionState.NoPluginChanges or ResolutionState.UpdateAvailable);
    public bool IsUnverified => _res.State == ResolutionState.UpdateUnverified;
    public string UnverifiedText => _res.Target is { } t ? $"Install {t.Version} anyway" : "";

    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) RefreshAll(); } }
    public string? Stage { get => _stage; private set { if (Set(ref _stage, value)) Raise(nameof(StatusText)); } }
    public double? Progress { get => _progress; private set { if (Set(ref _progress, value)) Raise(nameof(ProgressIndeterminate)); } }
    public bool ProgressIndeterminate => _busy && _progress is null;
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

    public CatalogRelease? ReleaseForNotes => _res.Target ?? _res.InstalledBuild ?? _res.LatestOffered;
    public ObservableCollection<VersionItem> Versions { get; } = [];
    public ObservableCollection<PreviewItem> Previews { get; } = [];
    public ObservableCollection<ChangelogItem> Changelog { get; } = [];
    public ObservableCollection<ShotItem> Shots { get; } = [];
    public bool HasPreviews => Previews.Count > 0;
    public bool HasShots => Shots.Count > 0;
    public string ShotsEmpty => Product.Delivery is not null
        ? "Screenshots are not available for this plug-in (its source is private)."
        : "No screenshots are available for this plug-in yet.";
    public IReadOnlyList<string> Locations => _detection.Copies.Select(c =>
        $"{c.Path}{(c.Path == _detection.BundlePath ? "  (managed)" : "")}{(c.FingerprintVersion is { } v ? $"  · files match {v}" : "  · files match no published build")}").ToList();
    public IReadOnlyList<string> Notes => _detection.Notes.Concat(_res.NeedsAction.Select(n => $"{Name} {n.Release.Version} {n.Reason}.")).ToList();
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

    public void Update(CatalogProduct product, Detection detection, Resolution res, IReadOnlyList<HistoryEntry> history)
    {
        Product = product;
        _detection = detection;
        _res = res;
        Versions.Clear();
        var newest = res.Eligible.FirstOrDefault();
        foreach (var r in res.Eligible)
            Versions.Add(new VersionItem(this, r, detection.Version is { } v && r.SemVer == v && detection.Manageable, r == newest));
        var previews = ReleaseForNotes?.Previews ?? [];
        if (!previews.Select(p => p.Sha256).SequenceEqual(Previews.Select(p => p.File.Sha256)))
        {
            Previews.Clear();
            foreach (var p in previews) Previews.Add(new PreviewItem(this, p));
        }
        Changelog.Clear();
        foreach (var e in history)
            Changelog.Add(new ChangelogItem(e, detection.Build is { } b ? b.BuildId == e.BuildId : detection.Version?.ToString() == e.Version && e.Legacy));
        RefreshAll();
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

    public void EndOperation(OpResult r, OpKind kind, CatalogRelease? release)
    {
        Busy = false;
        Stage = null;
        Progress = null;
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
                     nameof(InstalledText), nameof(AvailableText), nameof(StatusText), nameof(StatusTone), nameof(PrimaryText), nameof(PrimaryEnabled),
                     nameof(PrimaryIsAccent), nameof(CanRepair), nameof(CanCheck), nameof(CanUninstall), nameof(CanReinstall), nameof(CanOpenFolder), nameof(IsInstalled),
                     nameof(HasUpdate), nameof(Locations), nameof(Notes), nameof(Evidence), nameof(LastVerified), nameof(Name), nameof(Reason), nameof(IsUnverified),
                     nameof(UnverifiedText), nameof(Description), nameof(Category), nameof(Delivery), nameof(HasPreviews), nameof(ProgressIndeterminate), nameof(ProgressValue),
                     nameof(PrimaryCommand), nameof(Latest), nameof(BatchEligible), nameof(Resolution),
                 })
            Raise(n);
    }
}
