using System.Text.Json;
using System.Text.Json.Serialization;

namespace R4N.Launcher.Core.Catalog;

/// <summary>Publisher-reviewed facts (catalog/reviewed.json) for catalogs signed before the feed carried them:
/// bullet notes and declared equivalence per release, legacy history and delivery per product. A release fact
/// applies only to the exact buildId it names, and never replaces a value the signed feed already has, so a
/// newer signed catalog always wins and a rebuild under the same version inherits nothing.</summary>
public sealed class ReviewedFacts
{
    public int Schema { get; set; }
    public Dictionary<string, ReviewedProduct> Products { get; set; } = [];

    public sealed class ReviewedProduct
    {
        public Dictionary<string, ReviewedRelease> Releases { get; set; } = [];
        public List<HistoricalRelease>? History { get; set; }
        public string? Delivery { get; set; }
    }

    public sealed class ReviewedRelease
    {
        public List<string>? Notes { get; set; }
        public List<string>? EquivalentTo { get; set; }
        public string? EquivalenceBasis { get; set; }
        public string? Source { get; set; }
        /// <summary>The product's own version for a release published under a renumbered label.</summary>
        public ReviewedCorrection? Correction { get; set; }
        /// <summary>Why the release's version record is under review (conflicting evidence, not yet resolved).</summary>
        public string? Review { get; set; }
    }

    public sealed class ReviewedCorrection
    {
        public string Version { get; set; } = "";
        public string PublishedAs { get; set; } = "";
        public string Basis { get; set; } = "";
    }

    private static readonly JsonSerializerOptions Options = new(CatalogFeed.Json)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    public static ReviewedFacts Parse(Stream s) => JsonSerializer.Deserialize<ReviewedFacts>(s, Options) ?? new();

    private static readonly Lazy<ReviewedFacts> _embedded = new(() =>
    {
        using var s = typeof(ReviewedFacts).Assembly.GetManifestResourceStream("reviewed.json");
        return s is null ? new ReviewedFacts() : Parse(s);
    });

    public static ReviewedFacts Embedded => _embedded.Value;

    public void Apply(CatalogFeed feed)
    {
        if (Schema != 1) return;
        foreach (var p in feed.Products)
        {
            if (!Products.TryGetValue(p.ProductId, out var rv)) continue;
            foreach (var r in p.Releases)
            {
                if (!rv.Releases.TryGetValue(r.BuildId, out var f)) continue;
                ApplyCorrection(p, r, f);
                if (f.Notes is { Count: > 0 } && (r.Notes is null || f.Correction is not null && r.CorrectionBasis == f.Correction.Basis))
                    r.Notes = f.Notes.ToList();   // a corrected release reads its corrected notes
                r.VersionReview ??= f.Review;
                if (r.EquivalentTo is null && f.EquivalentTo is { Count: > 0 })
                {
                    r.EquivalentTo = f.EquivalentTo.ToList();
                    r.EquivalenceBasis = f.EquivalenceBasis;
                }
            }
            p.History ??= rv.History?.Select(h => new HistoricalRelease
            {
                Version = h.Version, Channel = h.Channel, Date = h.Date, Notes = h.Notes.ToList(), Source = h.Source,
            }).ToList();
            p.Delivery ??= rv.Delivery;
            p.Releases.Sort((a, b) => b.SemVer.CompareTo(a.SemVer));
            CatalogValidator.BoundProductExtras(p, []);
        }
    }

    /// <summary>Applies a version correction to the exact build named, only when the release still carries the
    /// label the correction says it was published under (a signed feed that already applied it, or a later
    /// republication under another label, is left alone), and only when no other release of the product already
    /// has the corrected version. The published label is kept in <see cref="CatalogRelease.PublishedVersion"/>.</summary>
    private static void ApplyCorrection(CatalogProduct p, CatalogRelease r, ReviewedRelease f)
    {
        if (f.Correction is not { } c || r.PublishedVersion is not null) return;
        if (!Versioning.SemVersion.TryParse(c.Version, out var canonical) || r.Version != c.PublishedAs) return;
        if (p.Releases.Any(o => o != r && o.SemVer == canonical)) return;
        r.PublishedVersion = r.Version;
        r.Version = canonical.ToString();
        r.CorrectionBasis = c.Basis.Length > 400 ? c.Basis[..400] : c.Basis;
        // a declared equivalence with its own (corrected) version says nothing any more
        r.EquivalentTo = r.EquivalentTo?.Where(v => Versioning.SemVersion.ParseLoose(v) is { } x && x < canonical).ToList();
        if (r.EquivalentTo is { Count: 0 }) { r.EquivalentTo = null; r.EquivalenceBasis = null; }
    }
}
