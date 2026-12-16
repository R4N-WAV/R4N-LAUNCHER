using System.Formats.Asn1;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace R4N.Launcher.Core.Trust;

/// <summary>Who may sign the catalog: a Fulcio certificate whose SAN URI matches <see cref="IdentityPattern"/>
/// (the catalog workflow of the distribution repository) and whose OIDC issuer is GitHub Actions.</summary>
public sealed record SignerPolicy(Regex IdentityPattern, string Issuer)
{
    public static SignerPolicy R4NCatalog { get; } = new(
        new Regex(@"^https://github\.com/R4N-WAV/R4N-LAUNCHER/\.github/workflows/catalog\.yml@refs/heads/[\x21-\x7e]+$", RegexOptions.CultureInvariant),
        "https://token.actions.githubusercontent.com");
}

public sealed record SignatureCheck(bool Valid, string Reason, DateTimeOffset? SignedAt = null, string? Identity = null)
{
    public static SignatureCheck Fail(string reason) => new(false, reason);
}

/// <summary>Sigstore trust material: Fulcio CAs, Rekor (v1) log keys and timestamp authorities, read from the
/// public-good trusted_root.json embedded in the launcher (replace the file to follow a root rotation).</summary>
public sealed class SigstoreTrustRoot
{
    public sealed record Authority(IReadOnlyList<X509Certificate2> Chain, DateTimeOffset Start, DateTimeOffset? End);
    public sealed record LogKey(byte[] KeyId, byte[] SubjectPublicKeyInfo, string KeyDetails, DateTimeOffset Start, DateTimeOffset? End);

    public IReadOnlyList<Authority> CertificateAuthorities { get; }
    public IReadOnlyList<Authority> TimestampAuthorities { get; }
    public IReadOnlyList<LogKey> TransparencyLogs { get; }

    public SigstoreTrustRoot(IReadOnlyList<Authority> cas, IReadOnlyList<Authority> tsas, IReadOnlyList<LogKey> tlogs)
    {
        CertificateAuthorities = cas; TimestampAuthorities = tsas; TransparencyLogs = tlogs;
    }

    public static SigstoreTrustRoot Embedded()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("sigstore-trusted-root.json")
                      ?? throw new InvalidOperationException("embedded Sigstore trust root missing");
        using var doc = JsonDocument.Parse(s);
        return FromJson(doc.RootElement);
    }

    public static SigstoreTrustRoot FromJson(JsonElement root)
    {
        static DateTimeOffset Start(JsonElement e) => DateTimeOffset.Parse(e.GetProperty("validFor").GetProperty("start").GetString()!);
        static DateTimeOffset? End(JsonElement e) =>
            e.GetProperty("validFor").TryGetProperty("end", out var end) ? DateTimeOffset.Parse(end.GetString()!) : null;
        static Authority Auth(JsonElement e) => new(
            e.GetProperty("certChain").GetProperty("certificates").EnumerateArray()
                .Select(c => X509CertificateLoader.LoadCertificate(Convert.FromBase64String(c.GetProperty("rawBytes").GetString()!))).ToList(),
            Start(e), End(e));

        var cas = root.TryGetProperty("certificateAuthorities", out var c) ? c.EnumerateArray().Select(Auth).ToList() : [];
        var tsas = root.TryGetProperty("timestampAuthorities", out var t) ? t.EnumerateArray().Select(Auth).ToList() : [];
        var logs = root.TryGetProperty("tlogs", out var l)
            ? l.EnumerateArray().Select(e => new LogKey(
                Convert.FromBase64String(e.GetProperty("logId").GetProperty("keyId").GetString()!),
                Convert.FromBase64String(e.GetProperty("publicKey").GetProperty("rawBytes").GetString()!),
                e.GetProperty("publicKey").GetProperty("keyDetails").GetString() ?? "",
                Start(e.GetProperty("publicKey")), End(e.GetProperty("publicKey")))).ToList()
            : [];
        return new SigstoreTrustRoot(cas, tsas, logs);
    }
}

