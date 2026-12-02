using System.Reflection;
using BLML.Phase1Foundation.Parser;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace BLML.Tests;

// Compiles the C# that BuiltInFunctionHandler emits for DateDiff/DateAdd and checks
// the result against VB6's documented behaviour for every interval.
public class BuiltInFunctionDateTests
{
    private static readonly DateTime Mon2024Jan1 = new(2024, 1, 1);

    public static IEnumerable<object[]> DateDiffCases() => new[]
    {
        // DateDiff counts interval boundaries crossed, not elapsed whole intervals.
        new object[] { "yyyy", new DateTime(1999, 12, 31, 23, 59, 0), new DateTime(2000, 1, 1), 1L },
        new object[] { "yyyy", new DateTime(2000, 1, 1), new DateTime(2000, 12, 31), 0L },
        new object[] { "q", new DateTime(2020, 3, 31), new DateTime(2020, 4, 1), 1L },
        new object[] { "q", new DateTime(2020, 1, 1), new DateTime(2020, 12, 31), 3L },
        new object[] { "m", new DateTime(2020, 1, 31), new DateTime(2020, 2, 1), 1L },
        new object[] { "m", new DateTime(2020, 1, 1), new DateTime(2021, 3, 31), 14L },
        new object[] { "y", new DateTime(2020, 1, 1), new DateTime(2020, 12, 31), 365L },
        new object[] { "d", new DateTime(2020, 1, 1, 23, 0, 0), new DateTime(2020, 1, 2, 1, 0, 0), 1L },
        new object[] { "d", new DateTime(2020, 1, 2), new DateTime(2020, 1, 1), -1L },
        new object[] { "w", Mon2024Jan1, new DateTime(2024, 1, 14), 1L },
        new object[] { "w", Mon2024Jan1, new DateTime(2024, 1, 15), 2L },
        new object[] { "ww", new DateTime(2024, 1, 6), new DateTime(2024, 1, 7), 1L },
        new object[] { "ww", new DateTime(2024, 1, 7), new DateTime(2024, 1, 13), 0L },
        new object[] { "h", new DateTime(2020, 1, 1, 10, 59, 0), new DateTime(2020, 1, 1, 11, 0, 0), 1L },
        new object[] { "n", new DateTime(2020, 1, 1, 10, 59, 59), new DateTime(2020, 1, 1, 11, 0, 0), 1L },
        new object[] { "s", new DateTime(2020, 1, 1, 10, 59, 59, 900), new DateTime(2020, 1, 1, 11, 0, 0, 100), 1L },
    };

    [Theory]
    [MemberData(nameof(DateDiffCases))]
    public void DateDiff_GeneratedCode_MatchesVb6(string interval, DateTime date1, DateTime date2, long expected)
    {
        var expression = BuiltInFunctionHandler.GenerateCShrapCall("DateDiff", new[] { $"\"{interval}\"", "d1", "d2" });

        var result = Evaluate(expression, date1, date2, 0);

        Assert.Equal(expected, Convert.ToInt64(result));
    }

    public static IEnumerable<object[]> DateAddCases() => new[]
    {
        new object[] { "yyyy", 1, new DateTime(2020, 2, 29), new DateTime(2021, 2, 28) },
        new object[] { "q", 1, new DateTime(2020, 1, 31), new DateTime(2020, 4, 30) },
        new object[] { "m", -1, new DateTime(2020, 3, 31), new DateTime(2020, 2, 29) },
        new object[] { "y", 10, Mon2024Jan1, new DateTime(2024, 1, 11) },
        new object[] { "d", 10, Mon2024Jan1, new DateTime(2024, 1, 11) },
        new object[] { "w", 3, Mon2024Jan1, new DateTime(2024, 1, 4) },
        new object[] { "ww", 2, Mon2024Jan1, new DateTime(2024, 1, 15) },
        new object[] { "h", 25, Mon2024Jan1, new DateTime(2024, 1, 2, 1, 0, 0) },
        new object[] { "n", 90, Mon2024Jan1, new DateTime(2024, 1, 1, 1, 30, 0) },
        new object[] { "s", 3601, Mon2024Jan1, new DateTime(2024, 1, 1, 1, 0, 1) },
    };

    [Theory]
    [MemberData(nameof(DateAddCases))]
    public void DateAdd_GeneratedCode_MatchesVb6(string interval, int number, DateTime date, DateTime expected)
    {
        var expression = BuiltInFunctionHandler.GenerateCShrapCall("DateAdd", new[] { $"\"{interval}\"", "n", "d1" });

        var result = Evaluate(expression, date, default, number);

        Assert.Equal(expected, (DateTime)result);
    }

    [Theory]
    [InlineData("yyyy")]
    [InlineData("q")]
    [InlineData("m")]
    [InlineData("y")]
    [InlineData("d")]
    [InlineData("w")]
    [InlineData("ww")]
    [InlineData("h")]
    [InlineData("n")]
    [InlineData("s")]
    public void Transpiler_ConvertsEveryDateInterval(string interval)
    {
        var parser = new VB6Parser();
        var code = $@"
Sub Test(a, b)
    Dim x
    x = DateDiff(""{interval}"", a, b)
    b = DateAdd(""{interval}"", 1, a)
End Sub";

        var result = parser.TranspileFile(code);

        Assert.Empty(result.Errors);
        Assert.DoesNotContain("Unsupported", result.CSharpCode);
        Assert.Matches(@"x = \(.+\);", result.CSharpCode);
        Assert.Matches(@"b = \(a\)\.Add\w+\(.+\);", result.CSharpCode);
    }

    private static object Evaluate(string expression, DateTime d1, DateTime d2, int n)
    {
        var source = $@"
using System;
public static class Generated
{{
    public static object Run(DateTime d1, DateTime d2, int n) => {expression};
}}";
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "GeneratedDateCode",
            new[] { CSharpSyntaxTree.ParseText(source) },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, $"Generated code did not compile: {expression}\n" +
            string.Join("\n", emit.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));

        var assembly = Assembly.Load(stream.ToArray());
        return assembly.GetType("Generated")!.GetMethod("Run")!.Invoke(null, new object[] { d1, d2, n })!;
    }
}
