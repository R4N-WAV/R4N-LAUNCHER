using System.Net;
using System.Text;
using System.Text.Json;
using R4N.Launcher.Core.Catalog;
using R4N.Launcher.Core.Operations;
using R4N.Launcher.Core.Trust;
using R4N.Launcher.Core.Util;

namespace R4N.Launcher.Tests;

public class CatalogServiceTests : IDisposable
{
    private readonly FakeSigstore _pki = new();
    private readonly TempDir _tmp = new();
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);

    private CatalogService Service(ScriptedHandler h) =>
        new(new SafeHttp(h), _tmp.Sub("catalog"), new SigstoreVerifier(_pki.TrustRoot()), SignerPolicy.R4NCatalog, _clock);

    private static HttpResponseMessage Ok(byte[] body, string etag = "\"e1\"")
    {
        var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(etag);
        return r;
    }

    [Fact]
    public async Task Verified_catalog_is_cached_and_reloaded_offline()
    {
        var env = _pki.Envelope(Samples.Feed(3));
        var s = Service(new ScriptedHandler(_ => Ok(env)));
        var state = await s.RefreshAsync();
        Assert.Equal(CatalogHealth.Current, state.Health);
        Assert.Equal(3, state.Feed!.Sequence);

        var offline = Service(new ScriptedHandler(_ => throw new HttpRequestException("offline", new System.Net.Sockets.SocketException())));
        var cached = offline.LoadCache();
        Assert.Equal(3, cached.Feed!.Sequence);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var after = await offline.RefreshAsync();
        Assert.Equal(CatalogHealth.CheckFailed, after.Health);
        Assert.Equal(3, after.Feed!.Sequence);                   // cached products stay usable
        Assert.Contains("offline", after.LastError);
        Assert.NotNull(after.NextAttemptUtc);
    }

    [Fact]
    public async Task Not_modified_counts_as_a_successful_check()
    {
        var env = _pki.Envelope(Samples.Feed(1));
        var calls = 0;
        var h = new ScriptedHandler(req =>
        {
            calls++;
            return req.Headers.IfNoneMatch.Count > 0 ? new HttpResponseMessage(HttpStatusCode.NotModified) : Ok(env);
        });
        var s = Service(h);
        await s.RefreshAsync();
        _clock.Advance(TimeSpan.FromHours(1));
        var st = await s.RefreshAsync();
        Assert.Equal(2, calls);
        Assert.Equal(CatalogHealth.Current, st.Health);
        Assert.Equal(_clock.GetUtcNow(), st.LastSuccessUtc);
    }

    [Fact]
    public async Task Rate_limit_backs_off_and_manual_refresh_respects_it()
    {
        var calls = 0;
        var h = new ScriptedHandler(_ =>
        {
            calls++;
            var r = new HttpResponseMessage((HttpStatusCode)429);
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(20));
            return r;
        });
        var s = Service(h);
        var st = await s.RefreshAsync();
        Assert.Equal(CatalogHealth.None, st.Health);
        Assert.Equal(_clock.GetUtcNow() + TimeSpan.FromMinutes(20), st.NextAttemptUtc);
        await s.RefreshAsync();                                    // within backoff: no request
        Assert.Equal(1, calls);
        _clock.Advance(TimeSpan.FromMinutes(21));
        await s.RefreshAsync();
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Older_sequence_is_refused()
    {
        var seq = 5;
        var s = Service(new ScriptedHandler(_ => Ok(_pki.Envelope(Samples.Feed(seq)), $"\"{seq}\"")));
        await s.RefreshAsync();
        seq = 4;
        _clock.Advance(TimeSpan.FromMinutes(5));
        var st = await s.RefreshAsync();
        Assert.Equal(5, st.Feed!.Sequence);
        Assert.Contains("older catalog", st.LastError);
    }

    [Fact]
    public async Task Bad_signature_is_never_cached()
    {
        var env = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(_pki.Envelope(Samples.Feed(1)))!;
        var forged = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schema = 1,
            payload = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(Samples.Feed(99), CatalogFeed.Json)),
            sigstoreBundle = env["sigstoreBundle"],
        });
        var s = Service(new ScriptedHandler(_ => Ok(forged)));
        var st = await s.RefreshAsync();
        Assert.Null(st.Feed);
        Assert.Contains("signature rejected", st.LastError);
        Assert.False(File.Exists(Path.Combine(_tmp.Path, "catalog", "catalog.json")));
    }

    [Fact]
    public async Task Tampered_cache_is_rejected_on_load()
    {
        var s = Service(new ScriptedHandler(_ => Ok(_pki.Envelope(Samples.Feed(2)))));
        await s.RefreshAsync();
        var file = Path.Combine(_tmp.Path, "catalog", "catalog.json");
        var text = File.ReadAllText(file);
        var doc = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(text)!;
        var tampered = JsonSerializer.Serialize(new { schema = 1, payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"schema\":1,\"sequence\":2,\"products\":[]}")), sigstoreBundle = doc["sigstoreBundle"] });
        File.WriteAllText(file, tampered);
        var reloaded = Service(new ScriptedHandler(_ => throw new HttpRequestException("offline"))).LoadCache();
        Assert.Null(reloaded.Feed);
    }

    [Fact]
    public async Task Concurrent_refreshes_share_one_request()
    {
        var env = _pki.Envelope(Samples.Feed(1));
        var release = new ManualResetEventSlim();
        var h = new ScriptedHandler(_ => { release.Wait(TimeSpan.FromSeconds(10)); return Ok(env); });
        var s = Service(h);
        var all = Task.WhenAll(Task.Run(() => s.RefreshAsync()), Task.Run(() => s.RefreshAsync()), Task.Run(() => s.RefreshAsync()));
        await Task.Delay(200);
        release.Set();
        await all;
        await s.RefreshAsync();                                   // right after a success: answered from memory
        Assert.Single(h.Requests);
    }

    [Fact]
    public async Task Expired_catalog_is_shown_as_expired()
    {
        var feed = Samples.Feed(1);
        feed.ExpiresUtc = DateTimeOffset.UtcNow.AddDays(-1);
        var st = await Service(new ScriptedHandler(_ => Ok(_pki.Envelope(feed)))).RefreshAsync();
        Assert.Equal(CatalogHealth.Expired, st.Health);
    }

    [Fact]
    public async Task Redirect_to_a_foreign_host_is_refused()
    {
        var h = new ScriptedHandler(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("https://evil.example/catalog.json");
            return r;
        });
        var st = await Service(h).RefreshAsync();
        Assert.Contains("not an allowed", st.LastError);
        Assert.Single(h.Requests);
    }

    public void Dispose() { _pki.Dispose(); _tmp.Dispose(); }
}

