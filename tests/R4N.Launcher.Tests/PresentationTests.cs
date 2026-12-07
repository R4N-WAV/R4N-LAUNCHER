using System.Text.Json;
using R4N.Launcher.Core.Catalog;

namespace R4N.Launcher.Tests;

/// <summary>Data Pack §5 with the deliberately fictional fixture (formant control removed, red rebrand): one
/// check replaces copy, cover and gallery as a unit; nothing of the old page survives; partial or older pages
/// never replace a newer one; invalid media references are refused.</summary>
public class PresentationTests
{
    private static string Sha(char c) => new(c, 64);

    private static ProductPresentation Page(string version, string build, int revision, string brand, bool formant, char coverDigest)
    {
        var p = new ProductPresentation
        {
            ProductId = "r4n.test", ReleaseId = build, Version = version, Revision = revision,
            Purpose = "Bends a held note and brings it back to pitch.",
            Features = [new() { Id = "pitch-curve", Title = "Shape the pitch movement", Body = "Draw a rise into the held note, then bring it back to pitch.", Control = "PITCH" }],
            Brand = new() { Revision = brand, CoverId = "cover", Tint = brand == "red" ? "#C8322D" : "#2D5BC8" },
            Gallery = [new() { Id = "curve", Title = "Pitch curve", Caption = "A rising pitch curve", Alt = "Curve rising and returning to its starting pitch", AssetId = "curve", VerifiedRelease = version }],
            Assets = new()
            {
                ["cover"] = new() { Path = "r4n.test/cover.jpg", Sha256 = Sha(coverDigest), Size = 1000, Type = "image/jpeg", Width = 1200, Height = 1200, BrandRevision = brand },
                ["curve"] = new() { Path = "r4n.test/curve.png", Sha256 = Sha('c'), Size = 1000, Type = "image/png", Width = 1600, Height = 900 },
            },
        };
        if (formant) p.Features.Add(new() { Id = "formant-control", Title = "Keep the voice's character", Body = "FORMANT holds the vowel colour while the pitch moves.", Control = "FORMANT" });
        else p.FeaturesRemoved.Add("formant-control");
        return p;
    }

    private static CatalogProduct Product(params CatalogRelease[] r) => Samples.Product("r4n.test", r);

    [Fact]
    public void A_new_release_page_replaces_copy_cover_and_gallery_as_one_unit()
    {
        var v15 = Samples.Release("1.5.0"); var v16 = Samples.Release("1.6.0");
        var product = Product(v15, v16);
        var old = Page("1.5.0", v15.BuildId, 2, "blue", formant: true, coverDigest: 'a');
        product.Presentation = Page("1.6.0", v16.BuildId, 3, "red", formant: false, coverDigest: 'b');
        var view = PresentationSelector.Choose(product, v16, packaged: old, lastAcceptedRevision: 2);
        Assert.True(view.DescribesLatest);
        Assert.Equal(3, view.Page!.Revision);
        Assert.DoesNotContain(view.Page.Features, f => f.Id == "formant-control");      // no union with the old list
        Assert.Equal("red", view.Page.Brand.Revision);
        Assert.Equal(Sha('b'), view.Page.Assets[view.Page.Brand.CoverId].Sha256);
        Assert.Null(view.Gap);
    }

    [Fact]
    public void A_rebrand_without_a_cover_made_for_it_is_refused()
    {
        var v16 = Samples.Release("1.6.0");
        var p = Page("1.6.0", v16.BuildId, 3, "red", false, 'b');
        p.Assets["cover"].BrandRevision = "blue";                                       // the old cover carried forward
        Assert.Contains("brand revision", PresentationValidator.Check(p, Product(v16)));
    }

    [Fact]
    public void Carried_forward_screenshots_must_be_re_attested()
    {
        var v16 = Samples.Release("1.6.0");
        var p = Page("1.6.0", v16.BuildId, 3, "red", false, 'b');
        p.Gallery[0].VerifiedRelease = "1.5.0";
        Assert.Contains("checked against 1.5.0", PresentationValidator.Check(p, Product(v16)));
    }

