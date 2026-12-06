using AiDevHelpers.ScriptHelper.Core;
using Xunit;

namespace AiDevHelpers.ScriptHelper.Core.Tests;

/// <summary>
/// A worktree of a registered repo is registered by the broker without a prompt, only when the main repo's own admin folder points back
/// at it. Nothing under the worktree is trusted on its own word: a forged .git file, a clone, a submodule and a junction are refused.
/// </summary>
public sealed class WorktreeAdoptionTests : IDisposable
{
    private const string Owner = "S-1-5-21-1-2-3-1001";
    private const string Other = "S-1-5-21-1-2-3-1002";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sh-wt-" + Guid.NewGuid());

    public WorktreeAdoptionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static string Slash(string path) => path.Replace(Path.DirectorySeparatorChar, '/');

    private ProjectRegistry Registry() =>
        new(Path.Combine(_dir, "data", "projects.json"), new FakeElevation(true), new FakeVolumes(), @"C:\Users\tester", currentUserSid: () => Owner);

    private string Main()
    {
        var main = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(Path.Combine(main, ".git", "worktrees"));
        Registry().Register(main);
        return main;
    }

    private string Linked(string main, string name, bool backLink = true, string? gitdirOverride = null)
    {
        var worktree = Path.Combine(_dir, name);
        Directory.CreateDirectory(worktree);
        var admin = Path.Combine(main, ".git", "worktrees", name);
        Directory.CreateDirectory(admin);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + (gitdirOverride ?? Slash(admin)) + "\n");
        if (backLink)
        {
            File.WriteAllText(Path.Combine(admin, "gitdir"), Slash(Path.Combine(worktree, ".git")) + "\n");
        }

        return worktree;
    }

    [Fact]
    public void A_linked_worktree_of_a_registered_repo_is_registered_with_the_same_owner()
    {
        var worktree = Linked(Main(), "wt1");

        var entry = Registry().FindOrAdopt(worktree, Owner);

        Assert.NotNull(entry);
        Assert.Equal(Owner, entry!.OwnerSid);
        Assert.Equal(Path.GetFullPath(worktree).TrimEnd(Path.DirectorySeparatorChar), entry.Root, ignoreCase: true);
        Assert.NotEqual(Registry().Find(Path.Combine(_dir, "repo"))!.Id, entry.Id);
    }

    [Fact]
    public void Adopting_twice_gives_the_same_entry()
    {
        var worktree = Linked(Main(), "wt1");

        var first = Registry().FindOrAdopt(worktree, Owner);
        var second = Registry().FindOrAdopt(worktree, Owner);

        Assert.Equal(first!.Id, second!.Id);
    }

    [Fact]
    public void A_different_requester_does_not_adopt()
    {
        var worktree = Linked(Main(), "wt1");

        Assert.Null(Registry().FindOrAdopt(worktree, Other));
        Assert.Null(Registry().Find(worktree));
    }

    [Fact]
    public void A_worktree_of_an_unregistered_repo_is_refused()
    {
        var main = Path.Combine(_dir, "unreg");
        Directory.CreateDirectory(Path.Combine(main, ".git", "worktrees"));
        var worktree = Linked(main, "wt1");

        Assert.Null(Registry().FindOrAdopt(worktree, Owner));
    }

    [Fact]
    public void A_git_file_without_the_back_link_is_refused()
    {
        var worktree = Linked(Main(), "forged", backLink: false);

        Assert.Null(Registry().FindOrAdopt(worktree, Owner));
    }

    [Fact]
    public void A_back_link_to_another_folder_is_refused()
    {
        var main = Main();
        var worktree = Linked(main, "wt1");
        File.WriteAllText(Path.Combine(main, ".git", "worktrees", "wt1", "gitdir"), Path.Combine(_dir, "elsewhere", ".git") + "\n");

        Assert.Null(Registry().FindOrAdopt(worktree, Owner));
    }

    [Fact]
    public void A_clone_with_its_own_git_folder_is_refused()
    {
        Main();
        var clone = Path.Combine(_dir, "clone");
        Directory.CreateDirectory(Path.Combine(clone, ".git"));

        Assert.Null(Registry().FindOrAdopt(clone, Owner));
    }

    [Fact]
    public void A_submodule_is_refused()
    {
        var main = Main();
        var module = Path.Combine(main, ".git", "modules", "sub");
        Directory.CreateDirectory(module);
        var sub = Path.Combine(_dir, "sub");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, ".git"), "gitdir: " + Slash(module) + "\n");
        File.WriteAllText(Path.Combine(module, "gitdir"), Path.Combine(sub, ".git") + "\n");

        Assert.Null(Registry().FindOrAdopt(sub, Owner));
    }

    [Fact]
    public void A_junction_to_a_worktree_is_refused()
    {
        var worktree = Linked(Main(), "wt1");
        var junction = Path.Combine(_dir, "junction");
        Directory.CreateSymbolicLink(junction, worktree);

        Assert.Null(Registry().FindOrAdopt(junction, Owner));
    }

    [Fact]
    public void A_relative_gitdir_is_resolved_from_the_worktree()
    {
        var main = Main();
        var worktree = Linked(main, "wt1");
        var admin = Path.Combine(main, ".git", "worktrees", "wt1");
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: " + Slash(Path.GetRelativePath(worktree, admin)) + "\n");

        Assert.NotNull(Registry().FindOrAdopt(worktree, Owner));
    }

    [Fact]
    public void An_unelevated_registry_does_not_adopt()
    {
        var worktree = Linked(Main(), "wt1");
        var unelevated = new ProjectRegistry(Path.Combine(_dir, "data", "projects.json"), new FakeElevation(false), new FakeVolumes(), @"C:\Users\tester", currentUserSid: () => Owner);

        Assert.Null(unelevated.FindOrAdopt(worktree, Owner));
    }
}
