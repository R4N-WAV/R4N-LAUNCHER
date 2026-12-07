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

public enum CheckResult
{
    /// <summary>A newer signed catalog was fetched, verified and is now in use.</summary>
    Updated,
    /// <summary>The source answered and the catalog in use is still the newest (304, or the same sequence).</summary>
    Unchanged,
    /// <summary>The check failed; the last verified catalog stays in use.</summary>
    Failed,
    /// <summary>No request was sent: the server asked the launcher to wait (Retry-After / rate limit).</summary>
    Deferred,
}

public enum CheckError { None, Offline, Timeout, RateLimited, Permission, NotFound, Server, Invalid }

/// <summary>The outcome of one check, as the UI reports it ("Checked just now", "Couldn't check · offline").</summary>
public sealed record CheckOutcome(CheckResult Result, CheckError Error, bool Manual, DateTimeOffset AtUtc, long SequenceBefore, long SequenceAfter, string? Message);

public sealed record CatalogState(
    CatalogFeed? Feed,
    CatalogHealth Health,
    DateTimeOffset? LastSuccessUtc,
    DateTimeOffset? LastAttemptUtc,
    string? LastError,
    DateTimeOffset? NextAttemptUtc,
    bool Refreshing,
    IReadOnlyList<string> Problems,
    CheckOutcome? LastOutcome = null)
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
    /// <summary>Automatic checks closer together than this are answered from memory. A check the producer asks for
    /// (<c>manual: true</c>) always reads the source again.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(15);
    /// <summary>Deadline for the server's response headers, and for one whole check.</summary>
    public static readonly TimeSpan RequestDeadline = TimeSpan.FromSeconds(10), AttemptDeadline = TimeSpan.FromSeconds(30);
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
        /// <summary>A wait the server imposed (Retry-After, rate-limit reset). Manual checks respect only this one.</summary>
        public DateTimeOffset? ServerRetryUtc { get; set; }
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
    private bool _inflightManual;
    private CheckOutcome? _outcome;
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

    /// <summary>Checks for a newer catalog. Concurrent calls share one request. An automatic check (<paramref name="manual"/>
    /// false) is skipped within <see cref="MinInterval"/> of a success and during the failure backoff. A manual check
    /// always reads the source again (with Cache-Control: no-cache, conditional on the ETag of the catalog in use);
    /// it joins a manual check already running, or runs right after an automatic one that is running, and only a
    /// wait the server itself imposed (Retry-After / rate-limit reset) holds it back.</summary>
    public Task<CatalogState> RefreshAsync(bool manual = false, CancellationToken ct = default)
    {
        lock (_inflightLock)
        {
            if (_inflight is { IsCompleted: false } running)
            {
                if (_inflightManual || !manual) return running;
                // a background read is in flight: queue one forced read after it, shared by later clicks
                _inflightManual = true;
                return _inflight = running.ContinueWith(_ => RefreshCoreAsync(true, ct), CancellationToken.None,
                    TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
            }
            _inflightManual = manual;
            _inflight = RefreshCoreAsync(manual, ct);
            return _inflight;
        }
    }

    private async Task<CatalogState> RefreshCoreAsync(bool manual, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _clock.GetUtcNow();
            var before = _feed?.Sequence ?? 0;
            if (_meta.ServerRetryUtc is { } wait && wait > now)
            {
                _outcome = new CheckOutcome(CheckResult.Deferred, CheckError.RateLimited, manual, now, before, before,
                    $"GitHub asked the launcher to wait; the next check is possible at {wait.ToLocalTime():HH:mm}.");
                return Publish(false);
            }
            if (!manual)
            {
                if (_meta.NextAttemptUtc is { } next && next > now)
                    return Publish(false);
                if (_feed is not null && _meta.LastSuccessUtc is { } ok && now - ok < MinInterval)
                    return Publish(false);   // just checked: automatic triggers do not repeat the request
            }
            Publish(true);
            _meta.LastAttemptUtc = now;
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(AttemptDeadline);
            try
            {
                using var resp = await _http.GetAsync(_feedUri.ToString(), h =>
                {
                    if (_feed is not null && _meta.ETag is { } etag) h.TryAddWithoutValidation("If-None-Match", etag);
                    if (manual) h.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                    h.Accept.ParseAdd("application/json, application/octet-stream");
                }, attempt.Token, RequestDeadline).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.NotModified && _feed is not null)
                {
                    Succeeded(now);
                    _outcome = new CheckOutcome(CheckResult.Unchanged, CheckError.None, manual, now, before, before, null);
                    return Publish(false);
                }
                if (!resp.IsSuccessStatusCode)
                    throw new HttpStatusError(resp.StatusCode, SafeHttp.RetryAfter(resp, now), StatusMessage(resp));
                var bytes = await ReadBoundedAsync(resp.Content, MaxCatalogBytes, attempt.Token).ConfigureAwait(false);
                var (feed, problems) = Open(bytes);
                if (_feed is not null && feed.Sequence < _feed.Sequence)
                    throw new InvalidDataException($"the server offered an older catalog (#{feed.Sequence}) than the one already verified (#{_feed.Sequence})");
                AtomicFile.WriteAllBytes(CacheFile, bytes);
                _feed = feed; _problems = problems;
                _meta.ETag = resp.Headers.ETag?.ToString();
                _meta.Sequence = feed.Sequence;
                Succeeded(now);
                _outcome = new CheckOutcome(feed.Sequence > before ? CheckResult.Updated : CheckResult.Unchanged, CheckError.None, manual, now, before, feed.Sequence, null);
                _log.Info($"catalog #{feed.Sequence} verified: {feed.Products.Count} products ({(manual ? "manual" : "automatic")} check)");
                return Publish(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                if (ex is OperationCanceledException) ex = new TimeoutException("GitHub did not answer within 30 seconds");
                _meta.Failures++;
                var backoff = TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, Math.Min(_meta.Failures - 1, 6))));
                if (ex is HttpStatusError { RetryAfter: { } ra } && ra > TimeSpan.Zero)
                {
                    var capped = ra > TimeSpan.FromHours(6) ? TimeSpan.FromHours(6) : ra;
                    _meta.ServerRetryUtc = now + capped;
                    if (capped > backoff) backoff = capped;
                }
                _meta.NextAttemptUtc = now + backoff;
                _meta.LastError = Describe(ex);
                _outcome = new CheckOutcome(CheckResult.Failed, Classify(ex), manual, now, before, before, _meta.LastError);
                _log.Warn($"catalog check failed ({(manual ? "manual" : "automatic")}): {_meta.LastError}");
                SaveMeta();
                return Publish(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string StatusMessage(HttpResponseMessage resp) => (int)resp.StatusCode switch
    {
        404 => "the catalog is not published at the configured address (404)",
        401 or 403 when IsRateLimit(resp) => "GitHub is limiting requests right now",
        401 or 403 => $"GitHub refused access to the catalog ({(int)resp.StatusCode})",
        429 => "GitHub is limiting requests right now",
        _ => $"the catalog server answered {(int)resp.StatusCode}",
    };

    private static bool IsRateLimit(HttpResponseMessage r) =>
        r.Headers.RetryAfter is not null ||
        r.Headers.TryGetValues("x-ratelimit-remaining", out var v) && v.FirstOrDefault() == "0";

    internal static CheckError Classify(Exception ex) => ex switch
    {
        HttpStatusError { Status: (HttpStatusCode)429 } => CheckError.RateLimited,
        HttpStatusError { RetryAfter: not null, Status: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized } => CheckError.RateLimited,
        HttpStatusError { Status: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized } s when s.Message.Contains("limiting") => CheckError.RateLimited,
        HttpStatusError { Status: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized } => CheckError.Permission,
        HttpStatusError { Status: HttpStatusCode.NotFound } => CheckError.NotFound,
        HttpStatusError => CheckError.Server,
        TimeoutException => CheckError.Timeout,
        HttpRequestException => CheckError.Offline,
        InvalidDataException or JsonException or FormatException => CheckError.Invalid,
        _ => CheckError.Server,
    };

    private void Succeeded(DateTimeOffset now)
    {
        _meta.LastSuccessUtc = now; _meta.LastError = null; _meta.Failures = 0; _meta.NextAttemptUtc = null; _meta.ServerRetryUtc = null;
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
        HttpStatusError s => s.Message,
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
                                   _meta.NextAttemptUtc, refreshing, _problems.Concat(_feed?.Problems ?? []).ToList(), _outcome);
        Changed?.Invoke(Current);
        return Current;
    }
}
