using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Threading;
using R4N.Launcher.Core.Prompts;
using R4N.Launcher.Core.Util;
using R4N.Launcher.Services;

namespace R4N.Launcher.ViewModels;

public sealed class PromptItem(PromptsViewModel owner, PromptSummary s) : ObservableObject
{
    private PromptSummary _s = s;
    private bool _copied;
    public Guid Id => _s.Id;
    public override string ToString() => Title;
    public string Title => string.IsNullOrWhiteSpace(_s.Title) ? "Untitled prompt" : _s.Title;
    public string Preview => _s.Preview.Length == 0 ? "No text yet" : FirstLine(_s.Preview);
    public bool Pinned => _s.Pinned;
    /// <summary>The list shows pinned prompts once, under one heading, in the store's own order.</summary>
    public string Group => Pinned ? "Pinned" : "Prompts";
    public string AutomationName => Pinned ? $"{Title}, pinned" : Title;
    private static string FirstLine(string text)
    {
        var line = text.Replace("\r", "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length > 140 ? line[..140] : line;
    }
    public string PinText => Pinned ? "Unpin" : "Pin";
    public string Edited => _s.EditedUtc.ToLocalTime().ToString("d MMM yyyy");
    public bool Copied { get => _copied; set { if (Set(ref _copied, value)) Raise(nameof(CopyText)); } }
    public string CopyText => Copied ? "Copied" : "Copy";
    public ICommand CopyCommand => new AsyncCommand(() => owner.CopyAsync(this));
    public ICommand PinCommand => new RelayCommand(() => owner.TogglePin(this));
    public void Update(PromptSummary s) { _s = s; Raise(string.Empty); }
}

public sealed class PromptsViewModel : ObservableObject
{
    private readonly PromptStore _store;
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _undoTimer;
    private string _search = "", _title = "", _body = "", _savedTitle = "", _savedBody = "", _notice = "";
    private PromptItem? _selected;
    private Guid? _editing;
    private Guid? _undoId;
    private bool _suppressSelection;

    public ObservableCollection<PromptItem> Items { get; } = [];
    /// <summary>The list as shown: the store's order, grouped by pin state (a projection; the store is never reordered).</summary>
    public System.ComponentModel.ICollectionView View { get; }

