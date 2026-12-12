using Xunit;

namespace AiDevHelpers.Helpers.CodeIndexHelper.Tests;

public sealed class SemanticTests
{
    private const string Store = """
        namespace Fix.Rings;

        public interface IRingStore { void Save(); }

        public class StoreBase { }

        public class RingStore : StoreBase, IRingStore
        {
            public void Save() { }
        }

        public class Repo<T> : IRepo<T> { }
        """;

    private const string Registration = """
        using Microsoft.Extensions.DependencyInjection;
        namespace Fix.Rings;

        public static class Wiring
        {
            public static void Add(IServiceCollection services)
            {
                services.AddScoped<IRingStore, RingStore>();
                services.AddSingleton<Clock>();
                services.AddTransient(typeof(IFoo), typeof(Foo));
                services.TryAddScoped<IMaker>(sp => new Maker(1));
                services.AddHostedService<Worker>();
            }
        }
        """;

    private const string Tests = """
        namespace Fix.Rings.Tests;

        public class RingStoreTests
        {
            [Fact]
            public void Saves() { var s = new RingStore(); var other = new Unrelated(); }
        }

        public class ClockSpec { }

        public class Plain { public void Run() { var s = new RingStore(); } }
        """;

    [Fact]
    public void BaseListsBecomeBaseEdgesWithSimpleNames()
    {
        var edges = EdgeExtractor.Extract(Store);

        Assert.Contains(edges, e => e.Kind == "base" && e.FromKey == "T:Fix.Rings.RingStore" && e.ToName == "StoreBase");
        Assert.Contains(edges, e => e.Kind == "base" && e.FromKey == "T:Fix.Rings.RingStore" && e.ToName == "IRingStore");
        Assert.Contains(edges, e => e.Kind == "base" && e.FromKey == "T:Fix.Rings.Repo`1" && e.ToName == "IRepo");
    }

    [Fact]
    public void DiRegistrationsLinkServiceToImplementation()
    {
        var di = EdgeExtractor.Extract(Registration).Where(e => e.Kind == "di").Select(e => (e.FromName, e.ToName)).ToHashSet();

        Assert.Contains(("IRingStore", "RingStore"), di);
        Assert.Contains(("Clock", "Clock"), di);
        Assert.Contains(("IFoo", "Foo"), di);
        Assert.Contains(("IMaker", "Maker"), di);
        Assert.Contains(("Worker", "Worker"), di);
    }

    [Fact]
    public void TestClassesLinkToTheirSubjects()
    {
        var tests = EdgeExtractor.Extract(Tests).Where(e => e.Kind == "tests").Select(e => (e.FromKey, e.ToName)).ToHashSet();

        Assert.Contains(("T:Fix.Rings.Tests.RingStoreTests", "RingStore"), tests);
        Assert.Contains(("T:Fix.Rings.Tests.ClockSpec", "Clock"), tests);
        Assert.DoesNotContain(tests, t => t.FromKey == "T:Fix.Rings.Tests.Plain");
    }

    private static (FixtureSolution Fixture, string Sln) Build()
    {
        var fixture = new FixtureSolution();
        fixture.WriteProject("src/App/App.csproj");
        fixture.Write("src/App/Store.cs", Store);
        fixture.Write("src/App/Wiring.cs", Registration);
        fixture.Write("src/App/RingStoreTests.cs", Tests);
        return (fixture, fixture.WriteSln("App.sln", "src/App/App.csproj"));
    }

    [Fact]
    public void FullyIndexedSolutionReportsLayerL2()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        Assert.Equal(IndexLayer.L2, index.Query(sln, "ring", 5).Completeness.Layer);
    }

    [Fact]
    public void ExpansionFollowsDiFromInterfaceToImplementation()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var pack = CodeContextBuilder.Build(index, sln, "IRingStore", 4000);

        var impl = pack.Entries.First(e => e.Name == "RingStore");
        Assert.Contains(impl.Why, w => w.Contains("DI", StringComparison.Ordinal) && w.Contains("IRingStore", StringComparison.Ordinal));
        Assert.Contains(impl.Why, w => w.Contains("implements", StringComparison.Ordinal));
    }

    [Fact]
    public void ExpansionFollowsTestsAndBases()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var pack = CodeContextBuilder.Build(index, sln, "RingStore", 4000);

        Assert.Contains(pack.Entries.First(e => e.Name == "RingStoreTests").Why, w => w.Contains("tests", StringComparison.Ordinal) && w.Contains("RingStore", StringComparison.Ordinal));
        Assert.Contains(pack.Entries.First(e => e.Name == "StoreBase").Why, w => w.Contains("base type", StringComparison.Ordinal));
        // Plain constructs RingStore but is not a test class; it may match on its file name, never through a test link.
        Assert.DoesNotContain(pack.Entries.Where(e => e.Name == "Plain").SelectMany(e => e.Why), w => w.StartsWith("tests ", StringComparison.Ordinal));
    }

    [Fact]
    public void ExpansionFromATestClassReachesItsSubject()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        var pack = CodeContextBuilder.Build(index, sln, "RingStoreTests", 4000);

        Assert.Contains(pack.Entries.First(e => e.Name == "RingStore").Why, w => w.Contains("tested by", StringComparison.Ordinal));
    }

    [Fact]
    public void EdgesFollowTheFileWhenItChanges()
    {
        var (fixture, sln) = Build();
        using var _ = fixture;
        using var index = CodeIndex.Open(fixture.DbPath);
        index.IndexSolution(sln);

        fixture.Write("src/App/Wiring.cs", Registration.Replace("AddScoped<IRingStore, RingStore>", "AddScoped<IRingStore, StoreBase>"));
        index.IndexSolution(sln);
        var pack = CodeContextBuilder.Build(index, sln, "IRingStore", 4000);

        Assert.Contains(pack.Entries.First(e => e.Name == "StoreBase").Why, w => w.Contains("DI", StringComparison.Ordinal));
        Assert.DoesNotContain(pack.Entries.First(e => e.Name == "RingStore").Why, w => w.Contains("DI", StringComparison.Ordinal));
    }
}
