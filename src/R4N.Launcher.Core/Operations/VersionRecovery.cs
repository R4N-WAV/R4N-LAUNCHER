using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Core.Operations;

/// <summary>One recovered label, as written to the recovery ledger (version-recovery.jsonl).</summary>
public sealed record RecoveryEntry(DateTimeOffset AtUtc, string Store, string ProductId, string BuildId, string From, string To, string Basis);

/// <summary>Brings the launcher's own records in line with the publisher's version corrections (Data Pack §2):
/// a receipt that names a corrected build by its published label (IH1 build bad885d recorded as "1.0.0") gets the
/// corrected version, keeps the published label in <see cref="Receipt.PublishedVersion"/>, and an entry is
/// appended to the recovery ledger. Scoped by the exact buildId, never by the string "1.0.0"; a genuine 1.0.0 is
/// untouched; a receipt whose version is already something else (a later, legitimate install) is untouched.
/// Each edit is conditional on the receipt still holding the published label and is written atomically
/// (stage, then rename), so a rerun after an interruption finishes the remaining edits and a second run changes
/// nothing. It runs before any operation starts (the launcher is single-instance) and never touches plug-in
/// files. Other launcher data (prompts, settings, history, unknown fields) is not rewritten.</summary>
public sealed class VersionRecovery(ReceiptStore receipts, string ledgerFile, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public IReadOnlyList<RecoveryEntry> Run(CatalogFeed feed)
    {
        var corrected = feed.Products.SelectMany(p => p.Releases.Where(r => r.PublishedVersion is not null).Select(r => (p.ProductId, r)))
                            .ToDictionary(x => (x.ProductId, x.r.BuildId), x => x.r);
        var done = new List<RecoveryEntry>();
        if (corrected.Count == 0) return done;
        foreach (var rc in receipts.All().ToList())
        {
            if (!corrected.TryGetValue((rc.ProductId, rc.BuildId), out var rel)) continue;
            if (rc.Version != rel.PublishedVersion) continue;      // already recovered, or a different install
            var fresh = receipts.Get(rc.ProductId);                 // re-read: plan from the current revision only
            if (fresh is null || fresh.BuildId != rc.BuildId || fresh.Version != rel.PublishedVersion) continue;
            receipts.Save(fresh with { Version = rel.Version, PublishedVersion = rel.PublishedVersion });
            var e = new RecoveryEntry(_clock.GetUtcNow(), "receipt", rc.ProductId, rc.BuildId, rel.PublishedVersion!, rel.Version, rel.CorrectionBasis ?? "");
            Append(e);
            done.Add(e);
        }
        return done;
    }

    private void Append(RecoveryEntry e)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ledgerFile))!);
        File.AppendAllText(ledgerFile, JsonSerializer.Serialize(e, CatalogFeed.Json) + Environment.NewLine);
    }
}
