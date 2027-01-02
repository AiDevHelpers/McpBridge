using System.Security.Cryptography;
using System.Text;
using AiDevHelpers.Helpers.FileEditHelper;
using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

public sealed class FileTextReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fr-" + Guid.NewGuid().ToString("N"));

    public FileTextReaderTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Write(string name, byte[] bytes)
    {
        File.WriteAllBytes(Path.Combine(_root, name), bytes);
        return name;
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Whole_file_reports_sha256_of_raw_bytes_and_line_count()
    {
        var bytes = Utf8("one\r\ntwo\r\n");
        var name = Write("a.txt", bytes);

        var r = FileTextReader.Read(name, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), r.Sha256);
        Assert.Equal(2, r.LineCount);
        Assert.Equal("CRLF", r.LineEndings);
        Assert.Equal("utf-8", r.Encoding);
        Assert.Null(r.StartLine);
        Assert.Equal(new[] { "one", "two" }, r.Lines!.Select(l => l.Text));
    }

    [Fact]
    public void Utf8_bom_is_detected_and_not_part_of_the_first_line()
    {
        var name = Write("b.txt", [0xEF, 0xBB, 0xBF, .. Utf8("alpha\nbeta")]);

        var r = FileTextReader.Read(name, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("utf-8-bom", r.Encoding);
        Assert.Equal(2, r.LineCount);
        Assert.Equal("alpha", r.Lines![0].Text);
    }

    [Fact]
    public void Utf16_le_and_be_are_decoded_by_their_marks()
    {
        var le = Write("le.txt", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("x\ny")]);
        var be = Write("be.txt", [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("x\ny")]);

        var a = FileTextReader.Read(le, _root);
        var b = FileTextReader.Read(be, _root);

        Assert.Equal("utf-16le", a.Encoding);
        Assert.Equal("utf-16be", b.Encoding);
        Assert.Equal(new[] { "x", "y" }, a.Lines!.Select(l => l.Text));
        Assert.Equal(new[] { "x", "y" }, b.Lines!.Select(l => l.Text));
    }

    [Fact]
    public void Utf32_le_is_checked_before_utf16_le()
    {
        var name = Write("u32.txt", [0xFF, 0xFE, 0x00, 0x00, .. new UTF32Encoding(false, false).GetBytes("ok")]);

        var r = FileTextReader.Read(name, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("utf-32le", r.Encoding);
        Assert.Equal("ok", r.Lines![0].Text);
    }

    [Fact]
    public void Bomless_utf16_is_refused_even_when_ascii_only()
    {
        var name = Write("nul.txt", Encoding.Unicode.GetBytes("hello"));

        var r = FileTextReader.Read(name, _root);

        Assert.False(r.Ok);
        Assert.Null(r.Lines);
    }

    [Fact]
    public void Invalid_utf8_is_refused()
    {
        var name = Write("latin1.txt", [0x63, 0x61, 0x66, 0xE9]);

        Assert.False(FileTextReader.Read(name, _root).Ok);
    }

    [Fact]
    public void A_lone_carriage_return_is_refused()
    {
        var name = Write("cr.txt", Utf8("a\rb\r\nc"));

        var r = FileTextReader.Read(name, _root);

        Assert.False(r.Ok);
    }

    [Fact]
    public void Mixed_endings_are_reported_as_mixed()
    {
        var name = Write("mix.txt", Utf8("a\r\nb\nc"));

        Assert.Equal("mixed", FileTextReader.Read(name, _root).LineEndings);
    }

    [Fact]
    public void Empty_file_has_zero_lines_and_no_endings()
    {
        var name = Write("empty.txt", []);

        var r = FileTextReader.Read(name, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(0, r.LineCount);
        Assert.Equal("none", r.LineEndings);
        Assert.Empty(r.Lines!);
    }

    [Fact]
    public void A_file_holding_only_a_newline_has_one_empty_line()
    {
        var name = Write("nl.txt", Utf8("\n"));

        var r = FileTextReader.Read(name, _root);

        Assert.Equal(1, r.LineCount);
        Assert.Equal("", r.Lines![0].Text);
    }

    [Fact]
    public void Range_returns_the_lines_asked_for_and_whole_file_hash_and_count()
    {
        var bytes = Utf8("1\n2\n3\n4\n");
        var name = Write("r.txt", bytes);

        var r = FileTextReader.Read(name, _root, 2, 3);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(new[] { 2, 3 }, r.Lines!.Select(l => l.N));
        Assert.Equal(4, r.LineCount);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), r.Sha256);
        Assert.Equal(2, r.StartLine);
        Assert.Equal(3, r.EndLine);
    }

    [Fact]
    public void Range_end_past_eof_clamps_and_only_start_reads_to_eof()
    {
        var name = Write("c.txt", Utf8("1\n2\n3"));

        var clamped = FileTextReader.Read(name, _root, 2, 99);
        var toEof = FileTextReader.Read(name, _root, 2, null);

        Assert.Equal(new[] { 2, 3 }, clamped.Lines!.Select(l => l.N));
        Assert.Equal(new[] { 2, 3 }, toEof.Lines!.Select(l => l.N));
    }

    [Fact]
    public void Range_errors_for_start_zero_start_past_eof_and_end_before_start()
    {
        var name = Write("d.txt", Utf8("1\n2"));

        Assert.False(FileTextReader.Read(name, _root, 0, null).Ok);
        Assert.False(FileTextReader.Read(name, _root, 3, null).Ok);
        Assert.False(FileTextReader.Read(name, _root, 2, 1).Ok);
    }

    [Fact]
    public async Task file_edit_refuses_utf32_and_lone_cr_and_changes_nothing()
    {
        var utf32 = Write("e32.txt", [0xFF, 0xFE, 0x00, 0x00, .. new UTF32Encoding(false, false).GetBytes("one")]);
        var loneCr = Write("ecr.txt", Utf8("one\rtwo"));
        var svc = new FileEditService(new FileEditEngine());
        var before32 = File.ReadAllBytes(Path.Combine(_root, utf32));
        var beforeCr = File.ReadAllBytes(Path.Combine(_root, loneCr));

        var a = await svc.ExecuteAsync(new FileEditRequest("apply", FilePath: utf32, OldText: "one", NewText: "1"), _root);
        var b = await svc.ExecuteAsync(new FileEditRequest("apply", FilePath: loneCr, OldText: "one", NewText: "1"), _root);

        Assert.False(a.Ok);
        Assert.False(b.Ok);
        Assert.Equal(before32, File.ReadAllBytes(Path.Combine(_root, utf32)));
        Assert.Equal(beforeCr, File.ReadAllBytes(Path.Combine(_root, loneCr)));
    }

    [Fact]
    public void Missing_file_and_directory_are_errors()
    {
        Directory.CreateDirectory(Path.Combine(_root, "folder"));

        Assert.False(FileTextReader.Read("nope.txt", _root).Ok);
        Assert.False(FileTextReader.Read("folder", _root).Ok);
    }

    [Fact]
    public void A_path_outside_the_root_is_refused()
    {
        var outside = Path.Combine(Path.GetTempPath(), "fr-outside-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(outside, "secret");
        try
        {
            var r = FileTextReader.Read(outside, _root);

            Assert.False(r.Ok);
            Assert.Null(r.Lines);
        }
        finally
        {
            File.Delete(outside);
        }
    }
}
