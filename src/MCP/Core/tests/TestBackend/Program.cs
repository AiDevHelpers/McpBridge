using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

// A stand-in custom backend for the tests: one MCP tool, create_solution, served over stdio.
var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<CreateSolutionTool>();
await builder.Build().RunAsync();

[McpServerToolType]
public sealed class CreateSolutionTool
{
    [McpServerTool(Name = "create_solution"), Description("Writes an empty solution file for the test.")]
    public static string CreateSolution(string root, string name, string? folder, string? template, string? format)
    {
        var ext = string.Equals(format, "sln", StringComparison.OrdinalIgnoreCase) ? "sln" : "slnx";
        var dir = string.IsNullOrEmpty(folder) ? root : Path.Combine(root, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + "." + ext), "<Solution />\n");
        return "created";
    }
}

