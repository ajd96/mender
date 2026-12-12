using static Mender.Hl7.V2.Transform.Tests.TestSupport;

namespace Mender.Hl7.V2.Transform.Tests;

/// <summary>The predicate language, evaluated through a <c>set</c> step's <c>when</c>.</summary>
public class PredicateTests
{
    // ADT^A01 v2.5.1: MSH-3 SENDAPP, PID-3 has two repetitions (HOSP MR, NHS NH), PID-8 U, PID-2 empty, OBX-2 ST.
    [Theory]
    [InlineData("MSH-3 == 'SENDAPP'", true)]
    [InlineData("MSH-3 == 'sendapp'", false)]
    [InlineData("MSH-3 != 'OTHER'", true)]
    [InlineData("MSH-3 != 'SENDAPP'", false)]
    [InlineData("MSH-3 startsWith 'SEND'", true)]
    [InlineData("MSH-3 startsWith 'APP'", false)]
    [InlineData("MSH-3 matches '^S.*P$'", true)]
    [InlineData("MSH-3 matches '^\\d+$'", false)]
    [InlineData("PID-8 in ['M', 'F', 'U']", true)]
    [InlineData("PID-8 in ['M','F']", false)]
    [InlineData("exists PID-3", true)]
    [InlineData("exists PID-2", false)]
    [InlineData("exists ZZZ-1", false)]
    [InlineData("not exists PID-2", true)]
    [InlineData("not not exists PID-3", true)]
    [InlineData("PID-3[*].4 == 'NHS'", true)]
    [InlineData("PID-3[*].4 == 'NOPE'", false)]
    [InlineData("PID-3.4 == 'NHS'", false)]
    [InlineData("PID-3[2].4 == 'NHS'", true)]
    [InlineData("PID-3[*].4 != 'NHS'", false)]
    [InlineData("MSH-3 == 'SENDAPP' and PID-8 == 'U'", true)]
    [InlineData("MSH-3 == 'SENDAPP' and PID-8 == 'M'", false)]
    [InlineData("MSH-3 == 'X' or PID-8 == 'U'", true)]
    [InlineData("MSH-3 == 'X' or PID-8 == 'M' or exists PID-3", true)]
    [InlineData("not (MSH-3 == 'X' or PID-8 == 'M')", true)]
    [InlineData("(MSH-3 == 'X' or PID-8 == 'U') and exists OBX-5", true)]
    [InlineData("OBX-5 == 'Value with | and ^ escapes'", true)]
    [InlineData("NK1-2.1 == 'TESTKIN'", true)]
    [InlineData("ZPI-2 == 'LOCAL-EXTENSION'", true)]
    [InlineData("MSH-3 == ''", false)]
    [InlineData("PID-2 == ''", true)]
    public void Conditions_evaluate_against_the_message(string when, bool expected)
    {
        var transform = Compile(SetWhen("HIT", when));
        using var message = Adt();
        var result = transform.Apply(message, TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
        Assert.Equal(expected, message.Get("MSH-5").Text == "HIT");
    }

    [Fact]
    public void Doubled_quotes_inside_literals_are_one_quote()
    {
        using var message = Adt();
        message.Set("PID-5.1", "O'BRIEN").EnsureSucceeded();
        var transform = Steps("""{"set":{"path":"MSH-5","value":"HIT","when":"PID-5.1 == 'O''BRIEN'"}}""");
        transform.Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("HIT", message.Get("MSH-5").Text);
    }

    [Fact]
    public void Exists_is_true_for_hl7_null()
    {
        using var message = Adt();
        message.SetNull("PID-2").EnsureSucceeded();
        Steps("""{"set":{"path":"MSH-5","value":"HIT","when":"exists PID-2"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("HIT", message.Get("MSH-5").Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("MSH-3")]
    [InlineData("MSH-3 ==")]
    [InlineData("MSH-3 == SENDAPP")]
    [InlineData("MSH-3 == 'unterminated")]
    [InlineData("MSH-3 like 'x'")]
    [InlineData("(MSH-3 == 'x'")]
    [InlineData("MSH-3 == 'x')")]
    [InlineData("MSH-3 in 'x'")]
    [InlineData("MSH-3 in ['x'")]
    [InlineData("MSH-3 in []")]
    [InlineData("exists")]
    [InlineData("exists and")]
    [InlineData("not")]
    [InlineData("MSH-3 == 'a' and")]
    [InlineData("MSH-3 == 'a' xor MSH-4 == 'b'")]
    [InlineData("MSH-3 = 'a'")]
    [InlineData("MSH-3 ! 'a'")]
    [InlineData("MSH-3[ == 'a'")]
    [InlineData("MSH-3 == 'a' # comment")]
    [InlineData("PID-3[+] == 'a'")]
    public void Malformed_conditions_do_not_compile(string when)
    {
        var json = SetWhen("A", when);
        var result = new TransformCompiler().Compile(json);
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, d => d.Code is TransformDiagnosticCodes.InvalidPredicate or TransformDiagnosticCodes.InvalidPath);
    }

    [Fact]
    public void Deep_nesting_is_rejected_not_overflowed()
    {
        var when = new string('(', 500) + "exists PID-3" + new string(')', 500);
        var compiler = new TransformCompiler(new TransformCompilerOptions { MaxPredicateLength = 10_000 });
        var result = compiler.Compile(SetWhen("A", when));
        Assert.Contains(TransformDiagnosticCodes.InvalidPredicate, Codes(result));

        var nots = string.Concat(Enumerable.Repeat("not ", 500)) + "exists PID-3";
        result = compiler.Compile(SetWhen("A", nots));
        Assert.Contains(TransformDiagnosticCodes.InvalidPredicate, Codes(result));
    }

    [Fact]
    public void Regex_conditions_time_out_and_reject_the_transform()
    {
        // A huge value and a zero-ish timeout force a timeout on the first match.
        var compiler = new TransformCompiler(new TransformCompilerOptions { RegexTimeout = TimeSpan.FromTicks(1) });
        var transform = Compile(Definition("""{"set":{"path":"MSH-5","value":"HIT","when":"PID-5.1 matches '(a|b|ab)*c'"}}"""), compiler);
        using var message = Adt();
        message.Set("PID-5.1", string.Concat(Enumerable.Repeat("ab", 2_000_000))).EnsureSucceeded();
        var before = message.ToEr7String();

        var result = transform.Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Code == TransformDiagnosticCodes.RegexTimeout);
        Assert.Equal(before, message.ToEr7String());
    }
}
