using Mender.Hl7.Testing;
using static Mender.Hl7.V2.Transform.Tests.TestSupport;

namespace Mender.Hl7.V2.Transform.Tests;

/// <summary>Rollback, budgets, policies, applicability and dry runs.</summary>
public class AtomicityTests
{
    [Fact]
    public void A_rejected_step_rolls_back_every_earlier_step()
    {
        using var message = Adt();
        message.Set("PID-8", "F").EnsureSucceeded();
        var before = message.ToEr7String();
        var changesBefore = message.Changes.Count;
        var diagnosticsBefore = message.Diagnostics.Count;

        var result = Steps("""
            {"set":{"path":"MSH-5","value":"EPR"}},
            {"remove":{"segment":"ZPI"}},
            {"add":{"segment":"ZAB","fields":{"1":"A"}}},
            {"set":{"path":"PID-5.1","value":"\"\""}}
            """).Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        Assert.False(result.Succeeded);
        Assert.Empty(result.Changes);
        Assert.Contains(result.Diagnostics, d => d.Code == TransformDiagnosticCodes.StepRejected && d.Location == "steps[3].set");
        Assert.Contains(result.Diagnostics, d => d.Code == Hl7V2DiagnosticCodes.LiteralNullInSet);
        Assert.Equal(before, message.ToEr7String());
        Assert.Equal(changesBefore, message.Changes.Count);
        Assert.Equal(diagnosticsBefore, message.Diagnostics.Count);
    }

    [Fact]
    public void A_failing_custom_step_rolls_back()
    {
        var failing = new DelegateStep("fail", _ => EditResult.Fail(Hl7Diagnostic.Error("LOCAL-0001", "Local check failed.")));
        var transform = Compile(Definition("""{"set":{"path":"MSH-5","value":"EPR"}},{"custom":{"name":"fail"}}"""), new TransformCompiler(customSteps: [failing]));
        using var message = Adt();

        var result = transform.Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        Assert.Contains(result.Diagnostics, d => d.Code == TransformDiagnosticCodes.CustomStepFailed);
        Assert.Contains(result.Diagnostics, d => d.Code == "LOCAL-0001");
        Assert.False(message.IsModified);
    }

    [Fact]
    public void An_exception_in_a_custom_step_rolls_back_and_propagates()
    {
        var throwing = new DelegateStep("boom", _ => throw new InvalidOperationException("bug"));
        var transform = Compile(Definition("""{"set":{"path":"MSH-5","value":"EPR"}},{"custom":{"name":"boom"}}"""), new TransformCompiler(customSteps: [throwing]));
        using var message = Adt();

        Assert.Throws<InvalidOperationException>(() => transform.Apply(message, TestContext.Current.CancellationToken));
        Assert.False(message.IsModified);
        Assert.Null(message.ChangeLogOptions.Step);
    }

    [Fact]
    public void Cancellation_rolls_back_and_throws()
    {
        using var cts = new CancellationTokenSource();
        var cancel = new DelegateStep("cancel", m =>
        {
            cts.Cancel();
            return EditResult.Ok;
        });
        var transform = Compile(
            Definition("""{"set":{"path":"MSH-5","value":"EPR"}},{"custom":{"name":"cancel"}},{"set":{"path":"MSH-6","value":"X"}}"""),
            new TransformCompiler(customSteps: [cancel]));
        using var message = Adt();

        Assert.Throws<OperationCanceledException>(() => transform.Apply(message, cts.Token));
        Assert.False(message.IsModified);
    }

    [Fact]
    public void The_operation_budget_stops_a_runaway_transform()
    {
        using var message = Oru();
        var transform = Steps(
            """{"forEach":{"segment":"OBX","steps":[{"set":{"path":"OBX-11","value":"C"}}]}}""",
            "\"budget\":{\"maxOperations\":3},");

        var result = transform.Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        Assert.Equal(TransformDiagnosticCodes.OperationBudgetExceeded, Assert.Single(result.Diagnostics).Code);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void The_time_budget_stops_a_slow_transform()
    {
        var clock = new ManualTimeProvider();
        var slow = new DelegateStep("slow", _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(2));
            return EditResult.Ok;
        });
        var compiler = new TransformCompiler(new TransformCompilerOptions { TimeProvider = clock }, [slow]);
        var transform = Compile(Definition("""{"custom":{"name":"slow"}},{"set":{"path":"MSH-5","value":"EPR"}}""", "\"budget\":{\"maxDurationMs\":1000},"), compiler);
        using var message = Adt();

