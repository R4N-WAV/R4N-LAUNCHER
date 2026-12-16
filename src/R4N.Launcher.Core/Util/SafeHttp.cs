using System.Net;
using System.Net.Http.Headers;
using R4N.Launcher.Core.Catalog;

namespace R4N.Launcher.Core.Util;

public sealed class HttpStatusError(HttpStatusCode status, TimeSpan? retryAfter, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>One HttpClient for the process (connection reuse). Redirects are followed by hand so that every
/// hop is HTTPS to an allowed GitHub host; anonymous requests only (no credentials in the client).</summary>
public sealed class SafeHttp : IDisposable
{
    private readonly HttpClient _client;
    public static readonly string UserAgent = $"4Audio-Launcher/{typeof(SafeHttp).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"}";

    public SafeHttp(HttpMessageHandler? handler = null)
    {
        handler ??= new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            ConnectTimeout = TimeSpan.FromSeconds(20),
            UseCookies = false,
        };
        _client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
    }

    /// <summary>Sends a GET, following up to 5 redirects within the allowed hosts. The caller owns the response.</summary>
    public async Task<HttpResponseMessage> GetAsync(string url, Action<HttpRequestHeaders>? headers, CancellationToken ct, TimeSpan? headerTimeout = null)
    {
        var current = url;
        for (var hop = 0; hop < 6; hop++)
        {
            if (!CatalogValidator.IsAllowedUrl(current))
                throw new InvalidOperationException($"refusing to download from {SafeHost(current)}: not an allowed 4 Audio/GitHub address");
            using var req = new HttpRequestMessage(HttpMethod.Get, current);
            headers?.Invoke(req.Headers);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(headerTimeout ?? TimeSpan.FromSeconds(60));
            HttpResponseMessage resp;
            try
            {
                resp = await _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"{SafeHost(current)} did not answer in time");
            }
            if ((int)resp.StatusCode is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is { } loc)
            {
                current = (loc.IsAbsoluteUri ? loc : new Uri(new Uri(current), loc)).ToString();
                resp.Dispose();
                continue;
            }
            return resp;
        }
        throw new InvalidOperationException("too many redirects");
    }

    public static TimeSpan? RetryAfter(HttpResponseMessage r, DateTimeOffset now)
    {
        if (r.Headers.RetryAfter is { } ra)
            return ra.Delta ?? (ra.Date is { } d ? d - now : null);
        if (r.Headers.TryGetValues("x-ratelimit-reset", out var v) && long.TryParse(v.FirstOrDefault(), out var epoch))
            return DateTimeOffset.FromUnixTimeSeconds(epoch) - now;
        return null;
    }

    public static string SafeHost(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "an invalid address";

    public void Dispose() => _client.Dispose();
}
