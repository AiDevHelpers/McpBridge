using System.Text;
using AiDevHelpers.Helpers.FileEditHelper;
using Xunit;

namespace AiDevHelpers.Helpers.FileEditHelper.Tests;

/// <summary>Newline-aware matching and writing: an LF in an edit matches CRLF, and the written text takes the matched region's ending.</summary>
public sealed class NewlineMatchingTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nl-" + Guid.NewGuid().ToString("N"));

    public NewlineMatchingTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string Write(string name, string text)
    {
        File.WriteAllBytes(Path.Combine(_root, name), Encoding.UTF8.GetBytes(text));
        return name;
    }

    private string Read(string name) => Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(_root, name)));

    [Fact]
    public async Task An_lf_oldtext_matches_a_crlf_region_and_the_new_text_takes_crlf()
    {
        var f = Write("a.txt", "a\r\nb\r\nc");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "a\nb", "x\ny"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("x\r\ny\r\nc", Read(f));
    }

    [Fact]
    public async Task A_crlf_oldtext_matches_an_lf_region_and_the_new_text_takes_lf()
    {
        var f = Write("b.txt", "a\nb\n");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "a\r\nb", "x"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("x\n", Read(f));
    }

    [Fact]
    public async Task Occurrence_zero_in_a_mixed_file_replaces_each_match_with_its_own_line_ending()
    {
        var f = Write("mixed.txt", "x\r\ny\nx\r\n");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "x", "q"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("q\r\ny\nq\r\n", Read(f));
    }

    [Fact]
    public async Task Occurrence_two_of_a_single_line_match_takes_its_own_line_ending()
    {
        var f = Write("occ2.txt", "x\r\ny\nx\r\n");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "x", "z", Occurrence: 2), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("x\r\ny\nz\r\n", Read(f));
    }

    [Fact]
    public async Task An_oldtext_ending_in_cr_does_not_match_a_crlf_and_the_file_is_unchanged()
    {
        var f = Write("cr-end.txt", "a\r\nb");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "a\r", "z"), _root);

        Assert.False(r.Ok);
        Assert.Equal("a\r\nb", Read(f));
    }

    [Fact]
    public async Task A_bare_cr_oldtext_finds_nothing_in_a_crlf_file()
    {
        var f = Write("bare-cr.txt", "a\r\nb");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "\r", "z"), _root);

        Assert.False(r.Ok);
        Assert.Equal("a\r\nb", Read(f));
    }

    [Fact]
    public async Task Overlapping_matches_do_not_overlap_and_occurrence_three_is_not_found()
    {
        var f = Write("aaaa.txt", "aaaa");

        var second = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "aa", "X", Occurrence: 2), _root);
        Assert.True(second.Ok, second.Error);
        Assert.Equal("aaX", Read(f));

        var g = Write("aaaa2.txt", "aaaa");
        var third = await new FileEditEngine().ApplyAsync(new ReplaceOperation(g, "aa", "X", Occurrence: 3), _root);
        Assert.False(third.Ok);
        Assert.Equal("aaaa", Read(g));
    }

    [Fact]
    public async Task A_multi_line_match_with_mixed_endings_takes_the_majority_of_the_file_and_a_tie_takes_crlf()
    {
        // The file has one CRLF and one LF: a tie, so the new text takes CRLF.
        var f = Write("tie.txt", "a\r\nb\nc");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "a\nb\nc", "1\n2\n3"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("1\r\n2\r\n3", Read(f));
    }

    [Fact]
    public async Task A_file_with_no_line_endings_takes_lf()
    {
        var f = Write("none.txt", "abc");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "abc", "x\ny"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("x\ny", Read(f));
    }

    [Fact]
    public async Task Insert_keeps_the_anchor_bytes_and_the_content_takes_the_anchor_region_ending()
    {
        var f = Write("ins.txt", "a\r\nb\r\n");

        var r = await new FileEditEngine().ApplyAsync(new InsertOperation(f, "a\nb", "ins\n", After: true), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("a\r\nbins\r\n\r\n", Read(f));
    }

    [Fact]
    public async Task Insert_with_no_anchor_and_no_anchor_check_takes_the_file_majority()
    {
        var f = Write("append.txt", "a\r\nb\r\n");

        var r = await new FileEditEngine(requireAnchorMatch: false).ApplyAsync(new InsertOperation(f, "missing", "x\ny"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("a\r\nb\r\nx\r\ny", Read(f));
    }

    [Fact]
    public async Task A_single_literal_delete_matches_crlf_and_removes_its_bytes()
    {
        var f = Write("del.txt", "a\r\nb\r\nc");

        var r = await new FileEditEngine().ApplyAsync(new DeleteOperation(f, "a\nb\n"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("c", Read(f));
    }

    [Fact]
    public async Task A_batch_on_a_file_with_lf_and_crlf_regions_keeps_each_region_ending()
    {
        var f = Write("batch.txt", "a\nb\r\nc\n");
        var batch = new EditBatchOperation(f, new EditOperation[]
        {
            new ReplaceOperation(f, "a", "A\nA2"),
            new ReplaceOperation(f, "c", "C\nC2"),
        });

        var r = await new FileEditEngine().ApplyAsync(batch, _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("A\nA2\nb\r\nC\nC2\n", Read(f));
    }

    [Fact]
    public async Task A_regex_delete_with_dot_star_dollar_removes_the_line_and_keeps_its_crlf()
    {
        var f = Write("rx.txt", "foo bar\r\nkeep\r\n");

        var r = await new FileEditEngine().ApplyAsync(new DeleteOperation(f, "foo.*$", IsRegex: true), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("\r\nkeep\r\n", Read(f));
    }

    [Fact]
    public async Task A_regex_delete_with_dollar_matches_a_crlf_line_end()
    {
        var f = Write("rx2.txt", "ax\r\nb");

        var r = await new FileEditEngine().ApplyAsync(new DeleteOperation(f, "x$", IsRegex: true), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("a\r\nb", Read(f));
    }

    [Fact]
    public async Task Rename_keeps_crlf_bytes()
    {
        var f = Write("ren.txt", "Old\r\nOld");

        var r = await new FileEditEngine().ApplyAsync(new RenameOperation(f, "Old", "New"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("New\r\nNew", Read(f));
    }

    [Fact]
    public async Task The_offset_map_is_right_after_several_crlfs()
    {
        var f = Write("offset.txt", "1\r\n2\r\n3\r\nX");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "X", "Y"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("1\r\n2\r\n3\r\nY", Read(f));
    }

    [Fact]
    public async Task A_surrogate_pair_before_the_match_does_not_move_the_match()
    {
        var f = Write("emoji.txt", "\U0001F600\r\nb");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "b", "c"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("\U0001F600\r\nc", Read(f));
    }

    [Fact]
    public async Task No_trailing_newline_is_preserved()
    {
        var f = Write("tail.txt", "a\r\nb");

        var r = await new FileEditEngine().ApplyAsync(new ReplaceOperation(f, "a", "z"), _root);

        Assert.True(r.Ok, r.Error);
        Assert.Equal("z\r\nb", Read(f));
    }
}
