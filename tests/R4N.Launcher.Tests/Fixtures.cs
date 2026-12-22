using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Platform;
using R4N.Launcher.Core.Trust;

namespace R4N.Launcher.Tests;

/// <summary>SYNTHETIC test material only: a throwaway Sigstore-like PKI (root, intermediate, Fulcio-style leaf,
/// Rekor-style log key) generated per test run. It proves the verifier's logic, not the public instance.</summary>
public sealed class FakeSigstore : IDisposable
{
    public const string Identity = "https://github.com/R4N-WAV/R4N-LAUNCHER/.github/workflows/catalog.yml@refs/heads/main";
    public const string Issuer = "https://token.actions.githubusercontent.com";
    public ECDsa RootKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public ECDsa InterKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public ECDsa LogKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public X509Certificate2 Root { get; }
    public X509Certificate2 Intermediate { get; }
    public byte[] LogId => SHA256.HashData(LogKey.ExportSubjectPublicKeyInfo());

    public FakeSigstore()
    {
        var now = DateTimeOffset.UtcNow;
        var rootReq = new CertificateRequest("CN=test-root", RootKey, HashAlgorithmName.SHA384);
        rootReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        rootReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        rootReq.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(rootReq.PublicKey, false));
        Root = rootReq.CreateSelfSigned(now.AddYears(-1), now.AddYears(5));
        var interReq = new CertificateRequest("CN=test-intermediate", InterKey, HashAlgorithmName.SHA384);
        interReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        interReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        interReq.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(interReq.PublicKey, false));
        interReq.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(Root, true, false));
        using var i = interReq.Create(Root, now.AddYears(-1), now.AddYears(4), [1, 2, 3, 4]);
        Intermediate = i.CopyWithPrivateKey(InterKey);
    }

    public SigstoreTrustRoot TrustRoot(bool includeLog = true) => SigstoreTrustRoot.FromJson(JsonDocument.Parse(TrustRootJson(includeLog)).RootElement);

    public string TrustRootJson(bool includeLog = true)
    {
        var start = DateTimeOffset.UtcNow.AddYears(-1).ToString("O");
        var root = new JsonObject
        {
            ["certificateAuthorities"] = new JsonArray(new JsonObject
            {
                ["certChain"] = new JsonObject { ["certificates"] = new JsonArray(
                    new JsonObject { ["rawBytes"] = Convert.ToBase64String(Intermediate.RawData) },
                    new JsonObject { ["rawBytes"] = Convert.ToBase64String(Root.RawData) }) },
                ["validFor"] = new JsonObject { ["start"] = start },
            }),
            ["tlogs"] = includeLog
                ? new JsonArray(new JsonObject
                {
                    ["publicKey"] = new JsonObject
                    {
                        ["rawBytes"] = Convert.ToBase64String(LogKey.ExportSubjectPublicKeyInfo()),
                        ["keyDetails"] = "PKIX_ECDSA_P256_SHA_256",
                        ["validFor"] = new JsonObject { ["start"] = start },
                    },
                    ["logId"] = new JsonObject { ["keyId"] = Convert.ToBase64String(LogId) },
                })
                : new JsonArray(),
        };
        return root.ToJsonString();
    }

    public sealed record Options(string Identity = FakeSigstore.Identity, string Issuer = FakeSigstore.Issuer, bool CodeSigning = true,
                                 int CertMinutesFromNow = -5, int IntegratedSecondsFromNow = 0, byte[]? LoggedArtifact = null,
                                 ECDsa? SignWithLogKey = null);

    /// <summary>A v0.3 bundle with message signature + hashedrekord entry + inclusion promise.</summary>
    public JsonElement Sign(byte[] artifact, Options? o = null)
    {
        o ??= new Options();
        var now = DateTimeOffset.UtcNow;
        using var leafKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest("", leafKey, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddUri(new Uri(o.Identity));
        req.CertificateExtensions.Add(san.Build(true));
        if (o.CodeSigning) req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.3") }, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        var w = new AsnWriter(AsnEncodingRules.DER);
        w.WriteCharacterString(UniversalTagNumber.UTF8String, o.Issuer);
        req.CertificateExtensions.Add(new X509Extension("1.3.6.1.4.1.57264.1.8", w.Encode(), false));
        var notBefore = now.AddMinutes(o.CertMinutesFromNow);
        using var leaf = req.Create(Intermediate, notBefore, notBefore.AddMinutes(10), [9, 9, 9]);

        var sig = leafKey.SignData(artifact, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var pem = Encoding.ASCII.GetBytes(leaf.ExportCertificatePem());
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            apiVersion = "0.0.1", kind = "hashedrekord",
            spec = new
            {
                data = new { hash = new { algorithm = "sha256", value = Convert.ToHexStringLower(SHA256.HashData(o.LoggedArtifact ?? artifact)) } },
                signature = new { content = Convert.ToBase64String(sig), publicKey = new { content = Convert.ToBase64String(pem) } },
            },
        });
        var integrated = now.AddSeconds(o.IntegratedSecondsFromNow).ToUnixTimeSeconds();
        const long logIndex = 4242;
        var canonical = $"{{\"body\":\"{Convert.ToBase64String(body)}\",\"integratedTime\":{integrated},\"logID\":\"{Convert.ToHexStringLower(LogId)}\",\"logIndex\":{logIndex}}}";
        var set = (o.SignWithLogKey ?? LogKey).SignData(Encoding.ASCII.GetBytes(canonical), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var bundle = new JsonObject
        {
            ["mediaType"] = "application/vnd.dev.sigstore.bundle.v0.3+json",
            ["verificationMaterial"] = new JsonObject
            {
                ["certificate"] = new JsonObject { ["rawBytes"] = Convert.ToBase64String(leaf.RawData) },
                ["tlogEntries"] = new JsonArray(new JsonObject
                {
                    ["logIndex"] = logIndex.ToString(),
                    ["logId"] = new JsonObject { ["keyId"] = Convert.ToBase64String(LogId) },
                    ["kindVersion"] = new JsonObject { ["kind"] = "hashedrekord", ["version"] = "0.0.1" },
                    ["integratedTime"] = integrated.ToString(),
                    ["inclusionPromise"] = new JsonObject { ["signedEntryTimestamp"] = Convert.ToBase64String(set) },
                    ["canonicalizedBody"] = Convert.ToBase64String(body),
                }),
            },
            ["messageSignature"] = new JsonObject
            {
                ["messageDigest"] = new JsonObject { ["algorithm"] = "SHA2_256", ["digest"] = Convert.ToBase64String(SHA256.HashData(artifact)) },
                ["signature"] = Convert.ToBase64String(sig),
            },
        };
        return JsonDocument.Parse(bundle.ToJsonString()).RootElement.Clone();
    }

    public byte[] Envelope(CatalogFeed feed, Options? o = null)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(feed, CatalogFeed.Json);
        return JsonSerializer.SerializeToUtf8Bytes(new { schema = 1, payload = Convert.ToBase64String(payload), sigstoreBundle = Sign(payload, o) });
    }

    public void Dispose()
    {
        RootKey.Dispose(); InterKey.Dispose(); LogKey.Dispose(); Root.Dispose(); Intermediate.Dispose();
    }
}

