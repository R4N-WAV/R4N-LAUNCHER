using System.Net;
using System.Text;
using System.Text.Json;
using R4N.Launcher.Core.Trust;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Core.Catalog;

public enum CatalogHealth
{
    /// <summary>Nothing verified yet (first start, offline).</summary>
    None,
    /// <summary>Verified and checked recently.</summary>
    Current,
    /// <summary>Showing the last verified catalog; the latest check failed.</summary>
    CheckFailed,
    /// <summary>The verified catalog passed its expiry: newer releases may exist that it cannot show.</summary>
    Expired,
}

public sealed record CatalogState(
    CatalogFeed? Feed,
    CatalogHealth Health,
    DateTimeOffset? LastSuccessUtc,
    DateTimeOffset? LastAttemptUtc,
    string? LastError,
    DateTimeOffset? NextAttemptUtc,
    bool Refreshing,
    IReadOnlyList<string> Problems)
{
    public static CatalogState Empty { get; } = new(null, CatalogHealth.None, null, null, null, null, false, []);
}

/// <summary>Fetches, verifies, caches and serves the signed catalog. The cache is only ever written with a
/// catalog that verified, and it is verified again when read.</summary>
public sealed class CatalogService
{
    public static readonly Uri DefaultFeed = new("https://github.com/R4N-WAV/R4N-LAUNCHER/releases/download/catalog/catalog.json");
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan PeriodicInterval = TimeSpan.FromHours(6);
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(15);
    private const int MaxCatalogBytes = 16 << 20;

    private sealed class Meta
    {
        public string? ETag { get; set; }
        public DateTimeOffset? LastSuccessUtc { get; set; }
        public DateTimeOffset? LastAttemptUtc { get; set; }
        public string? LastError { get; set; }
        public DateTimeOffset? NextAttemptUtc { get; set; }
        public int Failures { get; set; }
        public long Sequence { get; set; }
    }

    private readonly SafeHttp _http;
    private readonly string _dir;
    private readonly SigstoreVerifier _verifier;
    private readonly SignerPolicy _policy;
    private readonly TimeProvider _clock;
    private readonly Uri _feedUri;
    private readonly Log _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _inflightLock = new();
    private Task<CatalogState>? _inflight;
    private Meta _meta = new();
    private CatalogFeed? _feed;
    private List<string> _problems = [];

    public CatalogState Current { get; private set; } = CatalogState.Empty;
    public event Action<CatalogState>? Changed;

    public CatalogService(SafeHttp http, string cacheDir, SigstoreVerifier verifier, SignerPolicy policy,
                          TimeProvider? clock = null, Uri? feedUri = null, Log? log = null)
    {
        _http = http; _dir = cacheDir; _verifier = verifier; _policy = policy;
        _clock = clock ?? TimeProvider.System; _feedUri = feedUri ?? DefaultFeed; _log = log ?? Log.Null;
        Directory.CreateDirectory(_dir);
    }

    private string CacheFile => Path.Combine(_dir, "catalog.json");
    private string MetaFile => Path.Combine(_dir, "catalog-state.json");

    /// <summary>Loads the cached catalog (fast path at startup). Never touches the network.</summary>
    public CatalogState LoadCache()
    {
        try
        {
            if (File.Exists(MetaFile))
                _meta = JsonSerializer.Deserialize<Meta>(File.ReadAllText(MetaFile), CatalogFeed.Json) ?? new Meta();
        }
        catch (Exception ex) when (ex is JsonException or IOException) { _meta = new Meta(); }
        if (File.Exists(CacheFile))
        {
            try
            {
                var (feed, problems) = Open(File.ReadAllBytes(CacheFile));
                _feed = feed; _problems = problems;
            }
            catch (Exception ex)
            {
                _log.Warn($"cached catalog rejected: {ex.Message}");
                _feed = null;
                _meta.ETag = null;
            }
        }
        return Publish(false);
    }

    public bool IsStale => _meta.LastSuccessUtc is not { } t || _clock.GetUtcNow() - t > StaleAfter;

    /// <summary>Checks for a newer catalog. Concurrent calls share one request; failures back off
    /// (manual refresh respects the backoff too, and says when the next attempt is allowed).</summary>
    public Task<CatalogState> RefreshAsync(CancellationToken ct = default)
    {
        lock (_inflightLock)
        {
            if (_inflight is { IsCompleted: false }) return _inflight;
            _inflight = RefreshCoreAsync(ct);
            return _inflight;
        }
    }