        var result = transform.Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformDiagnosticCodes.TimeBudgetExceeded, Assert.Single(result.Diagnostics).Code);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void The_output_budget_stops_a_replace_that_doubles_a_value()
    {
        using var message = Adt();
        var compiler = new TransformCompiler(new TransformCompilerOptions { DefaultBudget = new TransformBudget { MaxWrittenCharacters = 100_000 } });
        var doubling = string.Join(",", Enumerable.Repeat("""{"replace":{"path":"PID-5.1","pattern":"(.+)","with":"$1$1"}}""", 40));
        var transform = Compile(Definition("""{"set":{"path":"PID-5.1","value":"abcdefgh"}},""" + doubling), compiler);

        var result = transform.Apply(message, TestContext.Current.CancellationToken);

        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        Assert.Equal(TransformDiagnosticCodes.OutputBudgetExceeded, Assert.Single(result.Diagnostics).Code);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void A_replacement_with_many_substitutions_fails_before_it_is_built()
    {
        var compiler = new TransformCompiler(new TransformCompilerOptions { DefaultBudget = new TransformBudget { MaxWrittenCharacters = 100_000 } });
        var with = string.Concat(Enumerable.Repeat("$0", 5000));
        var transform = Compile(
            Definition("{\"set\":{\"path\":\"PID-5.1\",\"value\":\"" + new string('a', 2000) + "\"}},{\"replace\":{\"path\":\"PID-5.1\",\"pattern\":\"a+\",\"with\":\"" + with + "\"}}"),
            compiler);
        using var message = Adt();

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = transform.Apply(message, TestContext.Current.CancellationToken);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(TransformDiagnosticCodes.OutputBudgetExceeded, Assert.Single(result.Diagnostics).Code);
        // Building the result would take 20 MB (2,000 characters, 5,000 times).
        Assert.True(allocated < 8_000_000, $"allocated {allocated} bytes");
        Assert.False(message.IsModified);
    }

    [Fact]
    public void The_output_budget_comes_from_the_options_and_a_definition_cannot_raise_it()
    {
        var compiler = new TransformCompiler(new TransformCompilerOptions { DefaultBudget = new TransformBudget { MaxWrittenCharacters = 10 } });
        var transform = Compile(
            Definition("""{"set":{"path":"MSH-5","value":"ABCDEF"}},{"copy":{"from":"MSH-5","to":"MSH-6"}}""", "\"budget\":{\"maxOperations\":50},"),
            compiler);
        using var message = Adt();
        Assert.Equal(TransformDiagnosticCodes.OutputBudgetExceeded, Assert.Single(transform.Apply(message, TestContext.Current.CancellationToken).Diagnostics).Code);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void Replace_keeps_regex_replace_semantics()
    {
        using var message = Adt();
        var transform = Steps("""{"set":{"path":"PID-5.1","value":"a1b22c"}},{"replace":{"path":"PID-5.1","pattern":"\\d*","with":"[$0]"}}""");
        Assert.True(transform.Apply(message, TestContext.Current.CancellationToken).Succeeded);
        Assert.Equal(System.Text.RegularExpressions.Regex.Replace("a1b22c", @"\d*", "[$0]"), message.Get("PID-5.1").Text);
    }

    [Fact]
    public void Default_budget_comes_from_the_options()
    {
        var compiler = new TransformCompiler(new TransformCompilerOptions { DefaultBudget = new TransformBudget { MaxOperations = 1 } });
        var transform = Compile(Definition("""{"set":{"path":"MSH-5","value":"A"}},{"set":{"path":"MSH-6","value":"B"}}"""), compiler);
        using var message = Adt();
        Assert.Equal(TransformDiagnosticCodes.OperationBudgetExceeded, Assert.Single(transform.Apply(message, TestContext.Current.CancellationToken).Diagnostics).Code);
    }

    [Fact]
    public void Strict_policy_rejects_steps_that_find_nothing()
    {
        using var message = Adt();
        var result = Steps("""{"set":{"path":"MSH-5","value":"EPR"}},{"set":{"path":"OBR-4","value":"X"}}""", "\"policy\":\"strict\",").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(TransformDiagnosticCodes.TargetNotFound, diagnostic.Code);
        Assert.Equal("steps[1].set", diagnostic.Location);
        Assert.False(message.IsModified);
    }

    [Fact]
    public void Strict_policy_turns_off_auto_expansion_for_the_run_only()
    {
        using var message = Adt();
        var result = Steps("""{"set":{"path":"PID-3[5].1","value":"X"}}""", "\"policy\":\"strict\",").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(TransformOutcome.Rejected, result.Outcome);
        Assert.True(message.EditPolicy.AutoExpand);
    }

    [Fact]
    public void Lenient_policy_skips_steps_that_find_nothing()
    {
        using var message = Adt();
        var result = Steps("""{"set":{"path":"OBR-4","value":"X"}},{"remove":{"segment":"NTE"}},{"moveSegment":{"segment":"NTE","after":"PID"}},{"copy":{"from":"OBR-1","to":"PID-2"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(TransformOutcome.Applied, result.Outcome);
        Assert.False(message.IsModified);
    }

    [Theory]
    [InlineData("""{"versions":["2.5.1"]}""", true)]
    [InlineData("""{"versions":["2.3","2.4"]}""", false)]
    [InlineData("""{"messageTypes":["ADT^A01"]}""", true)]
    [InlineData("""{"messageTypes":["ADT"]}""", true)]
    [InlineData("""{"messageTypes":["ADT^A0"]}""", false)]
    [InlineData("""{"messageTypes":["ADT^A01^ADT_A01"]}""", true)]
    [InlineData("""{"messageTypes":["ORU^R01"]}""", false)]
    [InlineData("""{"versions":["2.5.1"],"messageTypes":["ORU^R01","ADT^A01"]}""", true)]
    [InlineData("{}", true)]
    public void AppliesTo_matches_version_and_message_type(string appliesTo, bool expected)
    {
        var transform = Steps("""{"set":{"path":"MSH-5","value":"EPR"}}""", "\"appliesTo\":" + appliesTo + ",");
        using var message = Adt();
        Assert.Equal(expected, transform.AppliesTo(message));
        var result = transform.Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(expected ? TransformOutcome.Applied : TransformOutcome.NotApplicable, result.Outcome);
        Assert.Equal(expected, message.IsModified);
        if (!expected)
        {
            Assert.Equal(TransformDiagnosticCodes.NotApplicable, Assert.Single(result.Diagnostics).Code);
        }
    }

    [Fact]
    public void Dry_run_reports_paths_and_kinds_without_changing_the_message_or_leaking_values()
    {
        using var message = Adt();
        message.ChangeLogOptions = new ChangeLogOptions { CaptureValues = true };
        var transform = Steps("""{"set":{"path":"PID-5.1","value":"SECRETNAME"}},{"remove":{"segment":"ZPI"}}""");

        var report = transform.DryRun(message, TestContext.Current.CancellationToken);

        Assert.True(report.IsDryRun);
        Assert.Equal(TransformOutcome.Applied, report.Outcome);
        Assert.Equal([Hl7ChangeKind.Set, Hl7ChangeKind.RemoveSegment], report.Changes.Select(c => c.Kind));
        Assert.All(report.Changes, c => Assert.Null(c.RedactedValue));
        Assert.False(message.IsModified);
        Assert.Equal(SyntheticMessages.AdtA01V251, message.ToEr7String());
        Assert.DoesNotContain("SECRETNAME", report.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Dry_run_works_on_a_frozen_snapshot_and_reports_rejections()
    {
        using var message = Adt();
        var frozen = message.Freeze();
        var report = Steps("""{"set":{"path":"PID-5.1","value":"\"\""}}""").DryRun(frozen, TestContext.Current.CancellationToken);
        Assert.Equal(TransformOutcome.Rejected, report.Outcome);
        Assert.True(report.IsDryRun);
    }

    [Fact]
    public void Applying_to_a_frozen_message_is_api_misuse()
    {
        using var message = Adt();
        var frozen = (Hl7Message)message.Freeze();
        Assert.Throws<InvalidOperationException>(() => Steps("""{"set":{"path":"MSH-5","value":"A"}}""").Apply(frozen, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Value_capture_still_works_inside_a_transform_and_uses_the_redactor()
    {
        using var message = Adt();
        message.ChangeLogOptions = new ChangeLogOptions { CaptureValues = true };
        var result = Steps("""{"set":{"path":"PID-5.1","value":"SECRETNAME"}}""").Apply(message, TestContext.Current.CancellationToken);
        var change = Assert.Single(result.Changes);
        Assert.NotNull(change.RedactedValue);
        Assert.DoesNotContain("SECRETNAME", change.RedactedValue, StringComparison.Ordinal);
        Assert.True(message.ChangeLogOptions.CaptureValues);
    }

    [Fact]
    public void A_compiled_transform_can_run_on_many_messages_in_parallel()
    {
        var transform = Steps("""{"set":{"path":"OBX[*]-11","value":"C"}},{"copy":{"from":"PID-3.1","to":"PID-2.1"}}""");
        Parallel.For(0, 200, _ =>
        {
            using var message = Oru();
            Assert.True(transform.Apply(message, TestContext.Current.CancellationToken).Succeeded);
            Assert.Equal("200002", message.Get("PID-2.1").Text);
        });
    }

    [Fact]
    public void Result_counts_operations()
    {
        using var message = Oru();
        var result = Steps("""{"set":{"path":"OBX[*]-11","value":"C"}}""").Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal(2, result.Operations);
        Assert.Equal(2, result.Changes.Count);
    }
}