public class PackageStoreTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private static readonly byte[] Payload = Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7)).ToArray();

    private static RemoteFile File1 => new()
    {
        Name = "Test-1.0.0-Setup.exe", Url = "https://github.com/R4N-WAV/test/releases/download/v1.0.0/Test-1.0.0-Setup.exe",
        Sha256 = Samples.Sha(Payload), Size = Payload.Length,
    };

    private PackageStore Store(ScriptedHandler h, FakeSystem? sys = null) => new(_tmp.Sub("packages"), new SafeHttp(h), sys ?? new FakeSystem());

    [Fact]
    public async Task Downloads_verifies_and_reuses()
    {
        var h = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Payload) });
        var s = Store(h);
        var reports = new List<TransferProgress>();
        var path = await s.EnsureAsync("r4n.test", "1.0.0", File1, new SyncProgress<TransferProgress>(reports.Add), default);
        Assert.Equal(Payload, File.ReadAllBytes(path));
        Assert.Equal(Payload.Length, reports[^1].Received);
        await s.EnsureAsync("r4n.test", "1.0.0", File1, null, default);
        Assert.Single(h.Requests);                                     // second call used the verified cache
    }

    [Fact]
    public async Task Wrong_bytes_are_deleted_and_reported()
    {
        var wrong = Payload.ToArray(); wrong[100] ^= 1;
        var s = Store(new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(wrong) }));
        var ex = await Assert.ThrowsAsync<InvalidDataException>(() => s.EnsureAsync("r4n.test", "1.0.0", File1, null, default));
        Assert.Contains("does not match the signed catalog", ex.Message);
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(_tmp.Path, "packages", "r4n.test", "1.0.0")), f => !f.EndsWith(".lastused"));
    }

    [Fact]
    public async Task Oversized_download_is_stopped()
    {
        var big = Payload.Concat(new byte[10]).ToArray();
        var s = Store(new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(big)) }));
        await Assert.ThrowsAsync<InvalidDataException>(() => s.EnsureAsync("r4n.test", "1.0.0", File1, null, default));
    }

    [Fact]
    public async Task Interrupted_download_resumes_only_with_a_matching_range()
    {
        var half = Payload.Length / 2;
        var attempt = 0;
        var h = new ScriptedHandler(req =>
        {
            attempt++;
            if (attempt == 1)
            {
                var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new FailingStream(Payload, half)) };
                r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"asset-1\"");
                return r;
            }
            Assert.Equal(half, req.Headers.Range!.Ranges.First().From);
            Assert.Contains("asset-1", string.Join("", req.Headers.GetValues("If-Range")));
            var p = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(Payload[half..]) };
            p.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(half, Payload.Length - 1, Payload.Length);
            return p;
        });
        var s = Store(h);
        await Assert.ThrowsAnyAsync<IOException>(() => s.EnsureAsync("r4n.test", "1.0.0", File1, null, default));
        var path = await s.EnsureAsync("r4n.test", "1.0.0", File1, null, default);
        Assert.Equal(Payload, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Server_that_ignores_the_range_restarts_cleanly()
    {
        var half = Payload.Length / 2;
        var attempt = 0;
        var h = new ScriptedHandler(_ =>
        {
            attempt++;
            var r = new HttpResponseMessage(HttpStatusCode.OK)
            { Content = attempt == 1 ? new StreamContent(new FailingStream(Payload, half)) : new ByteArrayContent(Payload) };
            r.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"asset-1\"");
            return r;
        });
        var s = Store(h);
        await Assert.ThrowsAnyAsync<IOException>(() => s.EnsureAsync("r4n.test", "1.0.0", File1, null, default));
        Assert.Equal(Payload, File.ReadAllBytes(await s.EnsureAsync("r4n.test", "1.0.0", File1, null, default)));
    }

    [Fact]
    public async Task Disk_full_is_reported_before_downloading()
    {
        var h = new ScriptedHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Payload) });
        var ex = await Assert.ThrowsAsync<IOException>(() => Store(h, new FakeSystem { Free = 1000 }).EnsureAsync("r4n.test", "1.0.0", File1, null, default));
        Assert.Contains("Not enough free disk space", ex.Message);
        Assert.Empty(h.Requests);
    }

    [Fact]
    public void Eviction_removes_least_recently_used_but_keeps_protected()
    {
        var root = _tmp.Sub("packages");
        var store = new PackageStore(root, new SafeHttp(new ScriptedHandler(_ => throw new InvalidOperationException())), new FakeSystem());
        string Make(string v, int mb, int ageDays)
        {
            var d = Path.Combine(root, "r4n.test", v);
            Directory.CreateDirectory(d);
            var f = Path.Combine(d, "setup.exe");
            File.WriteAllBytes(f, new byte[mb << 20]);
            File.WriteAllText(Path.Combine(d, ".lastused"), DateTimeOffset.UtcNow.AddDays(-ageDays).ToString("O"));
            return f;
        }
        var oldest = Make("1.0.0", 3, 30);
        var protectedOld = Make("1.1.0", 3, 20);
        var newest = Make("1.2.0", 3, 1);
        store.Evict(7L << 20, new HashSet<string> { Path.GetFullPath(protectedOld) });
        Assert.False(File.Exists(oldest));
        Assert.True(File.Exists(protectedOld));
        Assert.True(File.Exists(newest));
    }

    public void Dispose() => _tmp.Dispose();

    private sealed class SyncProgress<T>(Action<T> a) : IProgress<T> { public void Report(T value) => a(value); }

    /// <summary>Delivers the first <paramref name="cut"/> bytes, then fails like a dropped connection.</summary>
    private sealed class FailingStream(byte[] data, int cut) : Stream
    {
        private int _pos;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= cut) throw new IOException("connection reset");
            var n = Math.Min(count, cut - _pos);
            Array.Copy(data, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
        public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false;
        public override long Length => data.Length; public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
        public override void SetLength(long v) => throw new NotSupportedException();
        public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
    }
}
