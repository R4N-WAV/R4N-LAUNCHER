using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using R4N.Launcher.Core.Trust;

namespace R4N.Launcher.Tests;

public class SigstoreVerifierTests : IDisposable
{
    private readonly FakeSigstore _pki = new();
    private readonly byte[] _artifact = Encoding.UTF8.GetBytes("{\"schema\":1,\"sequence\":7}");
    private SigstoreVerifier Verifier(bool log = true) => new(_pki.TrustRoot(log));

    [Fact]
    public void Valid_bundle_verifies_with_identity_and_time()
    {
        var r = Verifier().Verify(_artifact, _pki.Sign(_artifact), SignerPolicy.R4NCatalog);
        Assert.True(r.Valid, r.Reason);
        Assert.Equal(FakeSigstore.Identity, r.Identity);
        Assert.NotNull(r.SignedAt);
    }

    [Fact]
    public void Tampered_artifact_is_rejected()
    {
        var bundle = _pki.Sign(_artifact);
        var tampered = Encoding.UTF8.GetBytes("{\"schema\":1,\"sequence\":8}");
        var r = Verifier().Verify(tampered, bundle, SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
    }

    [Theory]
    [InlineData("https://github.com/someone/else/.github/workflows/catalog.yml@refs/heads/main")]
    [InlineData("https://github.com/R4N-WAV/R4N-LAUNCHER/.github/workflows/other.yml@refs/heads/main")]
    [InlineData("https://github.com/R4N-WAV/R4N-LAUNCHER/.github/workflows/catalog.yml@refs/pull/1/merge")]
    public void Other_signers_are_rejected(string identity)
    {
        var r = Verifier().Verify(_artifact, _pki.Sign(_artifact, new FakeSigstore.Options(Identity: identity)), SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
        Assert.Contains("not by the 4 Audio catalog workflow", r.Reason);
    }

    [Fact]
    public void Other_issuer_is_rejected()
    {
        var r = Verifier().Verify(_artifact, _pki.Sign(_artifact, new FakeSigstore.Options(Issuer: "https://accounts.google.com")), SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
        Assert.Contains("issuer", r.Reason);
    }

    [Fact]
    public void Log_entry_signed_by_unknown_key_gives_no_trusted_time()
    {
        using var rogue = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var r = Verifier().Verify(_artifact, _pki.Sign(_artifact, new FakeSigstore.Options(SignWithLogKey: rogue)), SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
        Assert.Contains("inclusion promise signature invalid", r.Reason);
    }

    [Fact]
    public void Log_entry_for_another_artifact_is_rejected()
    {
        var r = Verifier().Verify(_artifact, _pki.Sign(_artifact, new FakeSigstore.Options(LoggedArtifact: Encoding.UTF8.GetBytes("other"))), SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
        Assert.Contains("different artifact", r.Reason);
    }

    [Fact]
    public void Signature_logged_outside_certificate_lifetime_is_rejected()
    {
        // certificate valid from -30 min to -20 min, entry integrated now
        var r = Verifier().Verify(_artifact, _pki.Sign(_artifact, new FakeSigstore.Options(CertMinutesFromNow: -30)), SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
        Assert.Contains("outside the certificate's validity", r.Reason);
    }

    [Fact]
    public void Without_a_trusted_log_there_is_no_trusted_time()
    {
        var r = Verifier(log: false).Verify(_artifact, _pki.Sign(_artifact), SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
        Assert.Contains("no verifiable", r.Reason);
    }

    [Fact]
    public void Certificate_from_another_ca_is_rejected()
    {
        using var other = new FakeSigstore();
        var r = new SigstoreVerifier(other.TrustRoot()).Verify(_artifact, _pki.Sign(_artifact), SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
    }

    [Fact]
    public void Non_code_signing_certificate_is_rejected()
    {
        var r = Verifier().Verify(_artifact, _pki.Sign(_artifact, new FakeSigstore.Options(CodeSigning: false)), SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
    }

    [Fact]
    public void Garbage_bundle_is_a_clean_failure()
    {
        var r = Verifier().Verify(_artifact, JsonDocument.Parse("{\"mediaType\":\"application/vnd.dev.sigstore.bundle.v0.3+json\",\"verificationMaterial\":{}}").RootElement, SignerPolicy.R4NCatalog);
        Assert.False(r.Valid);
    }

    [Fact]
    public void Embedded_public_good_trust_root_loads()
    {
        var t = SigstoreTrustRoot.Embedded();
        Assert.NotEmpty(t.CertificateAuthorities);
        Assert.Contains(t.TransparencyLogs, l => l.KeyDetails.Contains("ECDSA"));
        Assert.NotEmpty(t.TimestampAuthorities);
    }

    public void Dispose() => _pki.Dispose();
}
