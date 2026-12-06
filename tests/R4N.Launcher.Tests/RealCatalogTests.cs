using System.Text;
using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Trust;

namespace R4N.Launcher.Tests;

/// <summary>REAL evidence: data/catalog-real-1.json is the first catalog.json published by the catalog workflow
/// (R4N-WAV/R4N-LAUNCHER, run 47650781347), signed by the public Sigstore instance. Verified fully offline
/// with the embedded public-good trust root, as the launcher does.</summary>
public class RealCatalogTests
{
    private static readonly string File1 = Path.Combine(AppContext.BaseDirectory, "data", "catalog-real-1.json");

    [Fact]
    public void Published_catalog_verifies_with_the_public_good_root()
    {
        var env = JsonSerializer.Deserialize<CatalogEnvelope>(File.ReadAllBytes(File1), CatalogFeed.Json)!;
        var payload = Convert.FromBase64String(env.Payload);
        var r = new SigstoreVerifier(SigstoreTrustRoot.Embedded()).Verify(payload, env.SigstoreBundle, SignerPolicy.R4NCatalog);
        Assert.True(r.Valid, r.Reason);
        Assert.StartsWith("https://github.com/R4N-WAV/R4N-LAUNCHER/.github/workflows/catalog.yml@refs/heads/", r.Identity);
        var feed = JsonSerializer.Deserialize<CatalogFeed>(payload, CatalogFeed.Json)!;
        Assert.Empty(CatalogValidator.Sanitize(feed));
        Assert.Contains(feed.Products, p => p.ProductId == "r4n.anbu" && p.Releases.Any(x => x.Version == "1.0.0"));
    }

    [Fact]
    public void One_changed_byte_is_rejected()
    {
        var env = JsonSerializer.Deserialize<CatalogEnvelope>(File.ReadAllBytes(File1), CatalogFeed.Json)!;
        var payload = Convert.FromBase64String(env.Payload);
        var text = Encoding.UTF8.GetString(payload).Replace("\"sequence\":1", "\"sequence\":2");
        var r = new SigstoreVerifier(SigstoreTrustRoot.Embedded()).Verify(Encoding.UTF8.GetBytes(text), env.SigstoreBundle, SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
    }
}
