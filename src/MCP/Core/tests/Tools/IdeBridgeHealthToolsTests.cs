using AiDevHelpers.MCP.Core.Tools;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Tools;

public sealed class IdeBridgeHealthToolsTests
{
    private const string Log = """
        <?xml version="1.0" encoding="utf-8"?>
        <activity>
          <entry>
            <record>1</record>
            <time>2026/12/19 11:46:16.906</time>
            <type>Information</type>
            <source>UIDelayNotifications</source>
            <description>UI-delay processor started successfully.</description>
          </entry>
          <entry>
            <record>2</record>
            <time>2026/12/19 11:50:00.000</time>
            <type>Information</type>
            <source>Shell</source>
            <description>Unrelated entry.</description>
          </entry>
          <entry>
            <record>3</record>
            <time>2026/12/19 12:00:00.000</time>
            <type>Warning</type>
            <source>UIDelayNotifications</source>
            <description>A UI delay (Delay ID = 4) has been detected. (Blamed extension="ContosoExt"; Notification shown? Yes.)</description>
          </entry>
        </activity>
        """;

    [Fact]
    public void ParseReturnsOnlyUiDelayEntriesInLogOrder()
    {
        var entries = UiDelayLog.Parse(Log, maxEntries: 20);

        Assert.Equal(2, entries.Count);
        Assert.Equal("2026/12/19 11:46:16.906", entries[0].Time);
        Assert.Contains("Blamed extension=\"ContosoExt\"", entries[1].Description);
        Assert.Equal("Warning", entries[1].Type);
    }

    [Fact]
    public void ParseKeepsTheNewestEntriesWhenCapped()
    {
        var entries = UiDelayLog.Parse(Log, maxEntries: 1);

        Assert.Single(entries);
        Assert.Equal("2026/12/19 12:00:00.000", entries[0].Time);
    }

    [Fact]
    public void ParseOfEmptyLogReturnsNoEntries()
    {
        var entries = UiDelayLog.Parse("<activity />", maxEntries: 20);

        Assert.Empty(entries);
    }

    [Fact]
    public void ParseRejectsMalformedXml()
    {
        Assert.Throws<System.Xml.XmlException>(() => UiDelayLog.Parse("<activity><entry>", maxEntries: 20));
    }
}