    public PromptsViewModel(PromptStore store)
    {
        _store = store;
        View = new System.Windows.Data.CollectionViewSource { Source = Items }.View;
        View.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(PromptItem.Group)));
        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); Reload(); };
        _undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
        _undoTimer.Tick += (_, _) => { _undoTimer.Stop(); UndoText = ""; _undoId = null; };
        _store.PurgeDeleted(TimeSpan.FromDays(30));
        Reload();
    }

    /// <summary>Reconciles the list with the store in place (never Clear): the open prompt's row keeps its object,
    /// so the list's two-way selection never pushes a null into the editor. Selection changes made here are
    /// bookkeeping only and never open or close the editor.</summary>
    public void Reload()
    {
        var list = _store.List(_search);
        var keep = _editing ?? _selected?.Id;
        _suppressSelection = true;
        try
        {
            ListReconciler.Reconcile(Items, list, i => i.Id, s => s.Id, s => new PromptItem(this, s), (i, s) => i.Update(s));
            var sel = Items.FirstOrDefault(i => i.Id == keep);
            if (_selected != sel) { _selected = sel; Raise(nameof(Selected)); }
        }
        finally { _suppressSelection = false; }
        HiddenByFilter = _editing is { } e && Items.All(i => i.Id != e);
        Raise(nameof(Count)); Raise(nameof(EmptyText)); Raise(nameof(IsEmpty)); Raise(nameof(EditorPinned)); Raise(nameof(PinText));
        View.Refresh();
    }

    private bool _hiddenByFilter;
    /// <summary>The open prompt does not match the search: it stays open, and the editor says why it is not in the list.</summary>
    public bool HiddenByFilter { get => _hiddenByFilter; private set { if (Set(ref _hiddenByFilter, value)) Raise(nameof(DirtyText)); } }

    public string Count => _store.Count() switch { 0 => "No prompts", 1 => "1 prompt", var n => $"{n} prompts" };
    public bool IsEmpty => Items.Count == 0;
    public string EmptyText => _search.Length > 0 ? "No prompt matches your search." : "Your prompt library is empty. Press New prompt (Ctrl+N) to write one.";

    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) { _searchDebounce.Stop(); _searchDebounce.Start(); } }
    }

    // ---- selection and editor --------------------------------------------------------------------------------

    public PromptItem? Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            if (!_suppressSelection && (value is null || value.Id == _editing))
            {
                // the list dropped or restored its highlight (filter, removal): bookkeeping, the open prompt stays open
                _selected = value;
                Raise();
                return;
            }
            if (!_suppressSelection && !ConfirmLeave())
            {
                // stay on the unsaved prompt; the list is told after its own selection change has finished
                System.Windows.Application.Current.Dispatcher.BeginInvoke(() => Raise(nameof(Selected)));
                return;
            }
            _selected = value;
            Raise();
            // a null from the list (item removed, filter) never closes the open prompt; only an explicit choice opens one
            if (!_suppressSelection) Open(value!.Id);
        }
    }

    /// <summary>Click, Enter or double-click on a row: opens that prompt, also when its row is already selected
    /// (1.0.1 ignored a click on the selected row, so a saved prompt could not be reopened).</summary>
    public void Activate(PromptItem? item)
    {
        if (item is null) return;
        if (item.Id == _editing && HasEditor) return;
        if (!ConfirmLeave()) return;
        _suppressSelection = true;
        try { if (_selected != item) { _selected = item; Raise(nameof(Selected)); } }
        finally { _suppressSelection = false; }
        Open(item.Id);
    }

    public ICommand ActivateCommand => new RelayCommand(o => Activate(o as PromptItem));

    private void Open(Guid? id)
    {
        var p = id is { } g ? _store.Get(g) : null;
        _editing = p?.Id;
        _savedTitle = _title = p?.Title ?? "";
        _savedBody = _body = p?.Body ?? "";   // the full body is loaded only for the editor
        HiddenByFilter = _editing is { } e && Items.All(i => i.Id != e);
        Raise(nameof(EditTitle)); Raise(nameof(EditBody)); Raise(nameof(IsDirty)); Raise(nameof(HasEditor)); Raise(nameof(EditorPinned)); Raise(nameof(DirtyText));
        Raise(nameof(PinText)); Raise(nameof(EditorHeading));
        Opened?.Invoke(_editing);
    }

    /// <summary>A prompt was opened (or the editor closed): the view switches to the editor when narrow.</summary>
    public event Action<Guid?>? Opened;
    /// <summary>Where keyboard focus should go next (a prompt row by id, or null for New prompt).</summary>
    public event Action<Guid?>? FocusRequested;

    public bool HasEditor => _editing is not null;
    public string EditTitle { get => _title; set { if (Set(ref _title, value)) { Raise(nameof(IsDirty)); Raise(nameof(DirtyText)); Raise(nameof(EditorHeading)); } } }
    public string EditBody { get => _body; set { if (Set(ref _body, value)) { Raise(nameof(IsDirty)); Raise(nameof(DirtyText)); } } }
    public bool IsDirty => _editing is not null && (_title != _savedTitle || _body != _savedBody);
    public string DirtyText => IsDirty ? "Unsaved changes" : _editing is null ? "" : HiddenByFilter ? "Saved · hidden by the search filter" : "Saved";
    public bool EditorPinned => _editing is { } id && Items.FirstOrDefault(i => i.Id == id) is { Pinned: true } || _selected?.Pinned == true;
    public string PinText => EditorPinned ? "Unpin" : "Pin";
    public string EditorHeading => _title.Length > 0 ? _title : "Untitled prompt";
    public string Notice { get => _notice; private set => Set(ref _notice, value); }

    /// <summary>Asks about unsaved edits before leaving them. Returns false to stay.</summary>
    public bool ConfirmLeave()
    {
        if (!IsDirty) return true;
        switch (Dialogs.Ask("Save changes?", $"\"{(_title.Length > 0 ? _title : "Untitled prompt")}\" has changes that are not saved.", "Save", "Discard", "Keep editing"))
        {
            case DialogChoice.Primary: return Save();
            case DialogChoice.Secondary: _title = _savedTitle; _body = _savedBody; Raise(nameof(IsDirty)); return true;
            default: return false;
        }
    }

    public ICommand NewCommand => new RelayCommand(() =>
    {
        if (!ConfirmLeave()) return;
        var p = _store.Create("", "");
        _search = ""; Raise(nameof(Search));
        Reload();
        _suppressSelection = true;
        Selected = Items.FirstOrDefault(i => i.Id == p.Id);
        _suppressSelection = false;
        Open(p.Id);
        FocusTitleRequested?.Invoke();
    });

    public event Action? FocusTitleRequested;

    public ICommand SaveCommand => new RelayCommand(() => Save(), () => IsDirty);

    public bool Save()
    {
        if (_editing is not { } id) return true;
        try
        {
            var p = _store.Save(id, _title, _body);
            _savedTitle = p.Title; _savedBody = p.Body;
            Raise(nameof(IsDirty)); Raise(nameof(DirtyText));
            Reload();
            Notice = "";
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            // the text stays in the editor, unsaved; Save again retries
            Notice = $"Not saved: {ex.Message} Your text is still here; press Save to try again.";
            return false;
        }
    }

    public ICommand DuplicateCommand => new RelayCommand(() =>
    {
        if (_editing is not { } id || !ConfirmLeave()) return;
        var copy = _store.Duplicate(id);
        Reload();
        _suppressSelection = true;
        Selected = Items.FirstOrDefault(i => i.Id == copy.Id);
        _suppressSelection = false;
        Open(copy.Id);
    }, () => HasEditor);

    public ICommand DeleteCommand => new RelayCommand(() =>
    {
        if (_editing is not { } id) return;
        var title = _title.Length > 0 ? _title : "Untitled prompt";
        var order = View.Cast<PromptItem>().ToList();
        var at = order.FindIndex(i => i.Id == id);
        var next = at < 0 ? null : (at + 1 < order.Count ? order[at + 1] : at > 0 ? order[at - 1] : null);
        _store.Delete(id);                                   // soft delete: Undo restores the same prompt
        _undoId = id;
        UndoText = $"Deleted \"{(title.Length > 40 ? title[..40] + "…" : title)}\".";
        _undoTimer.Stop(); _undoTimer.Start();
        _editing = null; _title = _body = _savedTitle = _savedBody = "";
        _suppressSelection = true; _selected = null; Raise(nameof(Selected)); _suppressSelection = false;
        Open(null);
        Reload();
        // focus moves to the neighbouring prompt (it opens), or to New prompt when the list is empty
        if (next is not null && Items.FirstOrDefault(i => i.Id == next.Id) is { } n) Activate(n);
        FocusRequested?.Invoke(next?.Id);
    }, () => HasEditor);

    private string _undoText = "";
    public string UndoText { get => _undoText; private set => Set(ref _undoText, value); }
    public ICommand UndoCommand => new RelayCommand(() =>
    {
        if (_undoId is not { } id) return;
        _store.Undelete(id);
        _undoId = null; UndoText = ""; _undoTimer.Stop();
        Reload();
        _suppressSelection = true;
        Selected = Items.FirstOrDefault(i => i.Id == id);
        _suppressSelection = false;
        Open(id);
    });

    public void TogglePin(PromptItem item)
    {
        _store.SetPinned(item.Id, !item.Pinned);
        Reload();                                            // the open prompt and its selection stay as they are
        Raise(nameof(EditorPinned)); Raise(nameof(PinText));
    }

    public ICommand TogglePinSelectedCommand => new RelayCommand(() =>
    {
        if (_editing is { } id && Items.FirstOrDefault(i => i.Id == id) is { } item) TogglePin(item);
        else if (_editing is { } hidden) { _store.SetPinned(hidden, !EditorPinned); Reload(); }
    }, () => HasEditor);

    private bool _copyFailed;
    private Func<Task>? _retryCopy;
    public bool CopyFailed { get => _copyFailed; private set => Set(ref _copyFailed, value); }
    public ICommand RetryCopyCommand => new AsyncCommand(async () => { if (_retryCopy is { } r) await r(); }, () => CopyFailed);

    /// <summary>A row's Copy: the complete saved body of that prompt, exactly (line breaks, tabs, trailing spaces).</summary>
    public Task CopyAsync(PromptItem item)
    {
        var body = item.Id == _editing ? _body : _store.Body(item.Id);
        return body is null ? Task.CompletedTask : CopyTextAsync(body, item, () => CopyAsync(item));
    }

    /// <summary>The editor's Copy: exactly the text on screen, saved or not.</summary>
    public Task CopyEditorAsync() =>
        _editing is { } id ? CopyTextAsync(_body, Items.FirstOrDefault(i => i.Id == id), CopyEditorAsync) : Task.CompletedTask;

    private bool _editorCopied;
    public bool EditorCopied { get => _editorCopied; private set { if (Set(ref _editorCopied, value)) Raise(nameof(EditorCopyText)); } }
    public string EditorCopyText => EditorCopied ? "Copied" : "Copy";

    private async Task CopyTextAsync(string text, PromptItem? item, Func<Task> retry)
    {
        if (await ClipboardService.CopyAsync(text))
        {
            CopyFailed = false; _retryCopy = null;
            foreach (var i in Items) i.Copied = false;
            if (item is not null) item.Copied = true;
            if (item?.Id == _editing) EditorCopied = true;
            Notice = "";
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            t.Tick += (_, _) => { t.Stop(); if (item is not null) item.Copied = false; EditorCopied = false; };
            t.Start();
        }
        else
        {
            // the editor is untouched; Retry copies the same text again
            _retryCopy = retry;
            CopyFailed = true;
            Notice = "The clipboard is busy (another app is using it). Nothing was copied.";
        }
    }

    public ICommand CopySelectedCommand => new AsyncCommand(CopyEditorAsync, () => HasEditor);

    // ---- import / export ------------------------------------------------------------------------------------

    public ICommand ExportCommand => new RelayCommand(() =>
    {
        if (!ConfirmLeave()) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export prompts", Filter = "R4N prompt export (*.json)|*.json", FileName = $"R4N prompts {DateTime.Now:yyyy-MM-dd}.json",
        };
        if (dlg.ShowDialog() != true) return;
        using (var fs = File.Create(dlg.FileName)) _store.Export(fs);
        Notice = $"Exported {_store.Count()} prompts to {Path.GetFileName(dlg.FileName)}.";
    });

    public ICommand ImportCommand => new RelayCommand(() =>
    {
        if (!ConfirmLeave()) return;
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Import prompts", Filter = "R4N prompt export (*.json)|*.json|All files|*.*" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            ImportReport r;
            using (var fs = File.OpenRead(dlg.FileName)) r = _store.Import(fs);
            Reload();
            Notice = ImportNotice(r);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            Notice = $"Nothing was imported: {ex.Message}";
        }
    });

    private static string ImportNotice(ImportReport r) =>
        $"Imported {r.Added} new, skipped {r.Skipped} already in your library" +
        (r.KeptAsCopies > 0 ? $", kept {r.KeptAsCopies} changed prompts as separate copies" : "") +
        (r.Rejected > 0 ? $", {r.Rejected} invalid entries ignored" : "") + ".";

    // ---- send to phone / receive from phone (PromptTransfer: the library as a link to the phone page) ---------

    public ICommand SendToPhoneCommand => new RelayCommand(() =>
    {
        if (!ConfirmLeave()) return;
        var count = _store.Count();
        if (count == 0) { Notice = "There are no prompts to send yet."; return; }
        var link = PromptTransfer.MakeLink(_store);
        if (link.Length > PromptTransfer.MaxLinkLength)
        {
            Dialogs.Info("Too many prompts for a link",
                "Your library is too large to send as a link. Use Export all prompts…, put the file on your phone, and import it there with Prompts › ⋯ › Import prompts.");
            return;
        }
        TransferDialogs.ShowSendToPhone(link, PromptTransfer.QrPng(link), count);
    });

    public ICommand ReceiveFromPhoneCommand => new RelayCommand(() =>
    {
        if (!ConfirmLeave()) return;
        if (TransferDialogs.AskForLink() is not { } text) return;
        try
        {
            ImportReport r;
            using (var json = PromptTransfer.ReadLink(text)) r = _store.Import(json);
            Reload();
            Notice = "From your phone: " + ImportNotice(r);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            Notice = $"Nothing was imported: {ex.Message}";
        }
    });
}