    private async Task<CatalogState> RefreshCoreAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _clock.GetUtcNow();
            if (_meta.NextAttemptUtc is { } next && next > now)
                return Publish(false);
            if (_feed is not null && _meta.LastSuccessUtc is { } ok && now - ok < MinInterval)
                return Publish(false);   // just checked: repeated clicks do not repeat the request
            Publish(true);
            _meta.LastAttemptUtc = now;
            try
            {
                using var resp = await _http.GetAsync(_feedUri.ToString(), h =>
                {
                    if (_feed is not null && _meta.ETag is { } etag) h.TryAddWithoutValidation("If-None-Match", etag);
                    h.Accept.ParseAdd("application/json, application/octet-stream");
                }, ct).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.NotModified && _feed is not null)
                {
                    Succeeded(now);
                    return Publish(false);
                }
                if (!resp.IsSuccessStatusCode)
                    throw new HttpStatusError(resp.StatusCode, SafeHttp.RetryAfter(resp, now),
                        resp.StatusCode == HttpStatusCode.NotFound ? "the catalog is not published yet" : $"the catalog server answered {(int)resp.StatusCode}");
                var bytes = await ReadBoundedAsync(resp.Content, MaxCatalogBytes, ct).ConfigureAwait(false);
                var (feed, problems) = Open(bytes);
                if (_feed is not null && feed.Sequence < _feed.Sequence)
                    throw new InvalidDataException($"the server offered an older catalog (#{feed.Sequence}) than the one already verified (#{_feed.Sequence})");
                AtomicFile.WriteAllBytes(CacheFile, bytes);
                _feed = feed; _problems = problems;
                _meta.ETag = resp.Headers.ETag?.ToString();
                _meta.Sequence = feed.Sequence;
                Succeeded(now);
                _log.Info($"catalog #{feed.Sequence} verified: {feed.Products.Count} products");
                return Publish(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _meta.Failures++;
                var backoff = TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(_meta.Failures - 1, 6))));
                if (ex is HttpStatusError { RetryAfter: { } ra } && ra > backoff) backoff = ra > TimeSpan.FromHours(6) ? TimeSpan.FromHours(6) : ra;
                _meta.NextAttemptUtc = now + backoff;
                _meta.LastError = Describe(ex);
                _log.Warn($"catalog check failed: {_meta.LastError}");
                SaveMeta();
                return Publish(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Succeeded(DateTimeOffset now)
    {
        _meta.LastSuccessUtc = now; _meta.LastError = null; _meta.Failures = 0; _meta.NextAttemptUtc = null;
        SaveMeta();
    }

    /// <summary>Envelope -> signature check -> feed -> bounds. Throws if anything is off.</summary>
    internal (CatalogFeed, List<string>) Open(byte[] bytes)
    {
        var env = JsonSerializer.Deserialize<CatalogEnvelope>(bytes, CatalogFeed.Json) ?? throw new InvalidDataException("empty catalog");
        if (env.Schema != 1) throw new InvalidDataException($"catalog envelope schema {env.Schema} is not supported");
        var payload = Convert.FromBase64String(env.Payload);
        var check = _verifier.Verify(payload, env.SigstoreBundle, _policy);
        if (!check.Valid) throw new InvalidDataException("catalog signature rejected: " + check.Reason);
        var feed = JsonSerializer.Deserialize<CatalogFeed>(payload, CatalogFeed.Json) ?? throw new InvalidDataException("empty feed");
        var problems = CatalogValidator.Sanitize(feed);
        ReviewedFacts.Embedded.Apply(feed);
        return (feed, problems);
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, int limit, CancellationToken ct)
    {
        if (content.Headers.ContentLength > limit) throw new InvalidDataException("catalog larger than allowed");
        await using var s = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > limit) throw new InvalidDataException("catalog larger than allowed");
        }
        return ms.ToArray();
    }

    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException h when h.InnerException is System.Net.Sockets.SocketException => "no connection to GitHub (offline?)",
        HttpRequestException => "network error while contacting GitHub",
        TimeoutException t => t.Message,
        HttpStatusError s when (int)s.Status is 403 or 429 => "GitHub is limiting requests right now",
        _ => ex.Message,
    };

    private void SaveMeta()
    {
        try { AtomicFile.WriteAllText(MetaFile, JsonSerializer.Serialize(_meta, CatalogFeed.Json)); }
        catch (IOException ex) { _log.Warn($"catalog state not saved: {ex.Message}"); }
    }

    private CatalogState Publish(bool refreshing)
    {
        var now = _clock.GetUtcNow();
        var health = _feed is null ? CatalogHealth.None
            : _feed.ExpiresUtc < now ? CatalogHealth.Expired
            : _meta.LastError is not null ? CatalogHealth.CheckFailed
            : CatalogHealth.Current;
        Current = new CatalogState(_feed, health, _meta.LastSuccessUtc, _meta.LastAttemptUtc, _meta.LastError,
                                   _meta.NextAttemptUtc, refreshing, _problems.Concat(_feed?.Problems ?? []).ToList());
        Changed?.Invoke(Current);
        return Current;
    }
}