public static class Samples
{
    public static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    public static CatalogRelease Release(string version, string bundle = "Test.vst3", string channel = "stable",
                                        IDictionary<string, byte[]>? files = null, byte[]? installer = null, string family = "inno",
                                        string key = "{11111111-2222-3333-4444-555555555555}_is1", string minLauncher = "1.0.0")
    {
        files ??= new Dictionary<string, byte[]> { [$"{bundle}/Contents/x86_64-win/{Path.GetFileNameWithoutExtension(bundle)}.vst3"] = Encoding.UTF8.GetBytes("binary " + version) };
        installer ??= Encoding.UTF8.GetBytes("installer " + version);
        return new CatalogRelease
        {
            Version = version, Channel = channel, BuildId = $"test@{version}", SourceCommit = new string('a', 40), MinLauncherVersion = minLauncher,
            Tag = "v" + version, ReleaseUrl = "https://github.com/R4N-WAV/test/releases/tag/v" + version, ManifestSha256 = new string('b', 64),
            Installer = new InstallerFile
            {
                Name = $"Test-{version}-Setup.exe", Url = $"https://github.com/R4N-WAV/test/releases/download/v{version}/Test-{version}-Setup.exe",
                Sha256 = Sha(installer), Size = installer.Length, Family = family, UninstallKey = key, Scope = "machine",
            },
            Bundle = new BundleInfo { Name = bundle, Root = "vst3" },
            Files = files.Select(kv => new ManagedFile { Root = "vst3", Path = kv.Key, Sha256 = Sha(kv.Value), Size = kv.Value.Length }).ToList(),
        };
    }

    public static CatalogProduct Product(string id = "r4n.test", params CatalogRelease[] releases) => new()
    {
        ProductId = id, DisplayName = "Test", Description = "A test product", Category = "Effect", SourceRepo = "R4N-WAV/test",
        Releases = releases.Length > 0 ? releases.ToList() : [Release("1.0.0")],
    };

    public static CatalogFeed Feed(long sequence = 1, params CatalogProduct[] products) => new()
    {
        Schema = 1, Publisher = "R4N", Sequence = sequence, GeneratedUtc = DateTimeOffset.UtcNow, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(30),
        Products = products.Length > 0 ? products.ToList() : [Product()],
    };
}

