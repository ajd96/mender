using static Mender.Hl7.V2.Transform.Tests.TestSupport;

namespace Mender.Hl7.V2.Transform.Tests;

/// <summary>Schema checks made by <see cref="TransformCompiler"/>.</summary>
public class CompilerTests
{
    private readonly TransformCompiler _compiler = new();

    [Fact]
    public void Sample_transform_compiles()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "samples", "lab-in-normalise.json"));
        var result = SampleCompiler().Compile(json);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        Assert.Equal("lab-in-normalise", result.Value.Name);
    }

    [Fact]
    public void Utf8_and_string_inputs_compile_the_same()
    {
        var json = Definition("""{"set":{"path":"MSH-5","value":"EPR"}}""");
        Assert.True(_compiler.Compile(json).IsSuccess);
        Assert.True(_compiler.Compile(System.Text.Encoding.UTF8.GetBytes(json)).IsSuccess);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_accepted()
    {
        var json = """
            {
              // normalise the receiver
              "transform": "t",
              "steps": [ { "set": { "path": "MSH-5", "value": "EPR", }, }, ],
            }
            """;
        Assert.True(_compiler.Compile(json).IsSuccess);
    }

    [Theory]
    [InlineData("not json", TransformDiagnosticCodes.InvalidJson)]
    [InlineData("[]", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"steps":[]}""", TransformDiagnosticCodes.MissingProperty)]
    [InlineData("""{"transform":"t"}""", TransformDiagnosticCodes.MissingProperty)]
    [InlineData("""{"transform":"bad name!","steps":[]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[],"extra":1}""", TransformDiagnosticCodes.UnknownProperty)]
    [InlineData("""{"transform":"t","steps":{}}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","policy":"loose","steps":[]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","budget":{"maxOperations":0},"steps":[]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","budget":5,"steps":[]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","appliesTo":{"versions":"2.5"},"steps":[]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","appliesTo":{"versions":[""]},"steps":[]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","appliesTo":{"events":[]},"steps":[]}""", TransformDiagnosticCodes.UnknownProperty)]
    [InlineData("""{"transform":"t","appliesTo":[],"steps":[]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":["set"]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5","value":"A"},"clear":{"path":"MSH-6"}}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"script":{"code":"x"}}]}""", TransformDiagnosticCodes.UnknownStep)]
    [InlineData("""{"transform":"t","steps":[{"set":"MSH-5"}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5"}}]}""", TransformDiagnosticCodes.MissingProperty)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5","value":1}}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5","value":"A","raw":"yes"}}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5","value":"A","pth":"x"}}]}""", TransformDiagnosticCodes.UnknownProperty)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"nonsense","value":"A"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-2","value":"A"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"PATIENT_RESULT[1]/OBX-5","value":"A"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"clear":{"path":"PID-3[+]"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"copy":{"from":"PID-3[+]","to":"PID-2"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5","value":"A","when":"MSH-5 =="}}]}""", TransformDiagnosticCodes.InvalidPredicate)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5","value":"A","when":"MSH-5 matches '(?<=a)b'"}}]}""", TransformDiagnosticCodes.InvalidRegex)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5","value":"A","when":"bad == 'x'"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"add":{"segment":"MSH"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"add":{"segment":"ZPI","after":"PID","before":"PV1"}}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"add":{"segment":"ZPI","fields":{"1":1}}}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"add":{"segment":"ZPI","fields":{"x":"A"}}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"add":{"segment":"ZPI","fields":[]}}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"remove":{"segment":"MSH"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"remove":{"segment":"OBX[0]"}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"moveSegment":{"segment":"ZPI"}}]}""", TransformDiagnosticCodes.MissingProperty)]
    [InlineData("""{"transform":"t","steps":[{"forEach":{"steps":[]}}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"forEach":{"segment":"OBX","path":"PID-3[*]","steps":[]}}]}""", TransformDiagnosticCodes.InvalidPropertyValue)]
    [InlineData("""{"transform":"t","steps":[{"forEach":{"path":"PID-3","steps":[]}}]}""", TransformDiagnosticCodes.InvalidPath)]
    [InlineData("""{"transform":"t","steps":[{"forEach":{"segment":"OBX"}}]}""", TransformDiagnosticCodes.MissingProperty)]
    [InlineData("""{"transform":"t","steps":[{"custom":{"name":"nope"}}]}""", TransformDiagnosticCodes.UnknownCustomStep)]
    [InlineData("""{"transform":"t","steps":[{"map":{"path":"PID-3.4","table":"x"}}]}""", TransformDiagnosticCodes.UnknownValueMap)]
    [InlineData("""{"transform":"t","steps":[{"map":{"path":"PID-3.4"}}]}""", TransformDiagnosticCodes.MissingProperty)]
    [InlineData("""{"transform":"t","steps":[{"replace":{"path":"OBX-5","pattern":"x"}}]}""", TransformDiagnosticCodes.MissingProperty)]
    [InlineData("""{"transform":"t","steps":[{"replace":{"path":"OBX-5","pattern":"(?=x)","with":""}}]}""", TransformDiagnosticCodes.InvalidRegex)]
    [InlineData("""{"transform":"t","steps":[{"replace":{"path":"OBX-5","pattern":"(x","with":""}}]}""", TransformDiagnosticCodes.InvalidRegex)]
    [InlineData("""{"transform":"t","steps":[{"replace":{"path":"OBX-5","pattern":"(.{1,999}){4}","with":""}}]}""", TransformDiagnosticCodes.InvalidRegex)]
    [InlineData("""{"transform":"t","steps":[{"set":{"path":"MSH-5","value":"A","when":"MSH-5 matches '(.{1,99}){10}'"}}]}""", TransformDiagnosticCodes.InvalidRegex)]
    [InlineData("""{"transform":"t","steps":[{"replace":{"path":"OBX-5","pattern":"x","with":"","flags":"i"}}]}""", TransformDiagnosticCodes.UnknownProperty)]
    [InlineData("""{"transform":"t","steps":[{"replace":{"path":"OBX[+]-5","pattern":"x","with":""}}]}""", TransformDiagnosticCodes.InvalidPath)]
    public void Invalid_definitions_are_rejected_with_a_stable_code(string json, string code)
    {
        var result = _compiler.Compile(json);
        Assert.False(result.IsSuccess);
        Assert.Contains(code, Codes(result));
    }

    [Theory]
    [InlineData("(.{1,999}){4}")]
    [InlineData("(.{1,250}){4}")]
    [InlineData("(.{1,99}){10}")]
    [InlineData("(a.{1,999}){4}")]
    [InlineData("(.*){1000}")]
    [InlineData("(.{1,999})*")]
    [InlineData("((.{1,10}){10}){10}")]
    [InlineData("(?:x|(.{1,50}){7})")]
    [InlineData("(?<n>[ab]{1,40}){8}?")]
    public void Nested_repetition_that_multiplies_too_far_is_refused(string pattern) =>
        Assert.True(Mender.Hl7.V2.Transform.Internal.RegexFactory.IsTooRepetitive(pattern));

    [Theory]
    [InlineData("[a-z]{1000}")]
    [InlineData(".{1,2000}")]
    [InlineData("(ab|cd){1000}")]
    [InlineData("(.{1,20}){5}")]
    [InlineData("(.*){100}")]
    [InlineData(@"(\d{1,3}\.){3}\d{1,3}")]
    [InlineData(@"\p{L}{500}(x)")]
    [InlineData("[{(]{1,999}x{2}")]
    [InlineData(@"[a-z-[aeiou]]{900}")]
    [InlineData("(?#{9}(){9})a{999}")]
    [InlineData("a{,5}(b{3,}){3}")]
    public void Single_or_small_repetition_is_allowed(string pattern) =>
        Assert.False(Mender.Hl7.V2.Transform.Internal.RegexFactory.IsTooRepetitive(pattern));

    [Fact]
    public void Every_error_is_reported_not_just_the_first()
    {
        var result = _compiler.Compile(Definition("""
            {"set":{"path":"bad","value":"A"}},
            {"clear":{"path":"also bad"}},
            {"script":{}}
            """));
        Assert.Equal(3, result.Diagnostics.Count);
        Assert.Equal(["steps[0].set.path", "steps[1].clear.path", "steps[2]"], result.Diagnostics.Select(d => d.Location));
    }

    [Fact]
    public void Diagnostics_never_echo_literals_from_conditions()
    {
        var result = _compiler.Compile(Definition("""{"set":{"path":"MSH-5","value":"A","when":"PID-5.1 == 'SECRETNAME' and"}}"""));
        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, d => d.ToString().Contains("SECRETNAME", StringComparison.Ordinal));
    }

    [Fact]
    public void Invalid_json_reports_only_a_position()
    {
        var result = _compiler.Compile("{\"transform\": SECRET }");
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(TransformDiagnosticCodes.InvalidJson, diagnostic.Code);
        Assert.StartsWith("line 1", diagnostic.Location, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", diagnostic.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Definitions_over_the_size_limit_are_rejected()
    {
        var compiler = new TransformCompiler(new TransformCompilerOptions { MaxDefinitionBytes = 64 });
        var json = Definition("""{"set":{"path":"MSH-5","value":"A long enough value to pass the limit"}}""");
        Assert.Equal([TransformDiagnosticCodes.DefinitionTooLarge], Codes(compiler.Compile(json)));
        Assert.Equal([TransformDiagnosticCodes.DefinitionTooLarge], Codes(compiler.Compile(System.Text.Encoding.UTF8.GetBytes(json))));
    }

    [Fact]
    public void ForEach_nesting_is_limited()
    {
        var compiler = new TransformCompiler(new TransformCompilerOptions { MaxNesting = 1 });
        var json = Definition("""{"forEach":{"segment":"OBX","steps":[{"forEach":{"segment":"NTE","steps":[]}}]}}""");
        Assert.Contains(TransformDiagnosticCodes.NestingTooDeep, Codes(compiler.Compile(json)));
    }

    [Fact]
    public void Conditions_over_the_length_limit_are_rejected()
    {
        var compiler = new TransformCompiler(new TransformCompilerOptions { MaxPredicateLength = 10 });
        var json = Definition("""{"set":{"path":"MSH-5","value":"A","when":"exists PID-2.1"}}""");
        Assert.Contains(TransformDiagnosticCodes.InvalidPredicate, Codes(compiler.Compile(json)));
    }

    [Fact]
    public void Duplicate_custom_step_names_are_api_misuse()
    {
        var a = new DelegateStep("same", _ => EditResult.Ok);
        var b = new DelegateStep("same", _ => EditResult.Ok);
        Assert.Throws<ArgumentException>(() => new TransformCompiler(customSteps: [a, b]));
    }

    [Fact]
    public void Compiled_transform_summary_has_no_values()
    {
        var transform = Steps("""{"set":{"path":"PID-5.1","value":"SECRETNAME"}}""");
        Assert.DoesNotContain("SECRETNAME", transform.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_utf8_is_a_diagnostic_not_an_exception()
    {
        // Found by the transform fuzz target on 2026-12-13: invalid UTF-8 inside a property name threw.
        var bytes = "{\"transform\":\"t\",\"steps\":[{\"forEach\":{\"\u00ff\":1}}]}"u8.ToArray();
        bytes[Array.IndexOf(bytes, (byte)0xC3)] = 0xFF;
        var result = new TransformCompiler().Compile(bytes);
        Assert.Equal(TransformDiagnosticCodes.InvalidJson, Assert.Single(result.Diagnostics).Code);
    }
}
