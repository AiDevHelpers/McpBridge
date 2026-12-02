using System;
using System.IO;
using AiDevHelpers.Tray;
using Xunit;

namespace AiDevHelpers.Tray.Tests;

public sealed class InstanceVersionsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "adh-instance-versions-" + Guid.NewGuid().ToString("N"));

    public InstanceVersionsTests()
    {
        Directory.CreateDirectory(_folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private void Manifest(string name, string ide, string? version, string updated) =>
        File.WriteAllText(Path.Combine(_folder, name), $$"""
            {
              "pid": 1,
              "pipeName": "x",
              "solutionPath": null,
              "updatedUtc": "{{updated}}",
              "ide": "{{ide}}",
              {{(version is null ? "" : $"\"extensionVersion\": \"{version}\",")}}
              "logRoots": []
            }
            """);

    [Fact]
    public void ForIde_ReturnsTheNewestVersionOfThatIde()
    {
        Manifest("1.json", "VsCode", "0.1.0", "2026-12-01T10:00:00Z");
        Manifest("2.json", "VsCode", "0.2.0", "2026-12-02T10:00:00Z");
        Manifest("3.json", "VisualStudio", "0.1.1081", "2026-12-02T11:00:00Z");

        Assert.Equal("0.2.0", InstanceVersions.ForIde(_folder, "VsCode"));
        Assert.Equal("0.1.1081", InstanceVersions.ForIde(_folder, "VisualStudio"));
    }

    [Fact]
    public void ForIde_SkipsManifestsWithoutAVersion()
    {
        Manifest("1.json", "VsCode", null, "2026-12-02T10:00:00Z");

        Assert.Null(InstanceVersions.ForIde(_folder, "VsCode"));
    }

    [Fact]
    public void ForIde_IsNullWhenTheFolderIsMissing()
    {
        Directory.Delete(_folder, recursive: true);

        Assert.Null(InstanceVersions.ForIde(_folder, "VsCode"));
    }

    [Fact]
    public void ForIde_SplitsVsCodeStableFromInsiders()
    {
        LogManifest("1.json", "0.2.0", "2026-12-02T10:00:00Z", @"C:\Users\me\AppData\Roaming\Code\logs\x\exthost");
        LogManifest("2.json", "0.3.0", "2026-12-02T11:00:00Z", @"C:\Users\me\AppData\Roaming\Code - Insiders\logs\x\exthost");

        Assert.Equal("0.2.0", InstanceVersions.ForIde(_folder, "VsCode", root => root.Contains(@"\Code\", StringComparison.Ordinal)));
        Assert.Equal("0.3.0", InstanceVersions.ForIde(_folder, "VsCode", root => root.Contains("Code - Insiders", StringComparison.Ordinal)));
    }

    private void LogManifest(string name, string version, string updated, string logRoot) =>
        File.WriteAllText(Path.Combine(_folder, name), $$"""
            {
              "pid": 1,
              "pipeName": "x",
              "solutionPath": null,
              "updatedUtc": "{{updated}}",
              "ide": "VsCode",
              "extensionVersion": "{{version}}",
              "logRoots": [{{System.Text.Json.JsonSerializer.Serialize(logRoot)}}]
            }
            """);
}
