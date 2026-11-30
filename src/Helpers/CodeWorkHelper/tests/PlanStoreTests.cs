using Xunit;

namespace AiDevHelpers.Helpers.CodeWorkHelper.Tests;

public sealed class PlanStoreTests
{
    [Fact]
    public void Save_Get_RoundTrips()
    {
        PlanStore store = new();
        CodePlan plan = new() { PlanId = "p1", SessionId = "s1", Summary = "x" };

        store.Save(plan);

        Assert.Equal(plan, store.Get("p1"));
        Assert.Null(store.Get("missing"));
    }

    [Fact]
    public void GetAll_FiltersBySession_NewestFirst()
    {
        PlanStore store = new();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        store.Save(new CodePlan { PlanId = "old", SessionId = "s1", CreatedAt = now.AddMinutes(-5) });
        store.Save(new CodePlan { PlanId = "new", SessionId = "s1", CreatedAt = now });
        store.Save(new CodePlan { PlanId = "other", SessionId = "s2", CreatedAt = now.AddMinutes(1) });

        IReadOnlyList<CodePlan> s1 = store.GetAll("s1");

        Assert.Equal(["new", "old"], s1.Select(p => p.PlanId).ToArray());
        Assert.Equal(3, store.GetAll().Count);
    }

    [Fact]
    public void TryUpdate_UnknownId_ReturnsFalse()
    {
        PlanStore store = new();

        bool updated = store.TryUpdate("missing", new CodePlan { PlanId = "missing" });

        Assert.False(updated);
        Assert.Null(store.Get("missing"));
    }
}
