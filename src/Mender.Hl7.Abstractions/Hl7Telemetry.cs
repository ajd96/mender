using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Mender.Hl7;

/// <summary>
/// OpenTelemetry-compatible tracing and metrics for the library.
/// Subscribe with <c>AddSource("Mender.Hl7")</c> and <c>AddMeter("Mender.Hl7")</c>.
/// Tags never contain message values.
/// </summary>
public static class Hl7Telemetry
{
    /// <summary>The activity source and meter name.</summary>
    public const string Name = "Mender.Hl7";

    private static readonly string? s_version = typeof(Hl7Telemetry).Assembly.GetName().Version?.ToString();

    /// <summary>Activity source for spans such as <c>hl7.parse</c> and <c>hl7.mllp.receive</c>.</summary>
    public static ActivitySource ActivitySource { get; } = new(Name, s_version);

    /// <summary>Meter for library metrics.</summary>
    public static Meter Meter { get; } = new(Name, s_version);

    /// <summary>Messages parsed successfully. Tag: <c>hl7.version</c>.</summary>
    public static Counter<long> MessagesParsed { get; } =
        Meter.CreateCounter<long>("hl7.messages.parsed", unit: "{message}", description: "Messages parsed successfully.");

    /// <summary>Parse failures. Tag: <c>hl7.diagnostic.code</c>.</summary>
    public static Counter<long> ParseErrors { get; } =
        Meter.CreateCounter<long>("hl7.parse.errors", unit: "{message}", description: "Messages that failed to parse.");

    /// <summary>Edits applied to messages. Tag: <c>hl7.edit.kind</c>.</summary>
    public static Counter<long> EditChanges { get; } =
        Meter.CreateCounter<long>("hl7.edit.changes", unit: "{change}", description: "Edits applied to messages.");

    /// <summary>Acknowledgements sent. Tag: <c>hl7.ack.code</c>.</summary>
    public static Counter<long> AcksSent { get; } =
        Meter.CreateCounter<long>("hl7.acks.sent", unit: "{message}", description: "Acknowledgements sent.");

    /// <summary>Time from receiving a complete MLLP frame to writing its ACK.</summary>
    public static Histogram<double> MllpProcessingDuration { get; } =
        Meter.CreateHistogram<double>("hl7.mllp.processing.duration", unit: "ms", description: "Time from frame received to ACK written.");

    /// <summary>Time to run one transform on one message. Tags: <c>hl7.transform.name</c>, <c>hl7.transform.outcome</c>.</summary>
    public static Histogram<double> TransformDuration { get; } =
        Meter.CreateHistogram<double>("hl7.transform.duration", unit: "ms", description: "Time to run a transform on one message.");

    /// <summary>Files read by a file listener. Tags: <c>hl7.listener</c>, <c>hl7.file.outcome</c> (<c>completed</c> or <c>failed</c>).</summary>
    public static Counter<long> FilesProcessed { get; } =
        Meter.CreateCounter<long>("hl7.file.files", unit: "{file}", description: "Files read by a file listener.");

    /// <summary>Open MLLP connections.</summary>
    public static UpDownCounter<long> MllpActiveConnections { get; } =
        Meter.CreateUpDownCounter<long>("hl7.mllp.connections.active", unit: "{connection}", description: "Open MLLP connections.");
}
