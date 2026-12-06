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
                r.Notes ??= f.Notes?.ToList();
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
            CatalogValidator.BoundProductExtras(p, []);
        }
    }
}
