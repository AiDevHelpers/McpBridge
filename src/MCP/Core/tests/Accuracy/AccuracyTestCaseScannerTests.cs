using AiDevHelpers.MCP.Core.Accuracy;
using Xunit;

namespace AiDevHelpers.MCP.Core.Tests.Accuracy;

public sealed class AccuracyTestCaseScannerTests
{
    [Fact]
    public void Csharp_method_with_body_yields_completion_review_and_docstring_cases()
    {
        const string source = """
            namespace Demo;

            public sealed class Calc
            {
                public int Add(int a, int b)
                {
                    int total = a + b;
                    return total;
                }
            }
            """;

        var cases = WorkspaceTestCaseScanner.ExtractCases("src/Calc.cs", source);

        Assert.Contains(cases, c => c.Category == "completion" && c.Language == "cs" && c.SourceFile == "src/Calc.cs");
        Assert.Contains(cases, c => c.Category == "review");
        Assert.Contains(cases, c => c.Category == "docstring");
    }

    [Fact]
    public void Csharp_void_method_yields_no_docstring_case()
    {
        const string source = """
            public sealed class Log
            {
                public void Write(string message)
                {
                    System.Console.WriteLine(message);
                    System.Console.Out.Flush();
                }
            }
            """;

        var cases = WorkspaceTestCaseScanner.ExtractCases("Log.cs", source);

        Assert.DoesNotContain(cases, c => c.Category == "docstring");
    }

    [Fact]
    public void Short_method_body_is_skipped()
    {
        const string source = """
            public sealed class Tiny
            {
                public int One() { return 1; }
            }
            """;

        Assert.Empty(WorkspaceTestCaseScanner.ExtractCases("Tiny.cs", source));
    }

    [Fact]
    public void Typescript_function_yields_completion_and_review_cases()
    {
        const string source = """
            export function sumValues(items: number[]): number {
                let total = 0;
                for (const item of items) {
                    total += item;
                }
                return total;
            }
            """;

        var cases = WorkspaceTestCaseScanner.ExtractCases("src/sum.ts", source);

        Assert.Contains(cases, c => c.Category == "completion" && c.Language == "ts");
        Assert.Contains(cases, c => c.Category == "review" && c.Language == "ts");
        Assert.DoesNotContain(cases, c => c.Category == "docstring");
    }

    [Fact]
    public void Unsupported_extension_yields_no_cases()
    {
        Assert.Empty(WorkspaceTestCaseScanner.ExtractCases("notes.md", "# heading"));
    }
}