    [Fact]
    public void Dangling_media_and_unsafe_locations_are_refused()
    {
        var v = Samples.Release("1.6.0");
        var p = Page("1.6.0", v.BuildId, 1, "red", false, 'b');
        p.Gallery[0].AssetId = "nope";
        Assert.NotNull(PresentationValidator.Check(p, Product(v)));
        foreach (var bad in new[] { "../r4n.cry/cover.jpg", "r4n.other/cover.jpg", "C:/x.jpg", "http://github.com/x.jpg", "https://evil.example/x.jpg", "r4n.test/x.svg" })
        {
            var q = Page("1.6.0", v.BuildId, 1, "red", false, 'b');
            q.Assets["curve"].Path = bad;
            Assert.NotNull(PresentationValidator.Check(q, Product(v)));
        }
        var html = Page("1.6.0", v.BuildId, 1, "red", false, 'b');
        html.Features[0].Body = "<script>x</script>";
        Assert.NotNull(PresentationValidator.Check(html, Product(v)));
    }

    [Fact]
    public void Older_revision_is_ignored_unless_it_is_an_explicit_rollback()
    {
        var v = Samples.Release("1.6.0");
        var product = Product(v);
        product.Presentation = Page("1.6.0", v.BuildId, 2, "red", false, 'b');
        var problems = new List<string>();
        Assert.Null(PresentationSelector.Choose(product, v, null, lastAcceptedRevision: 3, problems).Page);
        Assert.Contains(problems, x => x.Contains("older"));
        product.Presentation.Rollback = true;
        Assert.Equal(2, PresentationSelector.Choose(product, v, null, 3).Page!.Revision);
    }

    [Fact]
    public void Partial_page_never_replaces_a_complete_one()
    {
        var v15 = Samples.Release("1.5.0"); var v16 = Samples.Release("1.6.0");
        var product = Product(v15, v16);
        var partial = Page("1.6.0", v16.BuildId, 4, "red", false, 'b');
        partial.Complete = false;
        product.Presentation = partial;
        var view = PresentationSelector.Choose(product, v16, Page("1.5.0", v15.BuildId, 2, "blue", true, 'a'), 2);
        Assert.Equal("1.5.0", view.Page!.Version);
        Assert.False(view.DescribesLatest);
        Assert.Equal("Details for 1.6.0 are not published yet. This page describes 1.5.0.", view.Gap);
        Assert.Equal("About version 1.5.0", PresentationSelector.Qualifier(view, "1.4.0"));
        Assert.Null(PresentationSelector.Qualifier(view, "1.5.0"));
    }

    [Fact]
    public void A_page_for_a_release_the_catalog_does_not_list_is_refused()
    {
        var v = Samples.Release("1.6.0");
        Assert.Contains("does not list", PresentationValidator.Check(Page("1.7.0", "test@1.7.0", 1, "red", false, 'b'), Product(v)));
    }

    [Fact]
    public void Revision_state_survives_a_restart_and_ignores_the_packaged_baseline()
    {
        using var dir = new TempDir();
        var f = Path.Combine(dir.Path, "presentation-state.json");
        var p = Page("1.6.0", "b", 5, "red", false, 'b');
        p.Origin = PresentationOrigin.Packaged;
        var s = new PresentationState(f);
        s.Accept(p);
        Assert.Equal(0, new PresentationState(f).LastAccepted("r4n.test"));
        p.Origin = PresentationOrigin.Catalog;
        s.Accept(p);
        Assert.Equal(5, new PresentationState(f).LastAccepted("r4n.test"));
    }

    [Fact]
    public void Feed_sanitizer_drops_an_invalid_page_but_keeps_the_product()
    {
        var v = Samples.Release("1.6.0");
        var product = Product(v);
        product.Presentation = Page("1.6.0", v.BuildId, 1, "red", false, 'b');
        product.Presentation.Brand.CoverId = "missing";
        var feed = Samples.Feed(1, product);
        var problems = CatalogValidator.Sanitize(feed);
        Assert.Null(feed.Products[0].Presentation);
        Assert.Contains(problems, x => x.Contains("product page ignored"));
    }
}
