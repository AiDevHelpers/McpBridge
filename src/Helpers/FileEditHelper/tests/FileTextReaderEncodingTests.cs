using System.Text;
using AiDevHelpers.Helpers.FileEditHelper;
using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>The encodings and line-ending cases the reader must tell apart: refused, decoded, or ranged.</summary>
public sealed class FileTextReaderEncodingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "fr-enc-" + Guid.NewGuid().ToString("N"));

    public FileTextReaderEncodingTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Write(string name, byte[] bytes)
    {
        File.WriteAllBytes(Path.Combine(_root, name), bytes);
        return name;
    }

    [Fact]
    public void Utf32_be_is_decoded_by_its_mark()
    {
        var name = Write("be32.txt", [0x00, 0x00, 0xFE, 0xFF, .. new UTF32Encoding(true, false).GetBytes("x\ny")]);

        var r = FileTextReader.Read(name, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("utf-32be", r.Encoding);
        Assert.Equal(new[] { "x", "y" }, r.Lines!.Select(l => l.Text));
    }

    [Fact]
    public void Latin1_text_is_refused_because_it_is_not_valid_utf8()
    {
        var name = Write("latin1.txt", [0x63, 0x61, 0x66, 0xE9, 0x0A]);

        var r = FileTextReader.Read(name, _root);

        Assert.False(r.Ok);
    }

    [Fact]
    public void Binary_bytes_are_refused()
    {
        var name = Write("image.bin", [0x89, 0x50, 0x4E, 0x47, 0x00, 0x0D, 0x0A]);

        var r = FileTextReader.Read(name, _root);

        Assert.False(r.Ok);
    }

    [Fact]
    public void A_nul_byte_in_utf8_text_is_refused()
    {
        var name = Write("nul.txt", Encoding.UTF8.GetBytes("a\0b\n"));

        var r = FileTextReader.Read(name, _root);

        Assert.False(r.Ok);
    }

    [Fact]
    public void Crlf_without_a_trailing_newline_counts_its_last_line()
    {
        var name = Write("crlf.txt", Encoding.UTF8.GetBytes("a\r\nb"));

        var r = FileTextReader.Read(name, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("CRLF", r.LineEndings);
        Assert.Equal(2, r.LineCount);
        Assert.Equal(new[] { "a", "b" }, r.Lines!.Select(l => l.Text));
    }

    [Fact]
    public void An_end_line_alone_reads_from_line_one()
    {
        var name = Write("three.txt", Encoding.UTF8.GetBytes("1\n2\n3\n"));

        var r = FileTextReader.Read(name, _root, null, 2);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(new[] { "1", "2" }, r.Lines!.Select(l => l.Text));
        Assert.Equal(3, r.LineCount);
    }
}