public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "r4n-test-" + Guid.NewGuid().ToString("N")[..8]);
    public TempDir() => Directory.CreateDirectory(Path);
    public string Sub(string name) { var p = System.IO.Path.Combine(Path, name); Directory.CreateDirectory(p); return p; }
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}

public sealed class FakeRegistry : IUninstallRegistry
{
    public Dictionary<string, UninstallEntry> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
    public UninstallEntry? Find(string keyName) => Entries.GetValueOrDefault(keyName);
}

public sealed class FakeLocations(string system, string user) : IVst3Locations
{
    public string SystemRoot { get; } = system;
    public string UserRoot { get; } = user;
    public List<string> Custom { get; } = [];
    public IReadOnlyList<string> AllRoots => new[] { SystemRoot, UserRoot }.Concat(Custom).ToList();
}

public sealed class FakeSystem : ISystemInfo
{
    public int WindowsBuild { get; set; } = 19045;
    public long Free { get; set; } = long.MaxValue;
    public long FreeBytes(string path) => Free;
}

public sealed class FakeLocks : ILockInspector
{
    public List<LockingApp> Lockers { get; } = [];
    public IReadOnlyList<LockingApp> FindLockers(IReadOnlyList<string> files) => files.Count > 0 ? Lockers.ToList() : [];
}

/// <summary>Plays the part of a product installer: on "install" it writes the release's files and the uninstall
/// record; on "uninstall" it removes them. Can be told to fail, refuse, or misbehave.</summary>
public sealed class FakeInstallerRunner(FakeRegistry registry, string vst3Dir) : IInstallerRunner
{
    public Dictionary<string, (CatalogRelease Release, Dictionary<string, byte[]> Payload)> ByInstallerSha { get; } = new();
    public List<(string Exe, IReadOnlyList<string> Args)> Calls { get; } = [];
    public int? ExitCode { get; set; }
    public bool CancelUac { get; set; }
    public bool WriteWrongFiles { get; set; }
    public Action? DuringRun { get; set; }
    /// <summary>Like Ringo's and Ninaivu's: the uninstaller removes its own files and leaves everything else in the folder.</summary>
    public bool RemovesOnlyItsOwnFiles { get; set; }
    public string? UninstallerLeaves { get; set; }

    public void Register(CatalogRelease r, Dictionary<string, byte[]> payload, byte[] installerBytes) => ByInstallerSha[Samples.Sha(installerBytes)] = (r, payload);

    public Task<int> RunElevatedAsync(string exe, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        Calls.Add((exe, arguments));
        if (CancelUac) throw new ElevationCancelledException();
        DuringRun?.Invoke();
        if (ExitCode is { } code && code != 0) return Task.FromResult(code);
        if (arguments.Contains("/VERYSILENT") && arguments.Any(a => a.StartsWith("/LOG=")) && File.Exists(exe) && ByInstallerSha.TryGetValue(Samples.Sha(File.ReadAllBytes(exe)), out var x))
        {
            var bundle = Path.Combine(vst3Dir, x.Release.Bundle.Name);
            if (Directory.Exists(bundle)) Directory.Delete(bundle, true);   // like [InstallDelete]
            foreach (var (path, bytes) in x.Payload)
            {
                var target = Path.Combine(vst3Dir, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, WriteWrongFiles ? Encoding.UTF8.GetBytes("wrong") : bytes);
            }
            var uninst = Path.Combine(Path.GetDirectoryName(vst3Dir)!, "unins000.exe");
            File.WriteAllText(uninst, "uninstaller");
            registry.Entries[x.Release.Installer.UninstallKey] = new UninstallEntry(x.Release.Installer.UninstallKey, "HKLM", "Test", x.Release.Version,
                vst3Dir + Path.DirectorySeparatorChar, $"\"{uninst}\"", null, "R4N");
        }
        else if (exe.EndsWith("unins000.exe", StringComparison.Ordinal))
        {
            foreach (var e in registry.Entries.Values.ToList())
            {
                var bundle = Path.Combine(vst3Dir, "Test.vst3");
                if (RemovesOnlyItsOwnFiles)
                    foreach (var rel in ByInstallerSha.Values.SelectMany(b => b.Payload.Keys).Distinct().Where(k => k != UninstallerLeaves))
                        File.Delete(Path.Combine(vst3Dir, rel.Replace('/', Path.DirectorySeparatorChar)));
                else if (Directory.Exists(bundle)) Directory.Delete(bundle, true);
                registry.Entries.Remove(e.KeyName);
            }
        }
        return Task.FromResult(0);
    }
}

/// <summary>HttpMessageHandler that answers from a script.</summary>
public sealed class ScriptedHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request);
        await Task.Yield();
        return respond(request);
    }
}
