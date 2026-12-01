using System.ComponentModel;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

// The Clients tab binds to one observable view model. The tray updates it; the window needs no manual refresh of its own.
public sealed class ClientsViewModelTests
{
    private static ClientRow Row(string id) => new(id, "Claude Code", "12/1/2026 10:40 AM", "Never", "Revoke");

    [Fact]
    public void UpdateChangesTheRowsInPlace()
    {
        var model = new ClientsViewModel();
        var rows = model.Rows;

        model.Update(new[] { Row("a"), Row("b") }, null);
        Assert.Same(rows, model.Rows);
        Assert.Equal(2, rows.Count);

        model.Update(new[] { Row("c") }, null);
        Assert.Same(rows, model.Rows);
        Assert.Single(rows);
        Assert.Equal("c", rows[0].ClientId);
    }

    [Fact]
    public void TheMessageIsObservable()
    {
        var model = new ClientsViewModel();
        var changed = new List<string?>();
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        model.Update(Array.Empty<ClientRow>(), "The MCP server is not running.");

        Assert.Equal("The MCP server is not running.", model.Message);
        Assert.Contains(nameof(ClientsViewModel.Message), changed);
    }
}
