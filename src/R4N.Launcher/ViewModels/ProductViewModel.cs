using System.Collections.ObjectModel;
using System.Windows.Input;
using System.Windows.Media;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Install;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Core.Versioning;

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

public sealed class ProductViewModel : ObservableObject
{
    private Detection _detection;
    private Selection _selection = new([], null, null, [], []);
    private ImageSource? _thumb, _art;
    private bool _busy;
    private string? _stage, _result;
    private double? _progress;
    private Tone _resultTone;
    private OpKind? _retryKind;
    private CatalogRelease? _retryRelease;

    public PluginsViewModel Parent { get; }
    public CatalogProduct Product { get; private set; }

    public ProductViewModel(PluginsViewModel parent, CatalogProduct product)
    {
        Parent = parent;
        Product = product;
        _detection = Detection.None(product.ProductId);
    }

    public string Id => Product.ProductId;
    public override string ToString() => Name;   // what screen readers and UI Automation announce for the row
    public string Name => Product.DisplayName;
    public string Description => Product.Description;
    public string Category => Product.Category;
    public string Monogram => Name.Length > 0 ? Name[..Math.Min(2, Name.Length)].ToUpperInvariant() : "?";
    public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }
    public ImageSource? Art { get => _art; set => Set(ref _art, value); }
    public Detection Detection => _detection;
    public SemVersion? InstalledVersion => _detection.Version;

    public bool IsInstalled => _detection.IsInstalled;
    public bool HasUpdate => _selection.Update is not null && _detection.Manageable;
    public CatalogRelease? Latest => _selection.Latest;

    public string InstalledText => !_detection.IsInstalled ? "Not installed"
        : _detection.Version is null ? "Installed · version unknown"
        : !_detection.Manageable ? $"Found {_detection.Version} (copied by hand)"
        : $"Installed {_detection.Version}";

    public string AvailableText => _selection.Latest is { } l ? $"{(l.IsBeta ? "Beta" : "Latest")} {l.Version}" : _selection.NeedsAction.Count > 0 ? "Needs a newer launcher" : "No compatible version";

    public (string Text, Tone Tone) Status => _busy ? (_stage ?? "Working…", Tone.Neutral)
        : _retryKind is not null ? ("Waiting: close the app that uses it", Tone.Attention)
        : HasUpdate ? ($"Update available: {_selection.Update!.Version}", Tone.Attention)
        : _detection.IsInstalled && !_detection.Manageable ? ("Not managed by the launcher", Tone.Attention)
        : _detection.HasDuplicates ? ("Several copies found", Tone.Attention)
        : _detection.VersionUnknown ? ("Version unknown", Tone.Attention)
        : _detection.IsInstalled ? ("Up to date", Tone.Good)
        : ("", Tone.Neutral);
    public string StatusText => Status.Text;
    public Tone StatusTone => Status.Tone;

    public string PrimaryText => _busy ? "Working…"
        : _retryKind is not null ? "Retry"
        : HasUpdate ? $"Update to {_selection.Update!.Version}"
        : !_detection.IsInstalled ? (_selection.Latest is null ? "Unavailable" : "Install")
        : !_detection.Manageable ? "Install to manage"
        : _detection.Build is null ? "Reinstall"
        : "Installed";

    public bool PrimaryEnabled => !_busy && !Parent.Busy && (_retryKind is not null || HasUpdate ||
        (_selection.Latest is not null && (!_detection.IsInstalled || !_detection.Manageable || _detection.Build is null)));

    public bool PrimaryIsAccent => _retryKind is not null || HasUpdate || !_detection.IsInstalled || !_detection.Manageable;

    public ICommand PrimaryCommand => new RelayCommand(() =>
    {
        if (_retryKind is { } k) { Parent.Start(this, k, _retryRelease); return; }
        if (HasUpdate) Parent.Start(this, OpKind.Update, _selection.Update);
        else if (_selection.Latest is { } l) Parent.Start(this, _detection.IsInstalled ? OpKind.Reinstall : OpKind.Install, l);
    }, () => PrimaryEnabled);

    public ICommand RepairCommand => new RelayCommand(() => Parent.Start(this, OpKind.Repair, null), () => CanRepair && !Parent.Busy);
    public ICommand CheckCommand => new AsyncCommand(() => Parent.CheckAsync(this), () => CanCheck && !Parent.Busy);
    public ICommand UninstallCommand => new RelayCommand(() => Parent.Start(this, OpKind.Uninstall, null), () => CanUninstall && !Parent.Busy);
    public ICommand ReinstallCommand => new RelayCommand(() => Parent.Start(this, OpKind.Reinstall, _selection.Latest), () => CanReinstall && !Parent.Busy);
    public ICommand OpenReleaseCommand => new RelayCommand(() => App.OpenUrl(ReleaseForNotes?.ReleaseUrl), () => ReleaseForNotes is not null);

    public bool CanRepair => _detection.Manageable && _detection.Build is not null && !_busy;
    public bool CanCheck => _detection.Build is not null && _detection.Vst3Dir is not null && !_busy;
    public bool CanUninstall => _detection.Record is not null && !_busy;
    /// <summary>Separately labelled when the exact installed build cannot be restored (unknown or withdrawn version).</summary>
    public bool CanReinstall => _detection.Manageable && _detection.Build is null && _selection.Latest is not null && !_busy;

    public bool Busy { get => _busy; private set { if (Set(ref _busy, value)) RefreshAll(); } }
    public string? Stage { get => _stage; private set { if (Set(ref _stage, value)) Raise(nameof(StatusText)); } }
    public double? Progress { get => _progress; private set { if (Set(ref _progress, value)) Raise(nameof(ProgressIndeterminate)); } }
    public bool ProgressIndeterminate => _busy && _progress is null;
    public double ProgressValue => (_progress ?? 0) * 100;
    public string? Result { get => _result; private set => Set(ref _result, value); }
    public Tone ResultTone { get => _resultTone; private set => Set(ref _resultTone, value); }

    public CatalogRelease? ReleaseForNotes => _selection.Update ?? _selection.Latest;
    public string ReleaseNotesTitle => ReleaseForNotes is { } r ? $"What's in {r.Version}" + (r.PublishedUtc is { } p ? $" · {p.ToLocalTime():d MMM yyyy}" : "") : "";
    public string ReleaseNotes => ReleaseForNotes?.ReleaseNotes is { Length: > 0 } n ? n : "No release notes were published for this version.";

    public ObservableCollection<VersionItem> Versions { get; } = [];
    public ObservableCollection<PreviewItem> Previews { get; } = [];
    public bool HasPreviews => Previews.Count > 0;
    public IReadOnlyList<string> Locations => _detection.Copies.Select(c =>
        $"{c.Path}{(c.Path == _detection.BundlePath ? "  (managed)" : "")}{(c.FingerprintVersion is { } v ? $"  · files match {v}" : "  · files match no published build")}").ToList();
    public IReadOnlyList<string> Notes => _detection.Notes.Concat(_selection.NeedsAction.Select(n => $"{Name} {n.Release.Version} {n.Reason}.")).ToList();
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

    public void Update(CatalogProduct product, Detection detection, Selection selection)
    {
        Product = product;
        _detection = detection;
        _selection = selection;
        Versions.Clear();
        var newest = selection.Eligible.FirstOrDefault();
        foreach (var r in selection.Eligible)
            Versions.Add(new VersionItem(this, r, detection.Version is { } v && r.SemVer == v && detection.Manageable, r == newest));
        var previews = (selection.Update ?? selection.Latest)?.Previews ?? [];
        if (!previews.Select(p => p.Sha256).SequenceEqual(Previews.Select(p => p.File.Sha256)))
        {
            Previews.Clear();
            foreach (var p in previews) Previews.Add(new PreviewItem(this, p));
        }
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
                     nameof(PrimaryIsAccent), nameof(CanRepair), nameof(CanCheck), nameof(CanUninstall), nameof(CanReinstall), nameof(IsInstalled), nameof(HasUpdate),
                     nameof(Locations), nameof(Notes), nameof(Evidence), nameof(ReleaseNotes), nameof(ReleaseNotesTitle), nameof(LastVerified), nameof(Name),
                     nameof(Description), nameof(Category), nameof(HasPreviews), nameof(ProgressIndeterminate), nameof(ProgressValue), nameof(PrimaryCommand), nameof(Latest),
                 })
            Raise(n);
    }
}
