using Xunit;

namespace AiDevHelpers.Common.Tests;

public sealed class JsonObjectFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "json-object-file-" + Guid.NewGuid().ToString("N"));

    private string PathFor(string name = "settings.json") => Path.Combine(_folder, name);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void ReadString_MissingFile_ReturnsNull() =>
        Assert.Null(JsonObjectFile.ReadString(PathFor(), "key"));

    [Fact]
    public void ReadString_InvalidJson_ReturnsNull()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(PathFor(), "{ not json");

        Assert.Null(JsonObjectFile.ReadString(PathFor(), "key"));
    }

    [Fact]
    public void ReadString_NonObjectRoot_ReturnsNull()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(PathFor(), "[\"key\"]");

        Assert.Null(JsonObjectFile.ReadString(PathFor(), "key"));
    }

    [Fact]
    public void WriteString_CreatesFolderAndReadsBack()
    {
        JsonObjectFile.WriteString(PathFor(), "visualStudioEdition", "Insiders");

        Assert.Equal("Insiders", JsonObjectFile.ReadString(PathFor(), "visualStudioEdition"));
    }

    [Fact]
    public void WriteString_KeepsOtherKeys()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(PathFor(), "{\"other\":\"kept\"}");

        JsonObjectFile.WriteString(PathFor(), "visualStudioEdition", "Normal");

        Assert.Equal("kept", JsonObjectFile.TryReadObject(PathFor())!["other"]!.GetValue<string>());
        Assert.Equal("Normal", JsonObjectFile.ReadString(PathFor(), "visualStudioEdition"));
    }

    [Fact]
    public void WriteString_NullRemovesKeyAndKeepsOthers()
    {
        JsonObjectFile.WriteString(PathFor(), "visualStudioEdition", "Insiders");
        JsonObjectFile.WriteString(PathFor(), "other", "kept");

        JsonObjectFile.WriteString(PathFor(), "visualStudioEdition", null);

        Assert.Null(JsonObjectFile.ReadString(PathFor(), "visualStudioEdition"));
        Assert.Equal("kept", JsonObjectFile.ReadString(PathFor(), "other"));
    }

    [Fact]
    public void WriteAtomic_ReplacesFileAndLeavesNoTempFile()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(PathFor(), "{\"old\":true}");
        var root = new System.Text.Json.Nodes.JsonObject { ["new"] = "value" };

        JsonObjectFile.WriteAtomic(PathFor(), root);

        Assert.Equal("value", JsonObjectFile.ReadString(PathFor(), "new"));
        Assert.Null(JsonObjectFile.TryReadObject(PathFor())!["old"]);
        Assert.False(File.Exists(PathFor() + ".tmp"));
    }
}
