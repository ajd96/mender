using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;

namespace Mender.Hl7.Analyzers.Tests;

public class Hl7AnalyzerTests
{
    // Minimal stand-ins for the library and logging types, so the tests need no package downloads beyond reference assemblies.
    private const string Stubs = """
        namespace Mender.Hl7.V2
        {
            public readonly struct EditResult { public bool Succeeded => true; }
            public readonly struct Hl7Value { public string Text => ""; public string Raw => ""; }
            public sealed class Hl7Message
            {
                public EditResult Set(string path, string value) => default;
                public Hl7Value Get(string path) => default;
                public string ToEr7String() => "";
                public override string ToString() => "summary";
            }
        }
        namespace Microsoft.Extensions.Logging
        {
            public interface ILogger { }
            public static class LoggerExtensions
            {
                public static void LogInformation(this ILogger logger, string message, params object[] args) { }
            }
        }
        """;

    [Fact]
    public async Task Ignored_EditResult_is_reported()
    {
        const string source = """
            using Mender.Hl7.V2;
            class C
            {
                void M(Hl7Message m)
                {
                    {|#0:m.Set("PID-5.1", "X")|};
                    var ok = m.Set("PID-5.1", "Y");
                }
            }
            """;

        var test = new CSharpAnalyzerTest<Hl7Analyzer, DefaultVerifier>
        {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net60,
        };
        test.TestState.Sources.Add(source);
        test.TestState.Sources.Add(Stubs);
        test.ExpectedDiagnostics.Add(new DiagnosticResult(Hl7Analyzer.EditResultIgnoredId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning).WithLocation(0).WithArguments("Set"));
        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Logging_raw_content_is_reported_but_the_summary_is_not()
    {
        const string source = """
            using Mender.Hl7.V2;
            using Microsoft.Extensions.Logging;
            class C
            {
                void M(ILogger log, Hl7Message m)
                {
                    log.LogInformation("Message {Text}", {|#0:m.ToEr7String()|});
                    log.LogInformation("Name {Name}", {|#1:m.Get("PID-5.1").Text|});
                    log.LogInformation("Received {Summary}", m);
                }
            }
            """;

        var test = new CSharpAnalyzerTest<Hl7Analyzer, DefaultVerifier>
        {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net60,
        };
        test.TestState.Sources.Add(source);
        test.TestState.Sources.Add(Stubs);
        test.ExpectedDiagnostics.Add(new DiagnosticResult(Hl7Analyzer.RawContentLoggedId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning).WithLocation(0).WithArguments("LogInformation"));
        test.ExpectedDiagnostics.Add(new DiagnosticResult(Hl7Analyzer.RawContentLoggedId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning).WithLocation(1).WithArguments("LogInformation"));
        await test.RunAsync(TestContext.Current.CancellationToken);
    }
}
