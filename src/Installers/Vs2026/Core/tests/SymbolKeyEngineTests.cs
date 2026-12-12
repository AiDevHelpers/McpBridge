using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace AiDevHelpers.Installers.Vs2026.Core.Tests;

public sealed class SymbolKeyEngineTests
{
    private const string File = @"C:\scratch\keys.cs";

    private const string Code = @"using System;
using System.Collections.Generic;
namespace N
{
    public class C<T>
    {
        public int F;
        public int P { get; set; }
        public C(int a) { }
        public void M(string s, List<int> l) { }
        public event Action E;
        public int this[int i] => i;
        public class Inner { }
    }

    public enum Color { Red, Green }

    public delegate void Done(int code);
}
";

    private static async Task<List<SymbolKeyEntry>> KeysAsync(string code = Code) =>
        (await SymbolKeyEngine.ListAsync(TestSolutions.Single([(File, code)]), File)).ToList();

    [Fact]
    public async Task EveryDeclarationGetsItsCompilerDocumentationCommentId()
    {
        var keys = (await KeysAsync()).Select(k => k.Key).ToHashSet();

        Assert.Contains("T:N.C`1", keys);
        Assert.Contains("F:N.C`1.F", keys);
        Assert.Contains("P:N.C`1.P", keys);
        Assert.Contains("M:N.C`1.#ctor(System.Int32)", keys);
        Assert.Contains("M:N.C`1.M(System.String,System.Collections.Generic.List{System.Int32})", keys);
        Assert.Contains("E:N.C`1.E", keys);
        Assert.Contains("P:N.C`1.Item(System.Int32)", keys);
        Assert.Contains("T:N.C`1.Inner", keys);
        Assert.Contains("T:N.Color", keys);
        Assert.Contains("F:N.Color.Green", keys);
        Assert.Contains("T:N.Done", keys);
    }

    [Fact]
    public async Task NameAndLineMatchWhatTheIndexReadsFromSyntax()
    {
        var entries = await KeysAsync();

        var method = entries.Single(k => k.Key.StartsWith("M:N.C`1.M("));
        Assert.Equal("M", method.Name);
        Assert.Equal(10, method.Line);

        var ctor = entries.Single(k => k.Key.StartsWith("M:N.C`1.#ctor"));
        Assert.Equal("C", ctor.Name);
        Assert.Equal(9, ctor.Line);

        var indexer = entries.Single(k => k.Key.StartsWith("P:N.C`1.Item"));
        Assert.Equal("Item", indexer.Name);
        Assert.Equal(12, indexer.Line);

        Assert.Equal(5, entries.Single(k => k.Key == "T:N.C`1").Line);
    }

    [Fact]
    public async Task AFileTheWorkspaceDoesNotHaveGivesNoEntries()
    {
        var found = await SymbolKeyEngine.ListAsync(TestSolutions.Single([(File, Code)]), @"C:\scratch\other.cs");

        Assert.Empty(found);
    }
}
