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

    [Fact]
    public async Task Manual_check_reads_the_source_again_right_after_a_success()
    {
        var seq = 1;
        var h = new ScriptedHandler(_ => Ok(_pki.Envelope(Samples.Feed(seq)), $"\"{seq}\""));
        var s = Service(h);
        await s.RefreshAsync();
        seq = 2;
        _clock.Advance(TimeSpan.FromSeconds(1));
        var auto = await s.RefreshAsync();                          // automatic: answered from memory
        Assert.Equal(1, auto.Feed!.Sequence);
        var manual = await s.RefreshAsync(manual: true);            // a click: the source is read again
        Assert.Equal(2, manual.Feed!.Sequence);
        Assert.Equal(CheckResult.Updated, manual.LastOutcome!.Result);
        Assert.Equal(2, h.Requests.Count);
        Assert.True(h.Requests[1].Headers.CacheControl?.NoCache);
        var again = await s.RefreshAsync(manual: true);
        Assert.Equal(CheckResult.Unchanged, again.LastOutcome!.Result);
        Assert.Equal(3, h.Requests.Count);
    }

    [Fact]
    public async Task Manual_check_is_not_held_back_by_the_launchers_own_failure_backoff()
    {
        var offline = true;
        var h = new ScriptedHandler(_ => offline ? throw new HttpRequestException("offline", new System.Net.Sockets.SocketException()) : Ok(_pki.Envelope(Samples.Feed(4))));
        var s = Service(h);
        var st = await s.RefreshAsync();
        Assert.Equal(CheckError.Offline, st.LastOutcome!.Error);
        Assert.NotNull(st.NextAttemptUtc);
        await s.RefreshAsync();                                    // automatic, within backoff: no request
        Assert.Single(h.Requests);
        offline = false;
        st = await s.RefreshAsync(manual: true);
        Assert.Equal(2, h.Requests.Count);
        Assert.Equal(4, st.Feed!.Sequence);
        Assert.Equal(CatalogHealth.Current, st.Health);
    }

    [Fact]
    public async Task Manual_check_respects_a_wait_the_server_imposed_and_says_until_when()
    {
        var h = new ScriptedHandler(_ =>
        {
            var r = new HttpResponseMessage((HttpStatusCode)429);
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(5));
            return r;
        });
        var s = Service(h);
        var st = await s.RefreshAsync(manual: true);
        Assert.Equal(CheckError.RateLimited, st.LastOutcome!.Error);
        st = await s.RefreshAsync(manual: true);
        Assert.Single(h.Requests);
        Assert.Equal(CheckResult.Deferred, st.LastOutcome!.Result);
        Assert.Contains("wait", st.LastOutcome.Message);
    }

    [Fact]
    public async Task A_click_during_a_background_read_queues_one_fresh_read()
    {
        var gate = new ManualResetEventSlim();
        var seq = 1;
        var h = new ScriptedHandler(_ => { if (seq == 1) gate.Wait(TimeSpan.FromSeconds(10)); return Ok(_pki.Envelope(Samples.Feed(seq)), $"\"{seq}\""); });
        var s = Service(h);
        var background = Task.Run(() => s.RefreshAsync());
        while (h.Requests.Count == 0) await Task.Delay(10);
        var click1 = s.RefreshAsync(manual: true);
        var click2 = s.RefreshAsync(manual: true);                 // shares the queued read
        seq = 2;
        gate.Set();
        await background;
        var st = await click1;
        await click2;
        Assert.Equal(2, h.Requests.Count);
        Assert.Equal(2, st.Feed!.Sequence);
    }

    [Theory]
    [InlineData(404, CheckError.NotFound)]
    [InlineData(403, CheckError.Permission)]
    [InlineData(401, CheckError.Permission)]
    [InlineData(500, CheckError.Server)]
    public async Task Failures_are_told_apart(int status, CheckError expected)
    {
        var st = await Service(new ScriptedHandler(_ => new HttpResponseMessage((HttpStatusCode)status))).RefreshAsync(manual: true);
        Assert.Equal(CheckResult.Failed, st.LastOutcome!.Result);
        Assert.Equal(expected, st.LastOutcome.Error);
    }

    [Fact]
    public async Task Github_rate_limit_403_is_a_rate_limit_not_a_permission_problem()
    {
        var h = new ScriptedHandler(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Forbidden);
            r.Headers.TryAddWithoutValidation("x-ratelimit-remaining", "0");
            r.Headers.TryAddWithoutValidation("x-ratelimit-reset", DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds().ToString());
            return r;
        });
        var st = await Service(h).RefreshAsync(manual: true);
        Assert.Equal(CheckError.RateLimited, st.LastOutcome!.Error);
    }

    [Fact]
    public async Task Malformed_catalog_keeps_the_last_good_one()
    {
        var good = true;
        var s = Service(new ScriptedHandler(_ => good ? Ok(_pki.Envelope(Samples.Feed(3))) : Ok(Encoding.UTF8.GetBytes("{not json"))));
        await s.RefreshAsync();
        good = false;
        var st = await s.RefreshAsync(manual: true);
        Assert.Equal(3, st.Feed!.Sequence);
        Assert.Equal(CheckError.Invalid, st.LastOutcome!.Error);
        Assert.Equal(CatalogHealth.CheckFailed, st.Health);
    }

    /// <summary>Data Pack §4 incident replay at the service boundary: a warmed cache with Cry 1.0.0 and 1.1.0 (beta),
    /// Cry 1.5.0 installed, 1.6.0 published (flagged pre-release) with a changed payload; one click, before any
    /// interval has passed, must make Update actionable.</summary>
    [Fact]
    public async Task Incident_replay_one_click_discovers_cry_160()
    {
        CatalogProduct Cry(params CatalogRelease[] r) => Samples.Product("r4n.cry", r);
        var feed = Samples.Feed(1, Cry(Samples.Release("1.0.0"), Samples.Release("1.1.0", channel: "beta")));
        var h = new ScriptedHandler(req => req.Headers.IfNoneMatch.Count > 0 && feed.Sequence == 1 ? new HttpResponseMessage(HttpStatusCode.NotModified) : Ok(_pki.Envelope(feed), $"\"{feed.Sequence}\""));
        var s = Service(h);
        await s.RefreshAsync();                                     // warm
        var installed = new R4N.Launcher.Core.Install.Detection("r4n.cry",
            new R4N.Launcher.Core.Platform.UninstallEntry("{11111111-2222-3333-4444-555555555555}_is1", "HKLM", "Cry", "1.5.0", @"C:\VST3\", "u.exe", null, "R4N"),
            R4N.Launcher.Core.Versioning.SemVersion.Parse("1.5.0"), R4N.Launcher.Core.Install.VersionEvidence.InstallerRecord, null, @"C:\VST3\Test.vst3", [], []);
        var launcher = R4N.Launcher.Core.Versioning.SemVersion.Parse("1.2.0");
        var before = ReleaseResolver.Resolve(s.Current.Feed!.Products[0], installed, launcher, 26100);
        Assert.Equal(ResolutionState.InstalledNewer, before.State);

        feed = Samples.Feed(2, Cry(Samples.Release("1.0.0"), Samples.Release("1.1.0", channel: "beta"), Samples.Release("1.6.0", channel: "beta")));
        _clock.Advance(TimeSpan.FromSeconds(2));                   // well inside every interval
        var st = await s.RefreshAsync(manual: true);
        Assert.Equal(CheckResult.Updated, st.LastOutcome!.Result);
        var after = ReleaseResolver.Resolve(st.Feed!.Products[0], installed, launcher, 26100);
        Assert.Equal("Installed 1.5.0", after.InstalledText);
        Assert.Equal("Latest 1.6.0", after.LatestText);
        Assert.True(after.CanUpdate);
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
