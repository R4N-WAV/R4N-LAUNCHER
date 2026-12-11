using R4N.Launcher.Core.Prompts;

namespace R4N.Launcher.Tests;

/// <summary>Send to phone / Receive from phone: the link format shared with web/app.js.</summary>
public class PromptTransferTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private PromptStore Open(string name) => new(Path.Combine(_tmp.Path, name + ".db"));

    // made by the phone page's Send to desktop (deflate-raw and the uncompressed fallback), byte for byte
    private const string FromPhone = "zbc8xSgQxGAXgq4RXJ5Jk1sXJAawsx0bHIpn84wZ2kiEbRVkWvIBWdhY21mNj71UGT-ARZAsRUXjle_C-LfqUB1tgkBdRjDkNY9mA45ryJqQIozjoZky5kD8tHQy01EuhtFCqUdLIfQ6klGfg-J6b8y2Ch8GyV512NQnltRWLrnKipqNeSKuc7iq_oMMeHCWUNcHgOKeBlRWxcZUisY-7RzZPL_M0zdP7PL3Nr_fs8_nhCRwu-VsYnIRILEVqY1sa6xz5NpZswzrES8ZYG_enQozkYUq-Io4uk_1LkY2sf1PIh__EsjbVT213sfsC";
    private const string FromPhonePlain = "jeyJmb3JtYXQiOiJyNG4tcHJvbXB0cyIsInZlcnNpb24iOjEsImV4cG9ydGVkVXRjIjoiMjAyNi0xMi0xMVQxMDowMDowMC4wMDBaIiwicHJvbXB0cyI6W3siaWQiOiI2ZjFjMmI5ZS0xZDJhLTRjM2ItOWU4Zi0wYTFiMmMzZDRlNWYiLCJ0aXRsZSI6IkZyb20gdGhlIHBob25lIOKAlCDgrqTgrq7grr_grrTgr40g8J-OmyIsImJvZHkiOiJMaW5lIG9uZVxuXHRUYWJiZWRcbnRyYWlsaW5nICAgXG4iLCJwaW5uZWQiOnRydWUsImNyZWF0ZWRVdGMiOiIyMDI2LTEyLTEwVDA5OjAwOjAwLjAwMFoiLCJlZGl0ZWRVdGMiOiIyMDI2LTEyLTExVDA5OjMwOjAwLjAwMFoifV19";
    private const string Tricky = "Line one\r\n\tindented\n```\nvar x = \"ü € 🎹\";\n```\ntrailing   \n\n  ";

    [Fact]
    public void A_link_carries_the_whole_library_exactly()
    {
        using var pc = Open("pc");
        var a = pc.Create("தமிழ் title — 🎛", Tricky, pinned: true);
        pc.Create("Second", "two");
        var link = PromptTransfer.MakeLink(pc);
        Assert.StartsWith("https://r4n-wav.github.io/R4N-LAUNCHER/#/receive/z", link);
        Assert.Matches("^z[A-Za-z0-9_-]+$", link[(link.IndexOf(PromptTransfer.Marker, StringComparison.Ordinal) + PromptTransfer.Marker.Length)..]);   // nothing a URL would escape

        using var other = Open("other");
        Assert.Equal(new ImportReport(2, 0, 0, 0), other.Import(PromptTransfer.ReadLink(link)));
        var got = other.Get(a.Id)!;
        Assert.Equal(Tricky, got.Body);
        Assert.True(got.Pinned);
        Assert.Equal(new ImportReport(0, 2, 0, 0), other.Import(PromptTransfer.ReadLink(link)));   // again: nothing doubles
    }

    [Theory]
    [InlineData(FromPhone)]
    [InlineData(FromPhonePlain)]
    public void Links_from_the_phone_import(string payload)
    {
        using var s = Open("pc");
        foreach (var pasted in new[] { PromptTransfer.PhonePage + PromptTransfer.Marker + payload, payload, "  " + PromptTransfer.PhonePage + PromptTransfer.Marker + payload[..40] + "\n  " + payload[40..] + "\n" })
        {
            using var fresh = Open(Guid.NewGuid().ToString("N"));
            Assert.Equal(new ImportReport(1, 0, 0, 0), fresh.Import(PromptTransfer.ReadLink(pasted)));
            var p = fresh.Get(Guid.Parse("6f1c2b9e-1d2a-4c3b-9e8f-0a1b2c3d4e5f"))!;
            Assert.Equal("From the phone — தமிழ் 🎛", p.Title);
            Assert.Equal("Line one\n\tTabbed\ntrailing   \n", p.Body);
            Assert.True(p.Pinned);
        }
    }

    [Fact]
    public void A_pasted_export_file_also_imports()
    {
        using var pc = Open("pc");
        pc.Create("t", "b");
        using var ms = new MemoryStream();
        pc.Export(ms);
        using var other = Open("other");
        Assert.Equal(1, other.Import(PromptTransfer.ReadLink(System.Text.Encoding.UTF8.GetString(ms.ToArray()))).Added);
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://r4n-wav.github.io/R4N-LAUNCHER/")]
    [InlineData("https://r4n-wav.github.io/R4N-LAUNCHER/#/receive/x123")]
    [InlineData("https://r4n-wav.github.io/R4N-LAUNCHER/#/receive/z!!!")]
    [InlineData("https://r4n-wav.github.io/R4N-LAUNCHER/#/receive/zq83KS0lNAQA")]
    public void Broken_links_say_why_and_import_nothing(string text)
    {
        using var s = Open("pc");
        Assert.Throws<InvalidDataException>(() => s.Import(PromptTransfer.ReadLink(text)));
        Assert.Equal(0, s.Count());
    }

    [Fact]
    public void Truncated_link_is_refused()
    {
        using var s = Open("pc");
        Assert.Throws<InvalidDataException>(() => s.Import(PromptTransfer.ReadLink(FromPhone[..(FromPhone.Length / 2)])));
        Assert.Equal(0, s.Count());
    }

    [Fact]
    public void Qr_code_only_when_the_link_fits_one()
    {
        var png = PromptTransfer.QrPng(PromptTransfer.PhonePage + PromptTransfer.Marker + FromPhone);
        Assert.NotNull(png);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png![..4]);
        Assert.Null(PromptTransfer.QrPng(PromptTransfer.PhonePage + new string('a', PromptTransfer.QrMaxBytes)));
    }

    public void Dispose() => _tmp.Dispose();
}
