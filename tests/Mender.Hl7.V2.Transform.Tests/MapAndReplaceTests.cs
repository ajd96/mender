using static Mender.Hl7.V2.Transform.Tests.TestSupport;

namespace Mender.Hl7.V2.Transform.Tests;

public class MapAndReplaceTests
{
    private static readonly InMemoryValueMap Facilities = new("facility-codes", new Dictionary<string, string>
    {
        ["HOSP"] = "RX1",
        ["NHS"] = "NHS-ENGLAND",
        ["A|B"] = "C^D",
    });

    private static ITransform WithMaps(string steps, params IValueMap[] maps) =>
        Compile(Definition(steps), new TransformCompiler(valueMaps: maps.Length == 0 ? [Facilities] : maps));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Map_replaces_every_matched_value_through_the_table()
    {
        using var message = Adt();
        var result = WithMaps("""{"map":{"path":"PID-3[*].4.1","table":"facility-codes"}}""").Apply(message, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("RX1", message.Get("PID-3[1].4.1").Text);
        Assert.Equal("NHS-ENGLAND", message.Get("PID-3[2].4.1").Text);
        Assert.Equal(2, result.Changes.Count);
    }

    [Fact]
    public void Map_looks_up_plain_text_and_writes_escaped_text()
    {
        using var message = Adt();
        message.Set("PID-3[1].4.1", "A|B").EnsureSucceeded();
        WithMaps("""{"map":{"path":"PID-3[1].4.1","table":"facility-codes"}}""").Apply(message, Ct);
        Assert.Equal(@"C\S\D", message.Get("PID-3[1].4.1").Raw);
        Assert.Equal("C^D", message.Get("PID-3[1].4.1").Text);
    }

    [Theory]
    [InlineData(null, "UNKNOWN", Hl7ValueState.Present)]
    [InlineData("keep", "UNKNOWN", Hl7ValueState.Present)]
    [InlineData("clear", "", Hl7ValueState.Empty)]
    [InlineData("null", "", Hl7ValueState.Null)]
    public void Unmapped_values_follow_onMissing(string? onMissing, string expected, Hl7ValueState state)
    {
        using var message = Adt();
        message.Set("PID-3[1].4.1", "UNKNOWN").EnsureSucceeded();
        var extra = onMissing is null ? string.Empty : ",\"onMissing\":\"" + onMissing + "\"";
        var result = WithMaps("{\"map\":{\"path\":\"PID-3[1].4.1\",\"table\":\"facility-codes\"" + extra + "}}").Apply(message, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(expected, message.Get("PID-3[1].4.1").Text);
        Assert.Equal(state, message.GetState("PID-3[1].4.1"));
    }

    [Fact]
    public void Unmapped_values_can_take_a_default()
    {
        using var message = Adt();
        message.Set("PID-3[1].4.1", "UNKNOWN").EnsureSucceeded();
        WithMaps("""{"map":{"path":"PID-3[1].4.1","table":"facility-codes","onMissing":"default","default":"OTHER"}}""").Apply(message, Ct);
        Assert.Equal("OTHER", message.Get("PID-3[1].4.1").Text);
    }

    [Fact]
    public void An_unmapped_value_with_onMissing_reject_rolls_back_the_transform()
    {
        using var message = Adt();
        message.Set("PID-3[2].4.1", "UNKNOWN").EnsureSucceeded();
        var before = message.ToEr7String();

        var result = WithMaps("""{"set":{"path":"MSH-5","value":"EPR"}},{"map":{"path":"PID-3[*].4.1","table":"facility-codes","onMissing":"reject"}}""").Apply(message, Ct);

        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(TransformDiagnosticCodes.ValueNotMapped, diagnostic.Code);
        Assert.Equal("steps[1].map", diagnostic.Location);
        Assert.DoesNotContain("UNKNOWN", diagnostic.ToString(), StringComparison.Ordinal);
        Assert.Equal(before, message.ToEr7String());
    }

    [Fact]
    public void Map_skips_empty_and_null_values()
    {
        using var message = Adt();
        message.SetNull("PID-2").EnsureSucceeded();
        var map = new InMemoryValueMap("m", new Dictionary<string, string> { [string.Empty] = "X", ["\"\""] = "Y" });
        var result = WithMaps("""{"map":{"path":"PID-2","table":"m","onMissing":"reject"}},{"map":{"path":"PID-4","table":"m","onMissing":"reject"}}""", map).Apply(message, Ct);
        Assert.True(result.Succeeded);
        Assert.Equal(Hl7ValueState.Null, message.GetState("PID-2"));
        Assert.Empty(result.Changes);
    }

    [Fact]
    public void A_value_mapped_to_itself_is_not_logged_as_a_change()
    {
        using var message = Adt();
        var map = new InMemoryValueMap("same", new Dictionary<string, string> { ["HOSP"] = "HOSP" });
        var result = WithMaps("""{"map":{"path":"PID-3[1].4.1","table":"same"}}""", map).Apply(message, Ct);
        Assert.Empty(result.Changes);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void Map_inside_forEach_uses_the_bound_occurrence()
    {
        using var message = Oru();
        var units = new InMemoryValueMap("units", new Dictionary<string, string> { ["g/L"] = "g/l" }, ignoreCase: true);
        WithMaps("""{"forEach":{"segment":"OBX","when":"OBX-3.1 == 'HB'","steps":[{"map":{"path":"OBX-6","table":"units"}}]}}""", units).Apply(message, Ct);
        Assert.Equal("g/l", message.Get("OBX[1]-6").Text);
        Assert.Equal("10*9/L", message.Get("OBX[2]-6").Text);
    }

    [Theory]
    [InlineData("""{"map":{"path":"PID-3.4","table":"facility-codes","onMissing":"drop"}}""")]
    [InlineData("""{"map":{"path":"PID-3.4","table":"facility-codes","onMissing":"default"}}""")]
    [InlineData("""{"map":{"path":"PID-3.4","table":"facility-codes","default":"X"}}""")]
    public void Invalid_onMissing_settings_do_not_compile(string step)
    {
        var result = new TransformCompiler(valueMaps: [Facilities]).Compile(Definition(step));
        Assert.Contains(TransformDiagnosticCodes.InvalidPropertyValue, Codes(result));
    }

    [Fact]
    public void Duplicate_value_map_names_are_api_misuse()
    {
        Assert.Throws<ArgumentException>(() => new TransformCompiler(valueMaps: [Facilities, Facilities]));
    }

    [Fact]
    public void Duplicate_keys_in_an_in_memory_map_are_api_misuse()
    {
        Assert.Throws<ArgumentException>(() => new InMemoryValueMap("x", [new("A", "1"), new("A", "2")]));
        Assert.Throws<ArgumentException>(() => new InMemoryValueMap("x", [new("a", "1"), new("A", "2")], ignoreCase: true));
    }

    [Fact]
    public void Replace_rewrites_text_with_a_regex_and_escapes_the_result()
    {
        using var message = Oru();
        var result = Steps("""{"replace":{"path":"OBX[*]-6","pattern":"^(\\d+)\\*(\\d+)/L$","with":"$1^$2/l"}}""").Apply(message, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("g/L", message.Get("OBX[1]-6").Text);
        Assert.Equal("10^9/l", message.Get("OBX[2]-6").Text);
        Assert.Equal(@"10\S\9/l", message.Get("OBX[2]-6").Raw);
        Assert.Single(result.Changes);
    }

    [Fact]
    public void Replace_with_when_trims_trailing_space_only_on_matching_occurrences()
    {
        using var message = Adt();
        message.Set("OBX-5", "Value   ").EnsureSucceeded();
        message.AddSegment("OBX").Set("2", "NM").Set("5", "7   ");
        Steps("""{"replace":{"path":"OBX[*]-5","pattern":"\\s+$","with":"","when":"OBX-2 == 'ST'"}}""").Apply(message, Ct);
        Assert.Equal("Value", message.Get("OBX[1]-5").Text);
        Assert.Equal("7   ", message.Get("OBX[2]-5").Text);
    }

    [Fact]
    public void Replace_to_empty_clears_the_value()
    {
        using var message = Adt();
        Steps("""{"replace":{"path":"PID-8","pattern":".*","with":""}}""").Apply(message, Ct);
        Assert.Equal(Hl7ValueState.Empty, message.GetState("PID-8"));
    }

    [Fact]
    public void Replace_timeouts_reject_and_roll_back()
    {
        var compiler = new TransformCompiler(new TransformCompilerOptions { RegexTimeout = TimeSpan.FromTicks(1) });
        var transform = Compile(Definition("""{"set":{"path":"MSH-5","value":"EPR"}},{"replace":{"path":"PID-5.1","pattern":"(a|b|ab)*c","with":"x"}}"""), compiler);
        using var message = Adt();
        message.Set("PID-5.1", string.Concat(Enumerable.Repeat("ab", 2_000_000))).EnsureSucceeded();
        var before = message.ToEr7String();

        var result = transform.Apply(message, Ct);

        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        Assert.Equal(TransformDiagnosticCodes.RegexTimeout, Assert.Single(result.Diagnostics).Code);
        Assert.Equal(before, message.ToEr7String());
    }

    [Fact]
    public void Replace_patterns_over_the_length_limit_do_not_compile()
    {
        var compiler = new TransformCompiler(new TransformCompilerOptions { MaxPredicateLength = 5 });
        var result = compiler.Compile(Definition("""{"replace":{"path":"OBX-5","pattern":"abcdefgh","with":""}}"""));
        Assert.Contains(TransformDiagnosticCodes.InvalidRegex, Codes(result));
    }

    [Fact]
    public void Map_and_replace_in_a_dry_run_report_without_values()
    {
        using var message = Adt();
        var transform = WithMaps("""{"map":{"path":"PID-3[*].4.1","table":"facility-codes"}},{"replace":{"path":"PID-5.1","pattern":"TEST","with":"X"}}""");
        var report = transform.DryRun(message, Ct);
        Assert.Equal(3, report.Changes.Count);
        Assert.All(report.Changes, c => Assert.Null(c.RedactedValue));
        Assert.False(message.IsModified);
    }
}
