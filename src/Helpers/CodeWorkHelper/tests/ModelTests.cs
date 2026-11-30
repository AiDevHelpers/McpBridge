using AiDevHelpers.Helpers.CodeWorkHelper;
using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class ModelTests
{
    [Fact]
    public void PlanStep_Defaults_StatusPendingAndNotesEmpty()
    {
        var step = new PlanStep();

        Assert.Equal(PlanStepStatus.Pending, step.Status);
        Assert.Empty(step.Notes);
        Assert.Equal("", step.Description);
    }

    [Fact]
    public void PatchOperations_WithExpression_CopiesAndChangesOneField()
    {
        var original = new ReplaceOperation
        {
            FilePath = "src/a.cs",
            OldText = "old",
            NewText = "first",
            Occurrence = 1,
        };

        var copy = original with { NewText = "second" };

        Assert.Equal("second", copy.NewText);
        Assert.Equal("old", copy.OldText);
        Assert.Equal("src/a.cs", copy.FilePath);
        Assert.Equal(1, copy.Occurrence);
        Assert.Equal("first", original.NewText);
    }

    [Fact]
    public void SymbolEntry_Defaults_AreEmptyStringsAndUnknownKindIsAvailable()
    {
        var entry = new SymbolEntry();

        Assert.Equal("", entry.Id);
        Assert.Equal("", entry.Name);
        Assert.Equal("", entry.FullName);
        Assert.Equal("", entry.FilePath);
        Assert.Equal(SymbolKind.Class, entry.Kind);
        Assert.Equal(SymbolKind.Unknown, SymbolKind.Unknown);
    }

    [Fact]
    public void IndexStats_ToString_ShowsCountsAndPrunedSuffixOnlyWhenPruned()
    {
        var unpruned = new IndexStats
        {
            FilesIndexed = 2,
            SymbolsIndexed = 5,
            FilesSkipped = 1,
            Elapsed = TimeSpan.FromSeconds(2),
        };

        var pruned = unpruned with { FilesPruned = 3, SymbolsPruned = 7 };

        Assert.Equal("2 files indexed, 5 symbols found, 1 skipped in 2.0s", unpruned.ToString());
        Assert.Equal("2 files indexed, 5 symbols found, 1 skipped in 2.0s, pruned 3 files/7 symbols", pruned.ToString());
    }
}