/// <summary>Offline verification of a Sigstore bundle (v0.1 to v0.3, message signature, hashedrekord) over an
/// artifact. Mirrors sigstore-python's verify_artifact for the parts the catalog uses:
/// 1. the signature verifies over the artifact with the certificate's key (and the digest matches);
/// 2. a trusted time exists: a Rekor v1 inclusion promise (SET) for an entry that is consistent with this
///    artifact, signature and certificate, and/or an RFC 3161 timestamp over the signature from a trusted TSA;
/// 3. the certificate chains to a trusted Fulcio CA at that time, is a code-signing certificate, and was valid then;
/// 4. the certificate identity and issuer satisfy the policy.</summary>
public sealed class SigstoreVerifier(SigstoreTrustRoot trust)
{
    private const string OidcIssuerV1 = "1.3.6.1.4.1.57264.1.1";
    private const string OidcIssuerV2 = "1.3.6.1.4.1.57264.1.8";
    private const string CodeSigningEku = "1.3.6.1.5.5.7.3.3";

    public SignatureCheck Verify(ReadOnlySpan<byte> artifact, JsonElement bundle, SignerPolicy policy)
    {
        try { return VerifyCore(artifact.ToArray(), bundle, policy); }
        catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException
                                       or CryptographicException or AsnContentException or ArgumentException)
        {
            return SignatureCheck.Fail($"malformed signature bundle ({ex.GetType().Name}: {ex.Message})");
        }
    }

    private SignatureCheck VerifyCore(byte[] artifact, JsonElement bundle, SignerPolicy policy)
    {
        var media = bundle.GetProperty("mediaType").GetString() ?? "";
        if (!media.StartsWith("application/vnd.dev.sigstore.bundle", StringComparison.Ordinal))
            return SignatureCheck.Fail($"not a Sigstore bundle ({media})");
        var vm = bundle.GetProperty("verificationMaterial");
        byte[] leafDer;
        if (vm.TryGetProperty("certificate", out var certEl))
            leafDer = B64(certEl.GetProperty("rawBytes"));
        else if (vm.TryGetProperty("x509CertificateChain", out var chainEl))
            leafDer = B64(chainEl.GetProperty("certificates")[0].GetProperty("rawBytes"));
        else
            return SignatureCheck.Fail("bundle has no signing certificate");
        using var leaf = X509CertificateLoader.LoadCertificate(leafDer);

        // 1. signature over the artifact
        if (!bundle.TryGetProperty("messageSignature", out var ms))
            return SignatureCheck.Fail("bundle has no message signature (DSSE bundles are not accepted for the catalog)");
        var signature = B64(ms.GetProperty("signature"));
        var digest = SHA256.HashData(artifact);
        if (ms.TryGetProperty("messageDigest", out var md))
        {
            if (md.GetProperty("algorithm").GetString() != "SHA2_256" || !B64(md.GetProperty("digest")).AsSpan().SequenceEqual(digest))
                return SignatureCheck.Fail("message digest does not match the catalog");
        }
        using (var key = leaf.GetECDsaPublicKey())
        {
            if (key is null) return SignatureCheck.Fail("signing certificate does not hold an ECDSA key");
            if (!key.VerifyData(artifact, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                return SignatureCheck.Fail("signature does not verify over the catalog");
        }

        // 2. trusted time(s)
        var times = new List<DateTimeOffset>();
        var timeErrors = new List<string>();
        if (vm.TryGetProperty("tlogEntries", out var entries))
            foreach (var e in entries.EnumerateArray())
            {
                var (t, err) = CheckLogEntry(e, artifact, signature, leafDer);
                if (t is { } tt) times.Add(tt); else timeErrors.Add(err!);
            }
        if (vm.TryGetProperty("timestampVerificationData", out var tvd) && tvd.TryGetProperty("rfc3161Timestamps", out var tss))
            foreach (var ts in tss.EnumerateArray())
            {
                var (t, err) = CheckTimestamp(B64(ts.GetProperty("signedTimestamp")), signature);
                if (t is { } tt) times.Add(tt); else timeErrors.Add(err!);
            }
        if (times.Count == 0)
            return SignatureCheck.Fail("no verifiable transparency-log entry or timestamp: " + string.Join("; ", timeErrors));

        // 3. certificate valid and chained at every trusted time
        foreach (var t in times)
        {
            if (t < leaf.NotBefore.ToUniversalTime() || t > leaf.NotAfter.ToUniversalTime())
                return SignatureCheck.Fail($"signed at {t:u}, outside the certificate's validity");
            if (!ChainsTo(leaf, trust.CertificateAuthorities, t, out var why))
                return SignatureCheck.Fail("certificate does not chain to a trusted Sigstore CA: " + why);
        }
        if (!leaf.Extensions.OfType<X509EnhancedKeyUsageExtension>().Any(x => x.EnhancedKeyUsages.Cast<Oid>().Any(o => o.Value == CodeSigningEku)))
            return SignatureCheck.Fail("certificate is not a code-signing certificate");

        // 4. identity
        var uris = SanUris(leaf);
        var identity = uris.FirstOrDefault(u => policy.IdentityPattern.IsMatch(u));
        if (identity is null)
            return SignatureCheck.Fail($"signed by {string.Join(", ", uris)}, not by the 4 Audio catalog workflow");
        var issuer = OidcIssuer(leaf);
        if (issuer != policy.Issuer)
            return SignatureCheck.Fail($"certificate issuer {issuer ?? "(none)"} is not {policy.Issuer}");
        return new SignatureCheck(true, "valid", times.Min(), identity);
    }

    private (DateTimeOffset?, string?) CheckLogEntry(JsonElement e, byte[] artifact, byte[] signature, byte[] leafDer)
    {
        if (!e.TryGetProperty("inclusionPromise", out var ip) || !e.TryGetProperty("integratedTime", out var itEl))
            return (null, "log entry without inclusion promise");
        var keyId = B64(e.GetProperty("logId").GetProperty("keyId"));
        var log = trust.TransparencyLogs.FirstOrDefault(l => l.KeyId.AsSpan().SequenceEqual(keyId));
        if (log is null) return (null, "log entry from an unknown transparency log");
        var integrated = long.Parse(Num(itEl));
        var logIndex = long.Parse(Num(e.GetProperty("logIndex")));
        var body = B64(e.GetProperty("canonicalizedBody"));
        var t = DateTimeOffset.FromUnixTimeSeconds(integrated);
        if (t < log.Start || (log.End is { } end && t > end)) return (null, "log key not valid at the entry's time");

        // RFC 8785 canonical JSON of the four fields: ASCII strings and integers only, keys in order
        var canonical = $"{{\"body\":\"{Convert.ToBase64String(body)}\",\"integratedTime\":{integrated},\"logID\":\"{Convert.ToHexStringLower(keyId)}\",\"logIndex\":{logIndex}}}";
        var set = B64(ip.GetProperty("signedEntryTimestamp"));
        if (!log.KeyDetails.Contains("ECDSA", StringComparison.Ordinal))
            return (null, $"log key type {log.KeyDetails} is not supported for inclusion promises");
        using (var k = ECDsa.Create())
        {
            k.ImportSubjectPublicKeyInfo(log.SubjectPublicKeyInfo, out _);
            if (!k.VerifyData(Encoding.ASCII.GetBytes(canonical), set, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
                return (null, "inclusion promise signature invalid");
        }

        // the logged entry must be about this artifact, this signature and this certificate
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        if (root.GetProperty("kind").GetString() != "hashedrekord")
            return (null, "log entry is not a hashedrekord");
        var spec = root.GetProperty("spec");
        var h = spec.GetProperty("data").GetProperty("hash");
        if (h.GetProperty("algorithm").GetString() != "sha256" ||
            !string.Equals(h.GetProperty("value").GetString(), Convert.ToHexStringLower(SHA256.HashData(artifact)), StringComparison.OrdinalIgnoreCase))
            return (null, "log entry is for a different artifact");
        var sig = spec.GetProperty("signature");
        if (!B64(sig.GetProperty("content")).AsSpan().SequenceEqual(signature))
            return (null, "log entry holds a different signature");
        var pem = Encoding.ASCII.GetString(B64(sig.GetProperty("publicKey").GetProperty("content")));
        using (var logged = X509Certificate2.CreateFromPem(pem))
            if (!logged.RawData.AsSpan().SequenceEqual(leafDer))
                return (null, "log entry holds a different certificate");
        return (t, null);
    }

    private (DateTimeOffset?, string?) CheckTimestamp(byte[] token, byte[] signature)
    {
        if (!Rfc3161TimestampToken.TryDecode(token, out var tst, out _))
            return (null, "timestamp cannot be decoded");
        var extra = new X509Certificate2Collection();
        foreach (var a in trust.TimestampAuthorities) foreach (var c in a.Chain) extra.Add(c);
        if (!tst.VerifySignatureForData(signature, out var signer, extra) || signer is null)
            return (null, "timestamp is not over this signature or its signature is invalid");
        var t = tst.TokenInfo.Timestamp;
        foreach (var a in trust.TimestampAuthorities)
        {
            if (t < a.Start || (a.End is { } end && t > end)) continue;
            if (ChainsTo(signer, [a], t, out _)) return (t, null);
        }
        return (null, "timestamp not issued by a trusted timestamp authority");
    }

    private static bool ChainsTo(X509Certificate2 cert, IReadOnlyList<SigstoreTrustRoot.Authority> authorities, DateTimeOffset at, out string why)
    {
        why = "no authority valid at that time";
        foreach (var a in authorities)
        {
            if (at < a.Start || (a.End is { } end && at > end) || a.Chain.Count == 0) continue;
            using var chain = new X509Chain();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(a.Chain[^1]);
            foreach (var c in a.Chain.Take(a.Chain.Count - 1)) chain.ChainPolicy.ExtraStore.Add(c);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.DisableCertificateDownloads = true;
            chain.ChainPolicy.VerificationTime = at.UtcDateTime;
            chain.ChainPolicy.VerificationTimeIgnored = false;
            if (chain.Build(cert)) return true;
            why = string.Join(", ", chain.ChainStatus.Select(s => s.Status.ToString()));
        }
        return false;
    }

    internal static IReadOnlyList<string> SanUris(X509Certificate2 cert)
    {
        var ext = cert.Extensions.FirstOrDefault(e => e.Oid?.Value == "2.5.29.17");
        if (ext is null) return [];
        var list = new List<string>();
        var seq = new AsnReader(ext.RawData, AsnEncodingRules.DER).ReadSequence();
        while (seq.HasData)
        {
            var tag = seq.PeekTag();
            if (tag.TagClass == TagClass.ContextSpecific && tag.TagValue == 6)
                list.Add(seq.ReadCharacterString(UniversalTagNumber.IA5String, new Asn1Tag(TagClass.ContextSpecific, 6)));
            else
                seq.ReadEncodedValue();
        }
        return list;
    }

    internal static string? OidcIssuer(X509Certificate2 cert)
    {
        var v2 = cert.Extensions.FirstOrDefault(e => e.Oid?.Value == OidcIssuerV2);
        if (v2 is not null)
            return new AsnReader(v2.RawData, AsnEncodingRules.DER).ReadCharacterString(UniversalTagNumber.UTF8String);
        var v1 = cert.Extensions.FirstOrDefault(e => e.Oid?.Value == OidcIssuerV1);
        return v1 is null ? null : Encoding.UTF8.GetString(v1.RawData);
    }

    private static byte[] B64(JsonElement e) => Convert.FromBase64String(e.GetString() ?? throw new FormatException("expected base64 string"));
    private static string Num(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetRawText() : e.GetString()!;
}
