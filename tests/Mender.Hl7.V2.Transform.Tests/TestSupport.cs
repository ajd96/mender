using Mender.Hl7.Testing;

namespace Mender.Hl7.V2.Transform.Tests;

internal static class TestSupport
{
    public static Hl7Message Parse(string er7)
    {
        var result = Hl7V2Parser.Default.Parse(er7);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Value;
    }

    public static Hl7Message Adt() => Parse(SyntheticMessages.AdtA01V251);

    public static Hl7Message Oru() => Parse(SyntheticMessages.OruR01V23);

    public static ITransform Compile(string json, TransformCompiler? compiler = null)
    {
        var result = (compiler ?? new TransformCompiler()).Compile(json);
        Assert.True(result.IsSuccess, string.Join("; ", result.Diagnostics));
        return result.Value;
    }

    /// <summary>Wraps steps in a minimal definition. Steps are JSON with single quotes swapped for double.</summary>
    public static string Definition(string steps, string extra = "") =>
        "{\"transform\":\"test\"," + extra + "\"steps\":[" + steps + "]}";

    /// <summary>A definition with one step that sets MSH-5 when the condition holds.</summary>
    public static string SetWhen(string value, string when) =>
        Definition("{\"set\":{\"path\":\"MSH-5\",\"value\":\"" + value + "\",\"when\":" + System.Text.Json.JsonSerializer.Serialize(when) + "}}");

    public static ITransform Steps(string steps, string extra = "") => Compile(Definition(steps, extra));

    /// <summary>A compiler with the value map the sample transform uses.</summary>
    public static TransformCompiler SampleCompiler() =>
        new(valueMaps: [new InMemoryValueMap("facility-codes", new Dictionary<string, string> { ["LAB"] = "PATH-LAB" })]);

    public static IReadOnlyList<string> Codes(Result<ITransform> result) => result.Diagnostics.Select(d => d.Code).ToList();
}

/// <summary>A clock that moves only when told to.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public void Advance(TimeSpan by) => _ticks += by.Ticks;
}

/// <summary>A custom step used by tests.</summary>
internal sealed class DelegateStep(string name, Func<Hl7Message, EditResult> body) : ITransformStep
{
    public string Name { get; } = name;

    public int Calls { get; private set; }

    public EditResult Execute(Hl7Message message, CancellationToken cancellationToken)
    {
        Calls++;
        return body(message);
    }
}
