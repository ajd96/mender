namespace Mender.Hl7.Abstractions.Tests;

public class ResultTests
{
    [Fact]
    public void Success_exposes_value_and_warnings()
    {
        var warning = Hl7Diagnostic.Warning("T-1", "warn");
        var result = Result<int>.Success(42, [warning]);
        Assert.True(result.IsSuccess);
        Assert.Equal(42, result.Value);
        Assert.False(result.HasErrors);
        Assert.Single(result.Diagnostics);
        Assert.True(result.TryGetValue(out var v));
        Assert.Equal(42, v);
    }

    [Fact]
    public void Success_path_does_not_allocate()
    {
        var warnings = new[] { Hl7Diagnostic.Warning("T-1", "warn") };
        var value = new object();

        // Warm up so JIT and tiering allocations are not counted.
        Exercise(value, warnings);
        Exercise(value, null);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            Exercise(value, warnings);
            Exercise(value, null);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Exercise(object value, Hl7Diagnostic[]? diagnostics)
        {
            var result = Result<object>.Success(value, diagnostics);
            if (!result.IsSuccess || result.HasErrors || !result.TryGetValue(out var v) || !ReferenceEquals(v, value) || result.Value is null)
            {
                throw new InvalidOperationException("Unexpected result.");
            }

            _ = result.Diagnostics.Count;
        }
    }

    [Fact]
    public void Failure_throws_on_Value_and_reports_errors()
    {
        var result = Result<string>.Failure(Hl7Diagnostic.Error("T-2", "bad"));
        Assert.False(result.IsSuccess);
        Assert.True(result.HasErrors);
        Assert.Throws<InvalidOperationException>(() => result.Value);
        Assert.False(result.TryGetValue(out _));
    }

    [Fact]
    public void Default_result_has_no_diagnostics()
    {
        var result = default(Result<int>);
        Assert.False(result.IsSuccess);
        Assert.Empty(result.Diagnostics);
    }
}

public class DiagnosticTests
{
    [Fact]
    public void ToString_never_includes_sensitive_arguments()
    {
        var d = Hl7Diagnostic.Error("HL7V2-EDIT-0001", "Segment not found", "PID-3") with
        {
            SensitiveArguments = new Dictionary<string, string?> { ["value"] = "TESTPATIENT" },
        };

        var text = d.ToString();
        Assert.Equal("HL7V2-EDIT-0001 Error at PID-3: Segment not found", text);
        Assert.DoesNotContain("TESTPATIENT", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Masking_redactor_shows_only_length()
    {
        Assert.Equal("[REDACTED:5]", MaskingPhiRedactor.Instance.Redact("SMITH"));
        Assert.Equal(string.Empty, MaskingPhiRedactor.Instance.Redact(string.Empty));
    }

    [Fact]
    public void Telemetry_uses_the_library_name()
    {
        Assert.Equal("Mender.Hl7", Hl7Telemetry.ActivitySource.Name);
        Assert.Equal("Mender.Hl7", Hl7Telemetry.Meter.Name);
    }
}
