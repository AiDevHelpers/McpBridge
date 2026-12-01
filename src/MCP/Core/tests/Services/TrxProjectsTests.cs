using System;
using System.IO;
using AiDevHelpers.MCP.Core.Services;
using Xunit;
public sealed class TrxProjectsTests
{
    private const string Trx = """
        <?xml version="1.0" encoding="utf-8"?>
        <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
          <TestDefinitions>
            <UnitTest name="A1" id="id-a1"><TestMethod className="A.Tests" name="A1" codeBase="C:\src\ProjA\bin\Debug\net8.0\ProjA.dll" /></UnitTest>
            <UnitTest name="A2" id="id-a2"><TestMethod className="A.Tests" name="A2" codeBase="C:\src\ProjA\bin\Debug\net8.0\ProjA.dll" /></UnitTest>
            <UnitTest name="B1" id="id-b1"><TestMethod className="B.Tests" name="B1" codeBase="C:\src\ProjB\bin\Debug\net8.0\ProjB.dll" /></UnitTest>
          </TestDefinitions>
          <Results>
            <UnitTestResult testId="id-a1" testName="A1" outcome="Passed" />
            <UnitTestResult testId="id-a2" testName="A2" outcome="Failed" />
            <UnitTestResult testId="id-b1" testName="B1" outcome="NotExecuted" />
          </Results>
        </TestRun>
        """;

    [Fact]
    public void Outcomes_are_grouped_by_the_test_assembly_each_test_runs_from()
    {
        var path = Path.Combine(Path.GetTempPath(), "trx-projects-" + Guid.NewGuid().ToString("N") + ".trx");
        File.WriteAllText(path, Trx);
        try
        {
            var rows = TrxProjects.From(new[] { path });

            Assert.Equal(2, rows.Count);
            Assert.Equal(new TrxProjectResult("ProjA", 1, 1, 0), rows.Single(r => r.Project == "ProjA"));
            Assert.Equal(new TrxProjectResult("ProjB", 0, 0, 1), rows.Single(r => r.Project == "ProjB"));
        }
        finally
        {
            File.Delete(path);
        }
    }
}


